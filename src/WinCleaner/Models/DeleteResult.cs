namespace Com.WinCleaner.Models;

public sealed class DeleteResult
{
    public int DeletedCount { get; init; }
    public int SkippedCount { get; init; }
    public int FailedCount { get; init; }

    /// <summary>永久刪除中途失敗、只刪掉一部分內容的資料夾數。</summary>
    public int PartialCount { get; init; }
    /// <summary>實際釋放的磁碟空間（永久刪除或清空資源回收筒）。</summary>
    public long FreedBytes { get; init; }

    /// <summary>移至資源回收筒或隔離區的大小；清空前仍占用磁碟空間。</summary>
    public long MovedBytes { get; init; }
    public bool IsCancelled { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
    public IReadOnlySet<string> DeletedPaths { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
}
