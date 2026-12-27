using Com.WinCleaner.Models;

namespace Com.WinCleaner.Helpers;

public static class DiskTreePruner
{
    /// <summary>
    /// 從樹中移除已刪除的節點，並扣除各上層資料夾的大小與檔案數。
    /// <paramref name="ancestors"/> 依根目錄到直接父層的順序排列。
    /// </summary>
    public static void Remove(IReadOnlyList<DiskTreeNode> ancestors, DiskTreeNode node)
    {
        if (ancestors.Count == 0 || !ancestors[^1].Children.Remove(node))
        {
            return;
        }

        var removedFiles = node.IsDirectory ? node.FileCount : 1;
        foreach (var ancestor in ancestors)
        {
            ancestor.SizeBytes = Math.Max(0, ancestor.SizeBytes - node.SizeBytes);
            ancestor.FileCount = Math.Max(0, ancestor.FileCount - removedFiles);
        }

        foreach (var ancestor in ancestors)
        {
            foreach (var child in ancestor.Children)
            {
                child.PercentageOfParent = ancestor.SizeBytes > 0
                    ? Math.Round(100.0 * child.SizeBytes / ancestor.SizeBytes, 1)
                    : 0;
            }
        }
    }
}
