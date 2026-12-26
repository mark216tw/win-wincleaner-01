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

            foreach (var (name, processName, userDataRoot) in browsers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(userDataRoot))
                {
                    continue;
                }

                if (IsProcessRunning(processName))
                {
                    runningBrowsers.Add(name);
                }

                foreach (var profileDir in EnumerateChromiumProfiles(userDataRoot))
                {
                    var cacheDirs = new[]
                    {
                        Path.Combine(profileDir, "Cache"),
                        Path.Combine(profileDir, "Code Cache"),
                        Path.Combine(profileDir, "GPUCache"),
                        Path.Combine(profileDir, @"Service Worker\CacheStorage")
                    };

                    foreach (var cacheDir in cacheDirs)
                    {
                        DirectoryScanHelper.ScanFilesInDirectory(
                            cacheDir,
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
                            progress,
                            cancellationToken);
                    }
                }
            }

            // Mozilla Firefox
            var firefoxProfilesRoot = Path.Combine(localAppData, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(firefoxProfilesRoot))
            {
                if (IsProcessRunning("firefox"))
                {
                    runningBrowsers.Add("Mozilla Firefox");
                }

                try
                {
                    foreach (var profileDir in Directory.EnumerateDirectories(firefoxProfilesRoot))
                    {
                        var cache2 = Path.Combine(profileDir, "cache2");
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
                            progress,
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

            progress?.Report(new ScanProgress("瀏覽器快取掃描完成", items.Count, totalBytes));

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
