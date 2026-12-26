using System.IO;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.Services.Deletion;

public sealed class DeletionService : IDeletionService
{
    private const long ProgressIntervalMs = 100;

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
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(async () =>
        {
            var deleted = 0;
            var skipped = 0;
            var failed = 0;
            long freedBytes = 0;
            var errors = new List<string>();
            var deletedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var eligibleItems = new List<ScanItem>(items.Count);
            var lastReportTicks = Environment.TickCount64;

            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReportProgressThrottled(progress, item.FullPath, ref lastReportTicks);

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

                    continue;
                }

                if (_exclusionService.IsExcluded(item.FullPath))
                {
                    skipped++;
                    continue;
                }

                var exists = item.IsDirectory
                    ? Directory.Exists(item.FullPath)
                    : File.Exists(item.FullPath);
                if (!exists)
                {
                    skipped++;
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
                        progress?.Report($"正在批次移至隔離區（{eligibleItems.Count} 項）…");
                        var batchPayload = eligibleItems
                            .Select(i => (i.FullPath, i.IsDirectory, i.SizeBytes))
                            .ToList();
                        var moved = await _quarantineService.MoveBatchToQuarantineAsync(
                            batchPayload,
                            cancellationToken).ConfigureAwait(false);

                        foreach (var item in eligibleItems)
                        {
                            if (moved.ContainsKey(item.FullPath))
                            {
                                deleted++;
                                freedBytes += item.SizeBytes;
                                deletedPaths.Add(item.FullPath);
                            }
                            else
                            {
                                skipped++;
                            }
                        }

                        break;
                    }

                    case DeleteStrategy.Permanent:
                    {
                        foreach (var item in eligibleItems)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            ReportProgressThrottled(progress, item.FullPath, ref lastReportTicks);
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
                                }
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                                skipped++;
                                _logger.LogWarning(ex, "略過無法刪除的項目（可能使用中或權限不足）：{Path}", item.FullPath);
                            }
                            catch (Exception ex)
                            {
                                failed++;
                                errors.Add($"{item.DisplayName}: {ex.Message}");
                                _logger.LogError(ex, "刪除項目失敗：{Path}", item.FullPath);
                            }
                        }

                        break;
                    }

                    default:
                    {
                        progress?.Report($"正在批次移至資源回收筒（{eligibleItems.Count} 項）…");
                        var paths = eligibleItems.Select(i => i.FullPath).ToList();
                        var recycled = RecycleBinHelper.MoveBatchToRecycleBin(paths);

                        foreach (var item in eligibleItems)
                        {
                            if (recycled.Contains(item.FullPath))
                            {
                                deleted++;
                                freedBytes += item.SizeBytes;
                                deletedPaths.Add(item.FullPath);
                            }
                            else
                            {
                                skipped++;
                            }
                        }

                        break;
                    }
                }
            }

            return new DeleteResult
            {
                DeletedCount = deleted,
                SkippedCount = skipped,
                FailedCount = failed,
                FreedBytes = freedBytes,
                Errors = errors,
                DeletedPaths = deletedPaths
            };
        }, cancellationToken);
    }

    private static void ReportProgressThrottled(IProgress<string>? progress, string message, ref long lastReportTicks)
    {
        if (progress is null)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (now - lastReportTicks >= ProgressIntervalMs)
        {
            lastReportTicks = now;
            progress.Report(message);
        }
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
