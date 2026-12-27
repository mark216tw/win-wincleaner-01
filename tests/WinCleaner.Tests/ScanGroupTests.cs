using Xunit;
using Com.WinCleaner.Models;

namespace Com.WinCleaner.Tests;

public sealed class ScanGroupTests
{
    [Fact]
    public void Build_GroupsByNameAndRisk_OrderedBySize()
    {
        var groups = ScanGroup.Build(
        [
            Item("A", RiskLevel.Safe, 10, selected: true),
            Item("A", RiskLevel.Safe, 20, selected: false),
            Item("A", RiskLevel.Review, 5, selected: false),
            Item("B", RiskLevel.Safe, 100, selected: true)
        ]);

        Assert.Equal(["B", "A", "A"], groups.Select(g => g.Name));
        Assert.Equal(30, groups[1].SizeBytes);
        Assert.Null(groups[1].SelectionState);
        Assert.False(groups[2].SelectionState);
        Assert.True(groups[0].SelectionState);
    }

    [Fact]
    public void RefreshSelection_ReflectsItemChanges()
    {
        var group = ScanGroup.Build([Item("A", RiskLevel.Safe, 1, selected: false)])[0];

        group.Items[0].IsSelected = true;
        group.RefreshSelection();

        Assert.True(group.SelectionState);
        Assert.Equal(1, group.SelectedCount);
    }

    private static ScanItem Item(string group, RiskLevel risk, long size, bool selected) => new()
    {
        FullPath = $@"C:\temp\{Guid.NewGuid():N}",
        DisplayName = "item",
        GroupName = group,
        Category = ScanCategory.TempFile,
        RiskLevel = risk,
        SizeBytes = size,
        IsSelected = selected
    };
}
