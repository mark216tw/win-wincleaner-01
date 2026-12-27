using System.Diagnostics;
using System.IO;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;

namespace Com.WinCleaner.Services.Scanners;

public sealed class BrowserCacheScanner : IScannerService
{
    private readonly IExclusionService _exclusionService;

    public BrowserCacheScanner(IExclusionService exclusionService)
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
            var runningBrowsers = new List<string>();
            long totalBytes = 0;
            var skipped = 0;

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var browsers = new[]
            {
                ("Microsoft Edge", "msedge", Path.Combine(localAppData, @"Microsoft\Edge\User Data")),
                ("Google Chrome", "chrome", Path.Combine(localAppData, @"Google\Chrome\User Data")),
                ("Brave", "brave", Path.Combine(localAppData, @"BraveSoftware\Brave-Browser\User Data"))
            };

            var totalStages = browsers.Length + 1;
            var stageIndex = 0;

            foreach (var (name, processName, userDataRoot) in browsers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var stageStart = 100.0 * stageIndex / totalStages;
                var stageEnd = 100.0 * (stageIndex + 1) / totalStages;
                stageIndex++;

                if (!Directory.Exists(userDataRoot))
                {
                    progress?.Report(new ScanProgress($"略過 {name}（未安裝）", items.Count, totalBytes, Math.Round(stageEnd, 1)));
                    continue;
                }

                if (IsProcessRunning(processName))
                {
                    runningBrowsers.Add(name);
                }

                var profiles = EnumerateChromiumProfiles(userDataRoot).ToList();
                var profileSpan = profiles.Count > 0 ? (stageEnd - stageStart) / profiles.Count : 0;
                for (var pIdx = 0; pIdx < profiles.Count; pIdx++)
                {
                    var profileDir = profiles[pIdx];
                    var cacheDirs = new[]
                    {
                        Path.Combine(profileDir, "Cache"),
                        Path.Combine(profileDir, "Code Cache"),
                        Path.Combine(profileDir, "GPUCache"),
                        Path.Combine(profileDir, @"Service Worker\CacheStorage")
                    };

                    var cacheSpan = profileSpan / cacheDirs.Length;
                    for (var cIdx = 0; cIdx < cacheDirs.Length; cIdx++)
                    {
                        var cacheStart = stageStart + profileSpan * pIdx + cacheSpan * cIdx;
                        var cacheEnd = cacheStart + cacheSpan;
                        DirectoryScanHelper.ScanFilesInDirectory(
                            cacheDirs[cIdx],
                            name,
                            ScanCategory.BrowserCache,
                            RiskLevel.Safe,
                            requiresAdmin: false,
                            reason: $"{name} 網頁快取（保留書籤、密碼與 Cookie）",
                            searchPattern: "*",
                            _exclusionService,
                            items,
                            ref totalBytes,
                            ref skipped,
                            DirectoryScanHelper.CreateStageProgress(progress, cacheStart, cacheEnd),
                            cancellationToken);
                    }
                }

                progress?.Report(new ScanProgress($"{name} 掃描完成", items.Count, totalBytes, Math.Round(stageEnd, 1)));
            }

            // Mozilla Firefox
            var firefoxStart = 100.0 * stageIndex / totalStages;
            var firefoxProfilesRoot = Path.Combine(localAppData, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(firefoxProfilesRoot))
            {
                if (IsProcessRunning("firefox"))
                {
                    runningBrowsers.Add("Mozilla Firefox");
                }

                try
                {
                    var ffProfiles = Directory.EnumerateDirectories(firefoxProfilesRoot).ToList();
                    var ffSpan = ffProfiles.Count > 0 ? (100.0 - firefoxStart) / ffProfiles.Count : 0;
                    for (var fIdx = 0; fIdx < ffProfiles.Count; fIdx++)
                    {
                        var cache2 = Path.Combine(ffProfiles[fIdx], "cache2");
                        var start = firefoxStart + ffSpan * fIdx;
                        DirectoryScanHelper.ScanFilesInDirectory(
                            cache2,
                            "Mozilla Firefox",
                            ScanCategory.BrowserCache,
                            RiskLevel.Safe,
                            requiresAdmin: false,
                            reason: "Firefox 網頁快取（保留書籤、密碼與 Cookie）",
                            searchPattern: "*",
                            _exclusionService,
                            items,
                            ref totalBytes,
                            ref skipped,
                            DirectoryScanHelper.CreateStageProgress(progress, start, start + ffSpan),
                            cancellationToken);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped++;
                }
            }

            if (runningBrowsers.Count > 0)
            {
                warnings.Add(
                    $"偵測到以下瀏覽器正在執行：{string.Join("、", runningBrowsers)}。" +
                    "清理時會自動跳過鎖定中的檔案（不會強制關閉瀏覽器），您也可以關閉後重試。");
            }

            progress?.Report(new ScanProgress("瀏覽器快取掃描完成", items.Count, totalBytes, 100));

            return new ScanResult
            {
                Items = items.OrderByDescending(i => i.SizeBytes).ToList(),
                Warnings = warnings,
                SkippedCount = skipped,
                HasRunningBrowsers = runningBrowsers.Count > 0,
                RunningBrowsers = runningBrowsers
            };
        }, cancellationToken);
    }

    private static IEnumerable<string> EnumerateChromiumProfiles(string userDataRoot)
    {
        var results = new List<string>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(userDataRoot))
            {
                var name = Path.GetFileName(dir);
                if (name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(dir);
                }
            }
        }
        catch
        {
            // 無法列舉時略過
        }

        return results;
    }

    private static bool IsProcessRunning(string processName)
    {
        try
        {
            return Process.GetProcessesByName(processName).Length > 0;
        }
        catch
        {
            return false;
        }
    }
}
