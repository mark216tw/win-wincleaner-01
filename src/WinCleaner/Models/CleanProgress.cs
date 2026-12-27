namespace Com.WinCleaner.Models;

public sealed record CleanProgress(
    string CurrentPath,
    int ProcessedCount,
    int TotalCount,
    double Percent,
    bool IsIndeterminate = false);
