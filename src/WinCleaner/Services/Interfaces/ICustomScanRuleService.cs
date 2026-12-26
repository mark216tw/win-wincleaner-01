using Com.WinCleaner.Models;

namespace Com.WinCleaner.Services.Interfaces;

public interface ICustomScanRuleService
{
    IReadOnlyList<CustomScanRule> Rules { get; }
    Task LoadAsync(CancellationToken cancellationToken = default);
    Task AddOrUpdateAsync(CustomScanRule rule, CancellationToken cancellationToken = default);
    Task RemoveAsync(string ruleId, CancellationToken cancellationToken = default);
    Task SaveAsync(CancellationToken cancellationToken = default);
}
