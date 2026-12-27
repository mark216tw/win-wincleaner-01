using Com.WinCleaner.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Com.WinCleaner.Models;

public sealed partial class QuarantineEntry : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public required string Id { get; init; }
    public required string OriginalPath { get; init; }
    public required string QuarantinedPath { get; init; }
    public required string DriveRoot { get; init; }
    public long SizeBytes { get; init; }
    public bool IsDirectory { get; init; }
    public DateTime QuarantinedAtUtc { get; init; }

    public string DisplayName => System.IO.Path.GetFileName(OriginalPath.TrimEnd('\\'));
    public string FormattedSize => ByteSizeFormatter.Format(SizeBytes);
    public string QuarantinedDateText => QuarantinedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public double AgeDays => (DateTime.UtcNow - QuarantinedAtUtc).TotalDays;

    public override string ToString() => DisplayName;
}
