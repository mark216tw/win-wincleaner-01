using System.IO;
using System.Text.Json;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.Services.Deletion;

public sealed class QuarantineService : IQuarantineService
{
    public const string QuarantineFolderName = ".WinCleanerQuarantine";
    private const string IndexFileName = "index.json";
    private const int MinIndexChunkSize = 200;
    private const int MaxIndexChunks = 20;
    private const int HResultNotSameDevice = unchecked((int)0x80070011);

    private readonly ILogger<QuarantineService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<string, string?> _resolveRoot;

    /// <param name="logger">記錄器。</param>
    /// <param name="resolveRoot">由完整路徑決定隔離區所在根目錄；預設為磁碟機根目錄。</param>
    public QuarantineService(ILogger<QuarantineService> logger, Func<string, string?>? resolveRoot = null)
    {
        _logger = logger;
        _resolveRoot = resolveRoot ?? Path.GetPathRoot;
    }

    public async Task<IReadOnlyList<QuarantineEntry>> GetEntriesAsync(CancellationToken cancellationToken = default)
    {
        var all = new List<QuarantineEntry>();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                var entries = await LoadDriveIndexAsync(drive.RootDirectory.FullName, cancellationToken)
                    .ConfigureAwait(false);
                var missingCount = 0;
                foreach (var entry in entries)
                {
                    var exists = entry.IsDirectory
                        ? Directory.Exists(entry.QuarantinedPath)
                        : File.Exists(entry.QuarantinedPath);
                    if (exists)
                    {
                        all.Add(entry);
                    }
                    else
                    {
                        missingCount++;
                    }
                }

                if (missingCount > 0)
                {
                    _logger.LogWarning(
                        "隔離區索引（{Drive}）中有 {Count} 筆項目的實體檔案已不存在（略過顯示）。",
                        drive.RootDirectory.FullName,
                        missingCount);
                }
            }
        }
        finally
        {
            _gate.Release();
        }

        return all.OrderByDescending(e => e.QuarantinedAtUtc).ToList();
    }

    public async Task<QuarantineEntry?> MoveToQuarantineAsync(
        string path,
        bool isDirectory,
        long sizeBytes,
        CancellationToken cancellationToken = default)
    {
        var results = await MoveBatchToQuarantineAsync(
            [(path, isDirectory, sizeBytes)],
            cancellationToken).ConfigureAwait(false);
        return results.TryGetValue(path, out var entry) ? entry : null;
    }

    public async Task<IReadOnlyDictionary<string, QuarantineEntry>> MoveBatchToQuarantineAsync(
        IReadOnlyCollection<(string Path, bool IsDirectory, long SizeBytes)> items,
        CancellationToken cancellationToken = default,
        IProgress<(int Done, int Total, string CurrentPath)>? progress = null)
    {
        var moved = new Dictionary<string, QuarantineEntry>(StringComparer.OrdinalIgnoreCase);
        if (items.Count == 0)
        {
            return moved;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var indicesByDrive = new Dictionary<string, List<QuarantineEntry>>(StringComparer.OrdinalIgnoreCase);
            var all = items.ToList();
            var total = all.Count;
            // 分批「先寫索引、再搬移」；批量隨總數放大，避免大量檔案時反覆改寫索引
            var chunkSize = Math.Max(MinIndexChunkSize, total / MaxIndexChunks);
            var done = 0;
            var lastReportTicks = Environment.TickCount64;

            for (var offset = 0; offset < total && !cancellationToken.IsCancellationRequested; offset += chunkSize)
            {
                var planned = new List<QuarantineEntry>();
                foreach (var (path, isDirectory, sizeBytes) in all.Skip(offset).Take(chunkSize))
                {
                    var entry = PlanEntry(path, isDirectory, sizeBytes);
                    if (entry is not null)
                    {
                        planned.Add(entry);
                    }
                }

                // 索引寫入失敗的磁碟機，本批一律不搬移
                var ready = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var group in planned.GroupBy(e => e.DriveRoot, StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        EnsureQuarantineFolder(group.Key);
                        if (!indicesByDrive.TryGetValue(group.Key, out var index))
                        {
                            index = await LoadDriveIndexAsync(group.Key, CancellationToken.None).ConfigureAwait(false);
                            indicesByDrive[group.Key] = index;
                        }

                        index.AddRange(group);
                        await SaveDriveIndexAsync(group.Key, index, CancellationToken.None).ConfigureAwait(false);
                        ready.Add(group.Key);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "寫入隔離區索引失敗，略過該磁碟機的搬移：{Drive}", group.Key);
                    }
                }

                var notMoved = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in planned)
                {
                    if (!ready.Contains(entry.DriveRoot) ||
                        cancellationToken.IsCancellationRequested ||
                        !TryMove(entry))
                    {
                        notMoved.Add(entry.Id);
                    }
                    else
                    {
                        moved[entry.OriginalPath] = entry;
                    }

                    done++;
                    var now = Environment.TickCount64;
                    if (progress is not null && (done == 1 || done == total || now - lastReportTicks >= 100))
                    {
                        lastReportTicks = now;
                        progress.Report((done, total, entry.OriginalPath));
                    }
                }

                foreach (var driveRoot in ready)
                {
                    var index = indicesByDrive[driveRoot];
                    if (index.RemoveAll(e => notMoved.Contains(e.Id)) == 0)
                    {
                        continue;
                    }

                    try
                    {
                        await SaveDriveIndexAsync(driveRoot, index, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        // 多出的索引項目沒有實體檔案，列表時會自動略過
                        _logger.LogWarning(ex, "更新隔離區索引失敗：{Drive}", driveRoot);
                    }
                }
            }
        }
        finally
        {
            _gate.Release();
        }

        return moved;
    }

    private QuarantineEntry? PlanEntry(string path, bool isDirectory, long sizeBytes)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var driveRoot = _resolveRoot(Path.GetFullPath(path));
        var exists = isDirectory ? Directory.Exists(path) : File.Exists(path);
        if (string.IsNullOrWhiteSpace(driveRoot) || !exists)
        {
            return null;
        }

        var id = Guid.NewGuid().ToString("N");
        return new QuarantineEntry
        {
            Id = id,
            OriginalPath = path,
            QuarantinedPath = Path.Combine(driveRoot, QuarantineFolderName, $"{id}_{Path.GetFileName(path.TrimEnd('\\'))}"),
            DriveRoot = driveRoot,
            SizeBytes = sizeBytes,
            IsDirectory = isDirectory,
            QuarantinedAtUtc = DateTime.UtcNow
        };
    }

    private bool TryMove(QuarantineEntry entry)
    {
        try
        {
            if (entry.IsDirectory)
            {
                Directory.Move(entry.OriginalPath, entry.QuarantinedPath);
            }
            else
            {
                File.Move(entry.OriginalPath, entry.QuarantinedPath);
            }

            return true;
        }
        catch (IOException ex) when (ex.HResult == HResultNotSameDevice)
        {
            _logger.LogWarning(ex, "跨磁碟區無法直接移至同碟隔離區（可能為掛載點或連結）：{Path}", entry.OriginalPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "移至隔離區失敗：{Path}", entry.OriginalPath);
        }

        return false;
    }

    public async Task<bool> RestoreAsync(QuarantineEntry entry, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var destination = entry.OriginalPath;
            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            if (entry.IsDirectory)
            {
                if (!Directory.Exists(entry.QuarantinedPath))
                {
                    return false;
                }

                if (Directory.Exists(destination))
                {
                    destination += $"_restored_{DateTime.Now:yyyyMMddHHmmss}";
                }

                Directory.Move(entry.QuarantinedPath, destination);
            }
            else
            {
                if (!File.Exists(entry.QuarantinedPath))
                {
                    return false;
                }

                if (File.Exists(destination))
                {
                    var dir = Path.GetDirectoryName(destination) ?? entry.DriveRoot;
                    var stem = Path.GetFileNameWithoutExtension(destination);
                    var ext = Path.GetExtension(destination);
                    destination = Path.Combine(dir, $"{stem}_restored_{DateTime.Now:yyyyMMddHHmmss}{ext}");
                }

                File.Move(entry.QuarantinedPath, destination);
            }

            var entries = await LoadDriveIndexAsync(entry.DriveRoot, cancellationToken).ConfigureAwait(false);
            entries.RemoveAll(e => string.Equals(e.Id, entry.Id, StringComparison.Ordinal));
            await SaveDriveIndexAsync(entry.DriveRoot, entries, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "從隔離區還原失敗：{Path}", entry.QuarantinedPath);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeletePermanentlyAsync(QuarantineEntry entry, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (entry.IsDirectory)
            {
                if (Directory.Exists(entry.QuarantinedPath))
                {
                    Directory.Delete(entry.QuarantinedPath, true);
                }
            }
            else
            {
                if (File.Exists(entry.QuarantinedPath))
                {
                    File.Delete(entry.QuarantinedPath);
                }
            }

            var entries = await LoadDriveIndexAsync(entry.DriveRoot, cancellationToken).ConfigureAwait(false);
            entries.RemoveAll(e => string.Equals(e.Id, entry.Id, StringComparison.Ordinal));
            await SaveDriveIndexAsync(entry.DriveRoot, entries, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "永久刪除隔離項目失敗：{Path}", entry.QuarantinedPath);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<int> GetExpiredCountAsync(int reminderDays, CancellationToken cancellationToken = default)
    {
        var entries = await GetEntriesAsync(cancellationToken).ConfigureAwait(false);
        return entries.Count(e => e.AgeDays >= reminderDays);
    }

    private static string EnsureQuarantineFolder(string driveRoot)
    {
        var qDir = Path.Combine(driveRoot, QuarantineFolderName);
        if (!Directory.Exists(qDir))
        {
            var info = Directory.CreateDirectory(qDir);
            info.Attributes |= FileAttributes.Hidden | FileAttributes.System;
        }

        return qDir;
    }

    private async Task<List<QuarantineEntry>> LoadDriveIndexAsync(
        string driveRoot,
        CancellationToken cancellationToken)
    {
        var indexPath = Path.Combine(driveRoot, QuarantineFolderName, IndexFileName);
        if (!File.Exists(indexPath))
        {
            return [];
        }

        try
        {
            await using var stream = File.OpenRead(indexPath);
            return await JsonSerializer.DeserializeAsync(
                stream,
                WinCleanerJsonContext.Default.ListQuarantineEntry,
                cancellationToken).ConfigureAwait(false) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            var backupPath = AtomicFileWriter.BackupCorruptFile(indexPath);
            _logger.LogWarning(
                ex,
                "讀取隔離區索引失敗，已嘗試備份損毀檔案以防止靜默覆蓋：{IndexPath} -> {BackupPath}",
                indexPath,
                backupPath ?? "(備份失敗)");
            return [];
        }
    }

    private static async Task SaveDriveIndexAsync(
        string driveRoot,
        List<QuarantineEntry> entries,
        CancellationToken cancellationToken)
    {
        var qDir = EnsureQuarantineFolder(driveRoot);
        var indexPath = Path.Combine(qDir, IndexFileName);
        await AtomicFileWriter.WriteJsonAsync(
            indexPath,
            entries,
            WinCleanerJsonContext.Default.ListQuarantineEntry,
            cancellationToken).ConfigureAwait(false);
    }
}
