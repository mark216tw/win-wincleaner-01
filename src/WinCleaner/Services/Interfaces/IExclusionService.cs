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
}
