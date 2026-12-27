using Com.WinCleaner.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Com.WinCleaner.Models;

public sealed partial class ScanItem : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public required string FullPath { get; init; }
    public required string DisplayName { get; init; }
    public required string GroupName { get; init; }
    public required ScanCategory Category { get; init; }
    public required RiskLevel RiskLevel { get; init; }
    public long SizeBytes { get; init; }
    public DateTime LastAccessTime { get; init; }
    public bool IsDirectory { get; init; }
    public bool RequiresAdmin { get; init; }
    public string Reason { get; init; } = string.Empty;

    public string FormattedSize => ByteSizeFormatter.Format(SizeBytes);

    public string RiskLabel => RiskLevel switch
    {
        RiskLevel.Safe => "安全可刪",
        RiskLevel.Review => "建議確認",
        _ => "謹慎保留"
    };

    public string LastAccessText => LastAccessTime == default ? string.Empty : LastAccessTime.ToString("yyyy-MM-dd");

    public override string ToString() => DisplayName;
}
