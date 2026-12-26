using Com.WinCleaner.Models;

namespace Com.WinCleaner.Services.Interfaces;

public interface IDeletionService
{
    Task<DeleteResult> DeleteAsync(
        IReadOnlyCollection<ScanItem> items,
        DeleteStrategy strategy,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default);
}
