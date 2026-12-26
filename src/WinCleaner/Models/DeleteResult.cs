namespace Com.WinCleaner.Models;

public sealed class DeleteResult
{
    public int DeletedCount { get; init; }
    public int SkippedCount { get; init; }
    public int FailedCount { get; init; }
    public long FreedBytes { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
    public IReadOnlySet<string> DeletedPaths { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
}
