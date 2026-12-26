namespace Com.WinCleaner.Models;

public sealed class ScanResult
{
    public IReadOnlyList<ScanItem> Items { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public int SkippedCount { get; init; }
    public bool HasRunningBrowsers { get; init; }
    public IReadOnlyList<string> RunningBrowsers { get; init; } = [];

    public long TotalBytes => Items.Sum(item => item.SizeBytes);
}
