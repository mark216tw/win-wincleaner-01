using Com.WinCleaner.Helpers;

namespace Com.WinCleaner.Models;

public sealed class DiskDriveInfo
{
    public required string DriveLetter { get; init; }
    public required string VolumeLabel { get; init; }
    public required string MediaType { get; init; }
    public required string FileSystem { get; init; }
    public long TotalBytes { get; init; }
    public long FreeBytes { get; init; }

    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);

    public double UsedPercentage =>
        TotalBytes > 0 ? Math.Round((double)UsedBytes / TotalBytes * 100.0, 1) : 0.0;

    public bool IsHighUsage => UsedPercentage >= 85.0 && UsedPercentage < 95.0;
    public bool IsCriticalUsage => UsedPercentage >= 95.0;

    public string DisplayName =>
        string.IsNullOrWhiteSpace(VolumeLabel)
            ? $"本機磁碟 ({DriveLetter})"
            : $"{VolumeLabel} ({DriveLetter})";

    public string CapacitySummary =>
        $"已使用 {ByteSizeFormatter.Format(UsedBytes)} / 總計 {ByteSizeFormatter.Format(TotalBytes)}（剩餘 {ByteSizeFormatter.Format(FreeBytes)}）";

    public override string ToString() => DisplayName;
}
