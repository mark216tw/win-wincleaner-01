using System.IO;
using System.IO.Enumeration;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;

namespace Com.WinCleaner.Services.Scanners;

public static class DirectoryScanHelper
{
    private const long ProgressIntervalMs = 100;

    private static readonly EnumerationOptions ScanOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false
    };

    public static int ScanFilesInDirectory(
        string rootPath,
        string groupName,
        ScanCategory category,
        RiskLevel riskLevel,
        bool requiresAdmin,
        string reason,
        string searchPattern,
        IExclusionService exclusionService,
        List<ScanItem> items,
        ref long totalBytes,
        ref int skippedCount,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(rootPath))
        {
            return 0;
        }

        var matchAll = string.IsNullOrEmpty(searchPattern) || searchPattern == "*";
        var countBefore = items.Count;
        var pendingDirs = new Stack<string>();
        pendingDirs.Push(rootPath);
        var lastReportTicks = Environment.TickCount64;

        while (pendingDirs.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDir = pendingDirs.Pop();

            if (exclusionService.IsExcludedNormalized(currentDir.AsSpan()))
            {
                skippedCount++;
                continue;
            }

            try
            {
                var enumerable = new FileSystemEnumerable<FileScanEntry>(
                    currentDir,
                    (ref FileSystemEntry entry) => new FileScanEntry(
                        entry.FileName.ToString(),
                        entry.ToFullPath(),
                        entry.IsDirectory,
                        entry.IsDirectory ? 0 : entry.Length,
                        entry.LastAccessTimeUtc.LocalDateTime),
                    ScanOptions)
                {
                    ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                        entry.IsDirectory ||
                        matchAll ||
                        FileSystemName.MatchesSimpleExpression(searchPattern, entry.FileName, ignoreCase: true)
                };

                foreach (var entry in enumerable)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (entry.IsDirectory)
                    {
                        pendingDirs.Push(entry.FullPath);
                        continue;
                    }

                    if (exclusionService.IsExcludedNormalized(entry.FullPath.AsSpan()))
                    {
                        skippedCount++;
                        continue;
                    }

                    items.Add(new ScanItem
                    {
                        IsSelected = riskLevel == RiskLevel.Safe,
                        FullPath = entry.FullPath,
                        DisplayName = entry.Name,
                        GroupName = groupName,
                        Category = category,
                        RiskLevel = riskLevel,
                        SizeBytes = entry.SizeBytes,
                        LastAccessTime = entry.LastAccessTime,
                        RequiresAdmin = requiresAdmin,
                        Reason = reason
                    });

                    totalBytes += entry.SizeBytes;
                    if (progress is not null)
                    {
                        var now = Environment.TickCount64;
                        if (now - lastReportTicks >= ProgressIntervalMs)
                        {
                            lastReportTicks = now;
                            progress.Report(new ScanProgress(currentDir, items.Count, totalBytes));
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skippedCount++;
            }
        }

        return items.Count - countBefore;
    }

    private readonly record struct FileScanEntry(
        string Name,
        string FullPath,
        bool IsDirectory,
        long SizeBytes,
        DateTime LastAccessTime);
}
