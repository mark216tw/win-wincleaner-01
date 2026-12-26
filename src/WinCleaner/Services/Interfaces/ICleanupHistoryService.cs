using Com.WinCleaner.Models;

namespace Com.WinCleaner.Services.Interfaces;

public interface ICleanupHistoryService
{
    CleanupHistoryState State { get; }
    event EventHandler? HistoryChanged;
    Task LoadAsync(CancellationToken cancellationToken = default);
    Task RecordAsync(CleanupHistoryEntry entry, CancellationToken cancellationToken = default);
    void RecordScanSummary(string moduleName, int itemCount, int safeCount, long totalBytes);
}
