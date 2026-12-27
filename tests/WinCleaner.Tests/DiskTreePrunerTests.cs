using Xunit;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;

namespace Com.WinCleaner.Tests;

public sealed class DiskTreePrunerTests
{
    [Fact]
    public void Remove_SubtractsFromAllAncestorsAndRecalculatesPercentages()
    {
        var file = Node("f", isDirectory: false, size: 30, files: 1);
        var sibling = Node("s", isDirectory: false, size: 10, files: 1);
        var sub = Node("sub", isDirectory: true, size: 40, files: 2);
        sub.Children.AddRange([file, sibling]);
        var other = Node("o", isDirectory: false, size: 60, files: 1);
        var root = Node("root", isDirectory: true, size: 100, files: 3);
        root.Children.AddRange([sub, other]);

        DiskTreePruner.Remove([root, sub], file);

        Assert.Equal(70, root.SizeBytes);
        Assert.Equal(2, root.FileCount);
        Assert.Equal(10, sub.SizeBytes);
        Assert.Equal(100, sibling.PercentageOfParent);
        Assert.Equal(14.3, sub.PercentageOfParent);
        Assert.DoesNotContain(file, sub.Children);
    }

    private static DiskTreeNode Node(string name, bool isDirectory, long size, int files) => new()
    {
        Name = name,
        FullPath = name,
        IsDirectory = isDirectory,
        SizeBytes = size,
        FileCount = files
    };
}
