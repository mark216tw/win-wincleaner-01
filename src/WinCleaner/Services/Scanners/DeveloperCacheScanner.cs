using System.IO;
using System.IO.Enumeration;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;

namespace Com.WinCleaner.Services.Scanners;

public sealed class DeveloperCacheScanner : IScannerService
{
    private const long ProgressIntervalMs = 100;

    private static readonly EnumerationOptions MeasureOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false
    };

    private readonly IExclusionService _exclusionService;

    public DeveloperCacheScanner(IExclusionService exclusionService)
    {
        _exclusionService = exclusionService;
    }

    public Task<ScanResult> ScanAsync(
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var items = new List<ScanItem>();
            var warnings = new List<string>();
            var skippedCount = 0;

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            // 以「快取目標」為單位彙整為單列，避免數萬～數十萬個小檔塞爆 UI 與排序效能
            var targets = new (string Path, string Group, RiskLevel Risk, string Reason)[]
            {
                (Path.Combine(localAppData, "NuGet", "v3-cache"), "NuGet HTTP 快取", RiskLevel.Safe, "可安全清除（等同 dotnet nuget locals http-cache --clear），還原套件時會重新下載"),
                (Path.Combine(userProfile, ".nuget", "packages"), "NuGet 全域套件快取", RiskLevel.Review, "清除後下次建置需要重新還原套件（建議確認無離線建置需求）"),
                (Path.Combine(localAppData, "npm-cache"), "npm 快取", RiskLevel.Safe, "可安全清除（等同 npm cache clean --force），安裝套件時會重新下載"),
                (Path.Combine(localAppData, "pip", "cache"), "pip 快取", RiskLevel.Safe, "可安全清除（等同 pip cache purge），安裝 Python 套件時會重建"),
                (Path.Combine(localAppData, "Yarn", "Cache"), "Yarn 快取", RiskLevel.Safe, "可安全清除（等同 yarn cache clean），安裝套件時會重建"),
                (Path.Combine(userProfile, ".cargo", "registry", "cache"), "Cargo 快取", RiskLevel.Safe, "Rust crate 下載快取，可安全清除")
            };

            long runningBytes = 0;
            var totalStages = targets.Length + 1;
            for (var i = 0; i < targets.Length; i++)
            {
                var (targetPath, group, risk, reason) = targets[i];
                var stageStart = 100.0 * i / totalStages;
                var stageEnd = 100.0 * (i + 1) / totalStages;

                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(targetPath) ||
                    _exclusionService.IsExcludedNormalized(targetPath.AsSpan()))
                {
                    progress?.Report(new ScanProgress($"略過 {group}", items.Count, runningBytes, Math.Round(stageEnd, 1)));
                    continue;
                }

                var (sizeBytes, fileCount, lastAccess) = MeasureDirectory(
                    targetPath,
                    DirectoryScanHelper.CreateStageProgress(progress, stageStart, stageEnd),
                    ref skippedCount,
                    ref runningBytes,
                    items.Count,
                    cancellationToken);

                progress?.Report(new ScanProgress($"{group} 掃描完成", items.Count, runningBytes, Math.Round(stageEnd, 1)));

                if (sizeBytes <= 0 || fileCount == 0)
                {
                    continue;
                }

                items.Add(new ScanItem
                {
                    IsSelected = risk == RiskLevel.Safe,
                    FullPath = targetPath,
                    DisplayName = $"{group}（{fileCount:N0} 個檔案）",
                    GroupName = group,
                    Category = ScanCategory.DeveloperCache,
                    RiskLevel = risk,
                    IsDirectory = true,
                    SizeBytes = sizeBytes,
                    LastAccessTime = lastAccess,
                    RequiresAdmin = false,
                    Reason = reason
                });
            }

            // pnpm store 為 content-addressable hardlink 結構，直接刪檔會打壞現有 node_modules，只提示指令不納入刪除清單
            var pnpmStart = 100.0 * targets.Length / totalStages;
            var pnpmStore = Path.Combine(localAppData, "pnpm", "store");
            if (Directory.Exists(pnpmStore))
            {
                var (pnpmBytes, pnpmFiles, _) = MeasureDirectory(
                    pnpmStore,
                    DirectoryScanHelper.CreateStageProgress(progress, pnpmStart, 98),
                    ref skippedCount,
                    ref runningBytes,
                    items.Count,
                    cancellationToken);
                if (pnpmBytes > 0)
                {
                    warnings.Add(
                        $"偵測到 pnpm Store（{ByteSizeFormatter.Format(pnpmBytes)}，{pnpmFiles:N0} 個檔案）。" +
                        "由於 pnpm 使用硬連結共用套件，為避免破壞現有專案的 node_modules，已改為僅提醒；" +
                        "請在終端機執行 `pnpm store prune` 安全回收未使用的套件。");
                }
            }

            // Docker / WSL 虛擬磁碟提示（只提醒，不直接納入刪除）
            var dockerVhdx = Path.Combine(localAppData, "Docker", "wsl", "disk", "docker_data.vhdx");
            if (File.Exists(dockerVhdx))
            {
                try
                {
                    var len = new FileInfo(dockerVhdx).Length;
                    if (len > 10L * 1024 * 1024 * 1024)
                    {
                        warnings.Add(
                            $"偵測到大型 Docker WSL 磁碟檔（{ByteSizeFormatter.Format(len)}），" +
                            "建議在 Docker Desktop 內清理未使用的映像檔並執行壓縮。");
                    }
                }
                catch
                {
                    // 忽略檔案讀取失敗
                }
            }

            progress?.Report(new ScanProgress("開發者快取掃描完成", items.Count, runningBytes, 100));

            return new ScanResult
            {
                Items = items.OrderByDescending(i => i.SizeBytes).ToList(),
                SkippedCount = skippedCount,
                Warnings = warnings
            };
        }, cancellationToken);
    }

    private static (long SizeBytes, int FileCount, DateTime LastAccess) MeasureDirectory(
        string rootPath,
        IProgress<ScanProgress>? progress,
        ref int skippedCount,
        ref long runningBytes,
        int itemsFound,
        CancellationToken cancellationToken)
    {
        long sizeBytes = 0;
        var fileCount = 0;
        var lastAccess = DateTime.MinValue;
        var lastReportTicks = Environment.TickCount64;
        var pendingDirs = new Stack<string>();
        pendingDirs.Push(rootPath);

        while (pendingDirs.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDir = pendingDirs.Pop();

            try
            {
                var entries = new FileSystemEnumerable<MeasureEntry>(
                    currentDir,
                    (ref FileSystemEntry entry) => new MeasureEntry(
                        entry.IsDirectory ? entry.ToFullPath() : null,
                        entry.IsDirectory,
                        entry.IsDirectory ? 0 : entry.Length,
                        entry.IsDirectory ? DateTime.MinValue : entry.LastAccessTimeUtc.LocalDateTime),
                    MeasureOptions);

                foreach (var entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry.IsDirectory)
                    {
                        if (entry.FullPath is not null)
                        {
                            pendingDirs.Push(entry.FullPath);
                        }

                        continue;
                    }

                    fileCount++;
                    sizeBytes += entry.SizeBytes;
                    runningBytes += entry.SizeBytes;
                    if (entry.LastAccess > lastAccess)
                    {
                        lastAccess = entry.LastAccess;
                    }

                    if (progress is not null)
                    {
                        var now = Environment.TickCount64;
                        if (now - lastReportTicks >= ProgressIntervalMs)
                        {
                            lastReportTicks = now;
                            progress.Report(new ScanProgress(currentDir, itemsFound, runningBytes));
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skippedCount++;
            }
        }

        return (sizeBytes, fileCount, lastAccess == DateTime.MinValue ? DateTime.Now : lastAccess);
    }

    private readonly record struct MeasureEntry(
        string? FullPath,
        bool IsDirectory,
        long SizeBytes,
        DateTime LastAccess);
}
