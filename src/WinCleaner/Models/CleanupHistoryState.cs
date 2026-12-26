namespace Com.WinCleaner.Models;

public sealed class CleanupHistoryState
{
    public long TotalFreedBytes { get; set; }
    public int TotalDeletedCount { get; set; }
    public DateTime? LastScanTimestamp { get; set; }
    public string? LastScanModuleName { get; set; }
    public int LastScanItemCount { get; set; }
    public int LastScanSafeCount { get; set; }
    public long LastScanBytes { get; set; }
    public List<CleanupHistoryEntry> RecentEntries { get; set; } = [];
}
