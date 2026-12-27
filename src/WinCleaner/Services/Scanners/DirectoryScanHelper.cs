using System.IO;
using System.IO.Enumeration;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;

namespace Com.WinCleaner.Services.Scanners;

public static class DirectoryScanHelper
{
    private const long ProgressIntervalMs = 100;

    public static IProgress<ScanProgress>? CreateStageProgress(
        IProgress<ScanProgress>? inner,
        double startPercent,
        double endPercent)
    {
        if (inner is null)
        {
            return null;
        }

        return new StageProgressReporter(inner, startPercent, endPercent);
    }

    private sealed class StageProgressReporter : IProgress<ScanProgress>
    {
        private readonly IProgress<ScanProgress> _inner;
        private readonly double _startPercent;
        private readonly double _endPercent;
        private int _updates;

        public StageProgressReporter(IProgress<ScanProgress> inner, double startPercent, double endPercent)
        {
            _inner = inner;
            _startPercent = startPercent;
            _endPercent = endPercent;
        }

        public void Report(ScanProgress value)
        {
            _updates++;
            // 在單一階段內平滑推進百分比，接近但不超過階段上限
            var fraction = _updates / (_updates + 8.0);
            var percent = _startPercent + (_endPercent - _startPercent) * fraction;
            _inner.Report(value with { Percent = Math.Round(percent, 1) });
        }
    }

    private static readonly EnumerationOptions ScanOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false
    };

    // 建立與修改時間都要夠舊：解壓出的檔案常保留舊的修改時間
    private static bool IsOldEnough(ref FileSystemEntry entry, DateTime? cutoffUtc) =>
        cutoffUtc is null ||
        (entry.LastWriteTimeUtc.UtcDateTime < cutoffUtc && entry.CreationTimeUtc.UtcDateTime < cutoffUtc);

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
        CancellationToken cancellationToken,
        DateTime? onlyOlderThanUtc = null)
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
                        ((matchAll || FileSystemName.MatchesSimpleExpression(searchPattern, entry.FileName, ignoreCase: true)) &&
                        IsOldEnough(ref entry, onlyOlderThanUtc))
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
