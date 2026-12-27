using Com.WinCleaner.Models;

namespace Com.WinCleaner.Services.Interfaces;

public interface IExclusionService
{
    IReadOnlyList<ExclusionRule> Rules { get; }
    Task LoadAsync(CancellationToken cancellationToken = default);
    Task AddRuleAsync(string pattern, bool isDirectory, string description = "", CancellationToken cancellationToken = default);
    Task RemoveRuleAsync(string pattern, CancellationToken cancellationToken = default);
    bool IsExcluded(string path);
    bool IsExcludedNormalized(ReadOnlySpan<char> normalizedPath);

    /// <summary>系統或使用者的關鍵目錄：內容可清理，但整個目錄不可刪除。</summary>
    bool IsCriticalDirectory(string path);

    /// <summary>Windows 與 Program Files 本身及其內容：空間視覺化只能檢視，不可刪除。</summary>
    bool IsViewOnlyLocation(string path);

    /// <summary>資料夾內是否含有受保護或白名單項目。</summary>
    bool ContainsExcludedContent(string directory, CancellationToken cancellationToken = default);
}
