namespace Com.WinCleaner.Models;

public sealed class ExclusionRule
{
    public required string Pattern { get; init; }
    public required string Description { get; init; }
    public bool IsDirectory { get; init; }
    public DateTime AddedAtUtc { get; init; } = DateTime.UtcNow;
}
