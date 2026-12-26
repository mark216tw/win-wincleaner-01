using System.IO;
using System.Text.Json;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.Services;

public sealed class CleanupHistoryService : ICleanupHistoryService
{
    private const int MaxRecentEntries = 50;
    private readonly string _filePath;
    private readonly ILogger<CleanupHistoryService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public CleanupHistoryService(ILogger<CleanupHistoryService> logger, string? storageDirectory = null)
    {
        _logger = logger;
        var baseDir = string.IsNullOrWhiteSpace(storageDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinCleaner")
            : storageDirectory;
        _filePath = Path.Combine(baseDir, "cleanup_history.json");
    }

    public CleanupHistoryState State { get; private set; } = new();

    public event EventHandler? HistoryChanged;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_filePath))
            {
                State = new CleanupHistoryState();
                return;
            }

            await using var stream = File.OpenRead(_filePath);
            var loaded = await JsonSerializer.DeserializeAsync(
                stream,
                WinCleanerJsonContext.Default.CleanupHistoryState,
                cancellationToken).ConfigureAwait(false);
            State = loaded ?? new CleanupHistoryState();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "讀取清理紀錄失敗，改用預設空紀錄。");
            State = new CleanupHistoryState();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RecordAsync(CleanupHistoryEntry entry, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            State.TotalFreedBytes += Math.Max(0, entry.FreedBytes);
            State.TotalDeletedCount += Math.Max(0, entry.DeletedCount);
            State.RecentEntries.Insert(0, entry);
            if (State.RecentEntries.Count > MaxRecentEntries)
            {
                State.RecentEntries.RemoveRange(MaxRecentEntries, State.RecentEntries.Count - MaxRecentEntries);
            }

            await AtomicFileWriter.WriteJsonAsync(
                _filePath,
                State,
                WinCleanerJsonContext.Default.CleanupHistoryState,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "寫入清理紀錄失敗。");
        }
        finally
        {
            _gate.Release();
        }

        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RecordScanSummary(string moduleName, int itemCount, int safeCount, long totalBytes)
    {
        State.LastScanTimestamp = DateTime.Now;
        State.LastScanModuleName = moduleName;
        State.LastScanItemCount = itemCount;
        State.LastScanSafeCount = safeCount;
        State.LastScanBytes = totalBytes;
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }
}
