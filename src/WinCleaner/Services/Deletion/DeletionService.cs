using System.IO;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.Services.Deletion;

public sealed class DeletionService : IDeletionService
{
    private const long ProgressIntervalMs = 100;
    private const int MaxDetailEntries = 200;

    private readonly IQuarantineService _quarantineService;
    private readonly IExclusionService _exclusionService;
    private readonly ILogger<DeletionService> _logger;

    public DeletionService(
        IQuarantineService quarantineService,
        IExclusionService exclusionService,
        ILogger<DeletionService> logger)
    {
        _quarantineService = quarantineService;
        _exclusionService = exclusionService;
        _logger = logger;
    }

    public Task<DeleteResult> DeleteAsync(
        IReadOnlyCollection<ScanItem> items,
        DeleteStrategy strategy,
        IProgress<CleanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(async () =>
        {
            var deleted = 0;
            var skipped = 0;
            var failed = 0;
            var partial = 0;
            long freedBytes = 0;
            long movedBytes = 0;
            var errors = new List<string>();
            var omittedDetails = 0;
            var deletedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var eligibleItems = new List<ScanItem>(items.Count);
            var lastReportTicks = Environment.TickCount64;
            var totalCount = Math.Max(1, items.Count);
            var preChecked = 0;
            var completedCount = 0;

            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                preChecked++;
                var prePercent = Math.Round(100.0 * (completedCount + (preChecked - completedCount) * 0.25) / totalCount, 1);
                ReportProgressThrottled(progress, item.FullPath, completedCount, items.Count, prePercent, ref lastReportTicks);

                if (item.Category == ScanCategory.RecycleBin)
                {
                    if (RecycleBinHelper.EmptyRecycleBin())
                    {
                        deleted++;
                        freedBytes += item.SizeBytes;
                        deletedPaths.Add(item.FullPath);
                    }
                    else
                    {
                        failed++;
                        errors.Add("清空資源回收筒失敗");
                    }

                    completedCount++;
                    continue;
                }

                if (_exclusionService.IsExcluded(item.FullPath))
                {
                    skipped++;
                    AddDetail(errors, ref omittedDetails, $"略過（白名單）：{item.FullPath}");
                    completedCount++;
                    continue;
                }

                var exists = item.IsDirectory
                    ? Directory.Exists(item.FullPath)
                    : File.Exists(item.FullPath);
                if (!exists)
                {
                    skipped++;
                    AddDetail(errors, ref omittedDetails, $"略過（項目已不存在）：{item.FullPath}");
                    completedCount++;
                    continue;
                }

                if (item.IsDirectory && _exclusionService.IsCriticalDirectory(item.FullPath))
                {
                    skipped++;
                    AddDetail(errors, ref omittedDetails, $"略過（系統或使用者關鍵目錄）：{item.FullPath}");
                    completedCount++;
                    continue;
                }

                if (item.IsDirectory && _exclusionService.ContainsExcludedContent(item.FullPath, cancellationToken))
                {
                    skipped++;
                    AddDetail(errors, ref omittedDetails, $"略過（資料夾內含白名單或受保護項目）：{item.FullPath}");
                    completedCount++;
                    continue;
                }

                eligibleItems.Add(item);
            }

            if (eligibleItems.Count > 0)
            {
                switch (strategy)
                {
                    case DeleteStrategy.Quarantine:
                    {
                        var baseCompleted = completedCount;
                        var basePercent = Math.Round(100.0 * (baseCompleted + eligibleItems.Count * 0.25) / totalCount, 1);
                        progress?.Report(new CleanProgress(
                            $"正在批次移至隔離區（{eligibleItems.Count} 項）…",
                            baseCompleted,
                            items.Count,
                            basePercent));

                        var quarantineProgress = new Progress<(int Done, int Total, string CurrentPath)>(p =>
                        {
                            var doneNow = baseCompleted + p.Done;
                            var pct = Math.Round(25.0 + 75.0 * doneNow / totalCount, 1);
                            progress?.Report(new CleanProgress(p.CurrentPath, doneNow, items.Count, Math.Clamp(pct, 0, 100)));
                        });

                        var batchPayload = eligibleItems
                            .Select(i => (i.FullPath, i.IsDirectory, i.SizeBytes))
                            .ToList();
                        var moved = await _quarantineService.MoveBatchToQuarantineAsync(
                            batchPayload,
                            cancellationToken,
                            quarantineProgress).ConfigureAwait(false);

                        foreach (var item in eligibleItems)
                        {
                            if (moved.ContainsKey(item.FullPath))
                            {
                                deleted++;
                                movedBytes += item.SizeBytes;
                                deletedPaths.Add(item.FullPath);
                            }
                            else if (!cancellationToken.IsCancellationRequested)
                            {
                                skipped++;
                                AddDetail(errors, ref omittedDetails, $"略過（移至隔離區失敗，可能使用中、權限不足或跨磁碟區）：{item.FullPath}");
                            }
                        }

                        completedCount = baseCompleted +
                            (cancellationToken.IsCancellationRequested ? moved.Count : eligibleItems.Count);
                        break;
                    }

                    case DeleteStrategy.Permanent:
                    {
                        foreach (var item in eligibleItems)
                        {
                            // 已刪除的項目必須回報，因此取消時停止而不拋出例外
                            if (cancellationToken.IsCancellationRequested)
                            {
                                break;
                            }

                            // 資料夾刪除可能中途失敗，先記下內容以便判斷刪掉了多少
                            var before = item.IsDirectory ? MeasureDirectory(item.FullPath) : default;

                            try
                            {
                                if (DeletePermanent(item))
                                {
                                    deleted++;
                                    freedBytes += item.SizeBytes;
                                    deletedPaths.Add(item.FullPath);
                                }
                                else
                                {
                                    skipped++;
                                    AddDetail(errors, ref omittedDetails, $"略過（無法永久刪除）：{item.FullPath}");
                                }
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                                _logger.LogWarning(ex, "無法完整刪除（可能使用中或權限不足）：{Path}", item.FullPath);
                                if (TryGetPartialDelete(item, before, out var partialBytes))
                                {
                                    partial++;
                                    freedBytes += partialBytes;
                                    AddDetail(errors, ref omittedDetails, $"部分刪除（其餘檔案使用中或權限不足）：{item.FullPath}");
                                }
                                else
                                {
                                    skipped++;
                                    AddDetail(errors, ref omittedDetails, $"略過（使用中或權限不足）：{item.FullPath}");
                                }
                            }
                            catch (Exception ex)
                            {
                                _logger.LogError(ex, "刪除項目失敗：{Path}", item.FullPath);
                                if (TryGetPartialDelete(item, before, out var partialBytes))
                                {
                                    partial++;
                                    freedBytes += partialBytes;
                                }
                                else
                                {
                                    failed++;
                                }

                                errors.Add($"{item.DisplayName}: {ex.Message}");
                            }

                            completedCount++;
                            var pct = Math.Round(100.0 * completedCount / totalCount, 1);
                            ReportProgressThrottled(progress, item.FullPath, completedCount, items.Count, pct, ref lastReportTicks);
                        }

                        break;
                    }

                    default:
                    {
                        var startPct = Math.Round(100.0 * (completedCount + eligibleItems.Count * 0.25) / totalCount, 1);
                        progress?.Report(new CleanProgress(
                            $"正在批次移至資源回收筒（{eligibleItems.Count} 項）…",
                            completedCount,
                            items.Count,
                            Math.Clamp(startPct, 0, 99),
                            IsIndeterminate: true));
                        var paths = eligibleItems.Select(i => i.FullPath).ToList();
                        var recycled = RecycleBinHelper.MoveBatchToRecycleBin(paths);

                        foreach (var item in eligibleItems)
                        {
                            if (recycled.Contains(item.FullPath))
                            {
                                deleted++;
                                movedBytes += item.SizeBytes;
                                deletedPaths.Add(item.FullPath);
                            }
                            else
                            {
                                skipped++;
                                AddDetail(errors, ref omittedDetails, $"略過（無法移至資源回收筒，可能超過回收筒容量、使用中、權限不足或路徑不支援）：{item.FullPath}");
                                _logger.LogWarning("略過無法移至資源回收筒的項目：{Path}", item.FullPath);
                            }
                        }

                        completedCount += eligibleItems.Count;
                        break;
                    }
                }
            }

            if (omittedDetails > 0)
            {
                errors.Add($"…其餘 {omittedDetails} 筆已略過顯示，完整紀錄請查看應用程式日誌。");
            }

            var cancelled = cancellationToken.IsCancellationRequested;
            progress?.Report(new CleanProgress(cancelled ? "已取消清理" : "清理完成", completedCount, items.Count, 100));

            return new DeleteResult
            {
                DeletedCount = deleted,
                SkippedCount = skipped,
                FailedCount = failed,
                PartialCount = partial,
                FreedBytes = freedBytes,
                MovedBytes = movedBytes,
                IsCancelled = cancelled,
                Errors = errors,
                DeletedPaths = deletedPaths
            };
        }, cancellationToken);
    }

    private static void ReportProgressThrottled(
        IProgress<CleanProgress>? progress,
        string message,
        int processedCount,
        int totalCount,
        double percent,
        ref long lastReportTicks)
    {
        if (progress is null)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (now - lastReportTicks >= ProgressIntervalMs)
        {
            lastReportTicks = now;
            progress.Report(new CleanProgress(message, processedCount, totalCount, Math.Clamp(percent, 0, 100)));
        }
    }

    private static void AddDetail(List<string> details, ref int omittedCount, string message)
    {
        if (details.Count < MaxDetailEntries)
        {
            details.Add(message);
        }
        else
        {
            omittedCount++;
        }
    }

    private static bool TryGetPartialDelete(ScanItem item, (int Entries, long Bytes) before, out long freedBytes)
    {
        freedBytes = 0;
        if (!item.IsDirectory)
        {
            return false;
        }

        var after = MeasureDirectory(item.FullPath);
        if (after.Entries >= before.Entries)
        {
            return false;
        }

        freedBytes = Math.Max(0, before.Bytes - after.Bytes);
        return true;
    }

    private static (int Entries, long Bytes) MeasureDirectory(string path)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        var entries = 0;
        long bytes = 0;
        try
        {
            foreach (var info in new DirectoryInfo(path).EnumerateFileSystemInfos("*", options))
            {
                entries++;
                if (info is FileInfo file)
                {
                    bytes += file.Length;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 量測失敗時回傳已讀到的部分
        }

        return (entries, bytes);
    }

    private static bool DeletePermanent(ScanItem item)
    {
        if (item.IsDirectory)
        {
            Directory.Delete(item.FullPath, true);
        }
        else
        {
            File.Delete(item.FullPath);
        }

        return true;
    }
}
