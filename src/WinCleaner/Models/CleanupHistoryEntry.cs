namespace Com.WinCleaner.Models;

public sealed class CleanupHistoryEntry
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public required string ModuleName { get; init; }
    public int DeletedCount { get; init; }
    public int SkippedCount { get; init; }
    public int FailedCount { get; init; }
    public long FreedBytes { get; init; }
    public DeleteStrategy Strategy { get; init; }
}
