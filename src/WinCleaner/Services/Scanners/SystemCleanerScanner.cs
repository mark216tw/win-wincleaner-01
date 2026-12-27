using System.IO;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Deletion;
using Com.WinCleaner.Services.Interfaces;

namespace Com.WinCleaner.Services.Scanners;

public sealed class SystemCleanerScanner : IScannerService
{
    private readonly IExclusionService _exclusionService;
    private readonly IElevationService _elevationService;

    public SystemCleanerScanner(IExclusionService exclusionService, IElevationService elevationService)
    {
        _exclusionService = exclusionService;
        _elevationService = elevationService;
    }

    public Task<ScanResult> ScanAsync(
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var items = new List<ScanItem>();
            var warnings = new List<string>();
            long totalBytes = 0;
            var skipped = 0;
            var isAdmin = _elevationService.IsRunningAsAdministrator;
            // 近期的暫存檔可能仍在使用（例如安裝程式解壓出的檔案）
            var tempCutoffUtc = DateTime.UtcNow.AddHours(-24);

            // 1. 使用者 Temp（0%–25%）
            var userTemp = Path.GetTempPath();
            DirectoryScanHelper.ScanFilesInDirectory(
                userTemp,
                "使用者暫存檔",
                ScanCategory.SystemTemp,
                RiskLevel.Safe,
                requiresAdmin: false,
                reason: "應用程式執行時產生、超過 24 小時的暫存檔",
                searchPattern: "*",
                _exclusionService,
                items,
                ref totalBytes,
                ref skipped,
                DirectoryScanHelper.CreateStageProgress(progress, 0, 25),
                cancellationToken,
                onlyOlderThanUtc: tempCutoffUtc);
            progress?.Report(new ScanProgress("使用者暫存檔掃描完成", items.Count, totalBytes, 25));

            // 2. 系統 Temp（需要管理員權限，25%–50%）
            var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var systemTemp = Path.Combine(windowsDir, "Temp");
            if (!isAdmin)
            {
                warnings.Add("系統暫存檔與 Windows 更新快取需要系統管理員權限才能完整掃描與清理。");
            }

            DirectoryScanHelper.ScanFilesInDirectory(
                systemTemp,
                "系統暫存檔",
                ScanCategory.SystemTemp,
                RiskLevel.Safe,
                requiresAdmin: true,
                reason: "Windows 系統服務超過 24 小時的暫存檔",
                searchPattern: "*",
                _exclusionService,
                items,
                ref totalBytes,
                ref skipped,
                DirectoryScanHelper.CreateStageProgress(progress, 25, 50),
                cancellationToken,
                onlyOlderThanUtc: tempCutoffUtc);
            progress?.Report(new ScanProgress("系統暫存檔掃描完成", items.Count, totalBytes, 50));

            // 3. 資源回收筒（50%–55%）
            var (recycleSize, recycleCount) = RecycleBinHelper.QueryRecycleBin();
            if (recycleSize > 0 || recycleCount > 0)
            {
                items.Add(new ScanItem
                {
                    IsSelected = false,
                    FullPath = "shell:RecycleBinFolder",
                    DisplayName = $"資源回收筒（{recycleCount} 個項目）",
                    GroupName = "資源回收筒",
                    Category = ScanCategory.RecycleBin,
                    RiskLevel = RiskLevel.Review,
                    SizeBytes = recycleSize,
                    LastAccessTime = DateTime.Now,
                    RequiresAdmin = false,
                    Reason = "永久刪除資源回收筒內的所有項目，無法復原"
                });
                totalBytes += recycleSize;
            }
            progress?.Report(new ScanProgress("資源回收筒檢查完成", items.Count, totalBytes, 55));

            // 4. 縮圖快取（55%–65%）
            var explorerCache = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Microsoft\Windows\Explorer");
            DirectoryScanHelper.ScanFilesInDirectory(
                explorerCache,
                "縮圖快取",
                ScanCategory.ThumbnailCache,
                RiskLevel.Safe,
                requiresAdmin: false,
                reason: "Windows 檔案總管縮圖快取（刪除後會自動重建）",
                searchPattern: "thumbcache_*.db",
                _exclusionService,
                items,
                ref totalBytes,
                ref skipped,
                DirectoryScanHelper.CreateStageProgress(progress, 55, 65),
                cancellationToken);
            progress?.Report(new ScanProgress("縮圖快取掃描完成", items.Count, totalBytes, 65));

            // 5. Windows 更新下載快取（65%–85%）
            var wuCache = Path.Combine(windowsDir, @"SoftwareDistribution\Download");
            DirectoryScanHelper.ScanFilesInDirectory(
                wuCache,
                "Windows 更新殘留",
                ScanCategory.WindowsUpdate,
                RiskLevel.Review,
                requiresAdmin: true,
                reason: "Windows Update 已下載的更新暫存檔",
                searchPattern: "*",
                _exclusionService,
                items,
                ref totalBytes,
                ref skipped,
                DirectoryScanHelper.CreateStageProgress(progress, 65, 85),
                cancellationToken);
            progress?.Report(new ScanProgress("Windows 更新殘留掃描完成", items.Count, totalBytes, 85));

            // 6. WER 錯誤報告與 Crash Dump（85%–100%）
            var werUser = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Microsoft\Windows\WER");
            DirectoryScanHelper.ScanFilesInDirectory(
                werUser,
                "錯誤報告與傾印檔",
                ScanCategory.LogsAndDumps,
                RiskLevel.Safe,
                requiresAdmin: false,
                reason: "Windows 錯誤報告暫存檔",
                searchPattern: "*",
                _exclusionService,
                items,
                ref totalBytes,
                ref skipped,
                DirectoryScanHelper.CreateStageProgress(progress, 85, 92),
                cancellationToken);

            var crashDumps = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CrashDumps");
            DirectoryScanHelper.ScanFilesInDirectory(
                crashDumps,
                "錯誤報告與傾印檔",
                ScanCategory.LogsAndDumps,
                RiskLevel.Safe,
                requiresAdmin: false,
                reason: "應用程式當機傾印檔 (.dmp)",
                searchPattern: "*.dmp",
                _exclusionService,
                items,
                ref totalBytes,
                ref skipped,
                DirectoryScanHelper.CreateStageProgress(progress, 92, 100),
                cancellationToken);

            progress?.Report(new ScanProgress("掃描完成", items.Count, totalBytes, 100));

            return new ScanResult
            {
                Items = items.OrderByDescending(i => i.SizeBytes).ToList(),
                Warnings = warnings,
                SkippedCount = skipped
            };
        }, cancellationToken);
    }
}
