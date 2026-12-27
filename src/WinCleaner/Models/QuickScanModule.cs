using Com.WinCleaner.Helpers;

namespace Com.WinCleaner.Models;

/// <summary>總覽一鍵掃描中，單一清理模組的摘要。</summary>
public sealed record QuickScanModule(string Key, string Title, int ItemCount, long SafeBytes, long TotalBytes)
{
    public string SafeText => ByteSizeFormatter.Format(SafeBytes);
    public string DetailText => $"共 {ItemCount:N0} 項，合計 {ByteSizeFormatter.Format(TotalBytes)}";
}
