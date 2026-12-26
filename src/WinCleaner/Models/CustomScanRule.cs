using CommunityToolkit.Mvvm.ComponentModel;

namespace Com.WinCleaner.Models;

public sealed partial class CustomScanRule : ObservableObject
{
    [ObservableProperty]
    private bool _isEnabled = true;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string Name { get; set; }
    public required string FolderPath { get; set; }
    public bool IncludeSubdirectories { get; set; } = true;
    public string Extensions { get; set; } = string.Empty;
    public long MinSizeMb { get; set; }
    public int MinDaysSinceAccess { get; set; }
    public RiskLevel RiskLevel { get; set; } = RiskLevel.Review;

    public string FilterSummary
    {
        get
        {
            var parts = new List<string>();
            parts.Add(string.IsNullOrWhiteSpace(Extensions) ? "所有副檔名" : Extensions);
            if (MinSizeMb > 0)
            {
                parts.Add($">= {MinSizeMb} MB");
            }

            if (MinDaysSinceAccess > 0)
            {
                parts.Add($"> {MinDaysSinceAccess} 天未存取");
            }

            parts.Add(IncludeSubdirectories ? "含子資料夾" : "僅此層");
            return string.Join(" · ", parts);
        }
    }
}
