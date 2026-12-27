namespace Com.WinCleaner.Models;

public sealed record ScanProgress(string CurrentPath, int ItemsFound, long BytesFound, double? Percent = null);
