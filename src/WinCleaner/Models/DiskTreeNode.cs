using Com.WinCleaner.Helpers;

namespace Com.WinCleaner.Models;

public sealed class DiskTreeNode
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public bool IsDirectory { get; init; }
    public long SizeBytes { get; set; }
    public int FileCount { get; set; }
    public DateTime LastWriteTime { get; init; }
    public double PercentageOfParent { get; set; }
    public List<DiskTreeNode> Children { get; } = [];

    public string TypeLabel => IsDirectory ? "資料夾" : "檔案";
    public string FormattedSize => ByteSizeFormatter.Format(SizeBytes);
    public string PercentageText => $"{PercentageOfParent:0.0}%";

    public override string ToString() => Name;
}
