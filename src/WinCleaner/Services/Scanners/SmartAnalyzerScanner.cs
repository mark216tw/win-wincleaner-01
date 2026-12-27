using System.IO;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;

namespace Com.WinCleaner.Services.Scanners;

public sealed class SmartAnalyzerScanner : IScannerService
{
    private static readonly HashSet<string> InstallerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".msixbundle"
    };

    private static readonly HashSet<string> TempLikeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp", ".bak", ".old"
    };

    private readonly IExclusionService _exclusionService;
    private readonly ISettingsService _settingsService;

    public SmartAnalyzerScanner(IExclusionService exclusionService, ISettingsService settingsService)
    {
        _exclusionService = exclusionService;
        _settingsService = settingsService;
    }

    public Task<ScanResult> ScanAsync(
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var items = new List<ScanItem>();
            var allFiles = new List<FileInfo>();
            var skipped = 0;
            long totalBytes = 0;

            var settings = _settingsService.Current;
            var largeThresholdBytes = settings.LargeFileThresholdMb * 1024L * 1024L;
            var staleCutoff = DateTime.Now.AddDays(-settings.StaleFileDays);
            var oldInstallerCutoff = DateTime.Now.AddDays(-30);

            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var downloadsDir = Path.Combine(userProfile, "Downloads");
            var scanRoots = new[]
            {
                downloadsDir,
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
            }
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < scanRoots.Count; i++)
            {
                var root = scanRoots[i];
                var stageStart = 80.0 * i / scanRoots.Count;
                var stageEnd = 80.0 * (i + 1) / scanRoots.Count;
                cancellationToken.ThrowIfCancellationRequested();
                CollectFilesAndEmptyFolders(
                    root,
                    downloadsDir,
                    largeThresholdBytes,
                    staleCutoff,
                    oldInstallerCutoff,
                    allFiles,
                    items,
                    seenPaths,
                    ref totalBytes,
                    ref skipped,
                    DirectoryScanHelper.CreateStageProgress(progress, stageStart, stageEnd),
                    cancellationToken);
                progress?.Report(new ScanProgress($"已掃描：{root}", items.Count, totalBytes, Math.Round(stageEnd, 1)));
            }

            // 重複檔案偵測（三階段雜湊，超過 2 GB 略過完整 SHA-256 並提示）
            const long maxFullHashBytes = 2L * 1024 * 1024 * 1024;
            var oversizedSkippedCount = 0;
            progress?.Report(new ScanProgress("正在比對重複檔案雜湊…", items.Count, totalBytes, 80));
            var currentItems = items.Count;
            var currentBytes = totalBytes;
            var duplicateGroups = DuplicateFileDetector.FindDuplicates(
                allFiles,
                10 * 1024,
                cancellationToken,
                p =>
                {
                    var percent = p.TotalFiles > 0
                        ? 80.0 + 19.0 * Math.Clamp((double)p.ProcessedFiles / p.TotalFiles, 0.0, 1.0)
                        : 95.0;
                    var message = p.TotalFiles > 0
                        ? $"正在比對重複檔案雜湊（{p.Stage} {p.ProcessedFiles}/{p.TotalFiles}）"
                        : $"正在比對重複檔案雜湊（{p.Stage}）";
                    if (!string.IsNullOrEmpty(p.CurrentFile))
                    {
                        message = $"{message}：{p.CurrentFile}";
                    }

                    progress?.Report(new ScanProgress(message, currentItems, currentBytes, Math.Round(percent, 1)));
                },
                maxFullHashBytes,
                _ => oversizedSkippedCount++);
            MergeDuplicates(items, duplicateGroups);
            totalBytes = items.Sum(i => i.SizeBytes);

            progress?.Report(new ScanProgress("智慧分析完成", items.Count, totalBytes, 100));

            var warnings = new List<string>
            {
                "智慧分析涵蓋下載、桌面、文件、影片與圖片資料夾。預設僅勾選「安全可刪」項目，重複與大型檔案請自行確認。"
            };
            if (oversizedSkippedCount > 0)
            {
                warnings.Add($"已略過 {oversizedSkippedCount} 個超過 2 GB 的疑似重複大檔完整雜湊，請手動確認。");
            }

            return new ScanResult
            {
                Items = items.OrderByDescending(i => i.SizeBytes).ToList(),
                Warnings = warnings,
                SkippedCount = skipped
            };
        }, cancellationToken);
    }

    /// <summary>
    /// 將重複檔併入清單：多餘副本一律改列「重複檔案」（即使已列為大檔案等），
    /// 保留份自清單移除，避免所有副本被一起刪除。
    /// </summary>
    public static void MergeDuplicates(List<ScanItem> items, IReadOnlyList<IReadOnlyList<FileInfo>> groups)
    {
        var replaced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var duplicates = new List<ScanItem>();
        foreach (var group in groups)
        {
            var keeper = group[0];
            replaced.Add(keeper.FullName);
            foreach (var dupe in group.Skip(1))
            {
                // 同一路徑重複出現時不可視為副本
                if (!replaced.Add(dupe.FullName))
                {
                    continue;
                }

                duplicates.Add(new ScanItem
                {
                    IsSelected = false,
                    FullPath = dupe.FullName,
                    DisplayName = dupe.Name,
                    GroupName = "重複檔案",
                    Category = ScanCategory.DuplicateFile,
                    RiskLevel = RiskLevel.Review,
                    SizeBytes = dupe.Length,
                    LastAccessTime = dupe.LastAccessTime,
                    Reason = $"與 {keeper.FullName} 內容完全相同（該份保留，未列入清單）"
                });
            }
        }

        items.RemoveAll(i => replaced.Contains(i.FullPath));
        items.AddRange(duplicates);
    }

    private void CollectFilesAndEmptyFolders(
        string rootPath,
        string downloadsDir,
        long largeThresholdBytes,
        DateTime staleCutoff,
        DateTime oldInstallerCutoff,
        List<FileInfo> allFiles,
        List<ScanItem> items,
        HashSet<string> seenPaths,
        ref long totalBytes,
        ref int skipped,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(rootPath));
        var lastReportTicks = Environment.TickCount64;

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dirInfo = stack.Pop();
            var dir = dirInfo.FullName;

            if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0 ||
                _exclusionService.IsExcludedNormalized(dir.AsSpan()))
            {
                skipped++;
                continue;
            }

            var hasEntries = false;
            var fileEntries = new List<FileInfo>();

            try
            {
                foreach (var entry in dirInfo.EnumerateFileSystemInfos())
                {
                    hasEntries = true;
                    if (entry is DirectoryInfo subDir)
                    {
                        if ((subDir.Attributes & FileAttributes.ReparsePoint) == 0)
                        {
                            stack.Push(subDir);
                        }
                    }
                    else if (entry is FileInfo fileInfo)
                    {
                        fileEntries.Add(fileInfo);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped++;
                continue;
            }

            // 空資料夾（不將根目錄本身列入）
            if (!hasEntries && !dir.Equals(rootPath, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    if ((dirInfo.Attributes & (FileAttributes.System | FileAttributes.ReadOnly)) == 0 &&
                        seenPaths.Add(dir))
                    {
                        items.Add(new ScanItem
                        {
                            IsSelected = true,
                            FullPath = dir,
                            DisplayName = dirInfo.Name,
                            GroupName = "空資料夾",
                            Category = ScanCategory.EmptyFolder,
                            RiskLevel = RiskLevel.Safe,
                            SizeBytes = 0,
                            LastAccessTime = dirInfo.LastAccessTime,
                            IsDirectory = true,
                            Reason = "不含任何檔案或子資料夾"
                        });
                    }
                }
                catch
                {
                    skipped++;
                }

                continue;
            }

            var inDownloads = dir.StartsWith(downloadsDir, StringComparison.OrdinalIgnoreCase);

            foreach (var info in fileEntries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_exclusionService.IsExcludedNormalized(info.FullName.AsSpan()))
                {
                    skipped++;
                    continue;
                }

                try
                {
                    allFiles.Add(info);
                    var ext = info.Extension;

                    if (TempLikeExtensions.Contains(ext) && seenPaths.Add(info.FullName))
                    {
                        items.Add(new ScanItem
                        {
                            IsSelected = false,
                            FullPath = info.FullName,
                            DisplayName = info.Name,
                            GroupName = "殘留暫存檔",
                            Category = ScanCategory.TempFile,
                            RiskLevel = RiskLevel.Review,
                            SizeBytes = info.Length,
                            LastAccessTime = info.LastAccessTime,
                            Reason = $"常見暫存副檔名 ({ext})"
                        });
                        totalBytes += info.Length;
                    }
                    else if (inDownloads && InstallerExtensions.Contains(ext) &&
                             info.LastWriteTime < oldInstallerCutoff && seenPaths.Add(info.FullName))
                    {
                        items.Add(new ScanItem
                        {
                            IsSelected = false,
                            FullPath = info.FullName,
                            DisplayName = info.Name,
                            GroupName = "舊安裝檔",
                            Category = ScanCategory.OldInstaller,
                            RiskLevel = RiskLevel.Review,
                            SizeBytes = info.Length,
                            LastAccessTime = info.LastAccessTime,
                            Reason = "下載資料夾中超過 30 天的安裝檔"
                        });
                        totalBytes += info.Length;
                    }
                    else if (info.Length >= largeThresholdBytes && seenPaths.Add(info.FullName))
                    {
                        items.Add(new ScanItem
                        {
                            IsSelected = false,
                            FullPath = info.FullName,
                            DisplayName = info.Name,
                            GroupName = "大檔案",
                            Category = ScanCategory.LargeFile,
                            RiskLevel = RiskLevel.Caution,
                            SizeBytes = info.Length,
                            LastAccessTime = info.LastAccessTime,
                            Reason = $"檔案大小超過 {_settingsService.Current.LargeFileThresholdMb} MB"
                        });
                        totalBytes += info.Length;
                    }
                    else if (info.Length >= 10 * 1024 * 1024 &&
                             info.LastAccessTime < staleCutoff && seenPaths.Add(info.FullName))
                    {
                        items.Add(new ScanItem
                        {
                            IsSelected = false,
                            FullPath = info.FullName,
                            DisplayName = info.Name,
                            GroupName = "久未存取",
                            Category = ScanCategory.StaleFile,
                            RiskLevel = RiskLevel.Review,
                            SizeBytes = info.Length,
                            LastAccessTime = info.LastAccessTime,
                            Reason = $"超過 {_settingsService.Current.StaleFileDays} 天未存取"
                        });
                        totalBytes += info.Length;
                    }

                    if (progress is not null)
                    {
                        var now = Environment.TickCount64;
                        if (now - lastReportTicks >= 100)
                        {
                            lastReportTicks = now;
                            progress.Report(new ScanProgress(dir, items.Count, totalBytes));
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped++;
                }
            }
        }
    }
}
