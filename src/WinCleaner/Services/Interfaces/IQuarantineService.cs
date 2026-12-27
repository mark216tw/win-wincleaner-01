using Com.WinCleaner.Models;

namespace Com.WinCleaner.Services.Interfaces;

public interface IQuarantineService
{
    Task<IReadOnlyList<QuarantineEntry>> GetEntriesAsync(CancellationToken cancellationToken = default);
    Task<QuarantineEntry?> MoveToQuarantineAsync(string path, bool isDirectory, long sizeBytes, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, QuarantineEntry>> MoveBatchToQuarantineAsync(
        IReadOnlyCollection<(string Path, bool IsDirectory, long SizeBytes)> items,
        CancellationToken cancellationToken = default,
        IProgress<(int Done, int Total, string CurrentPath)>? progress = null);
    Task<bool> RestoreAsync(
        QuarantineEntry entry,
        CancellationToken cancellationToken = default,
        Action<string>? onFailure = null);
    Task<bool> DeletePermanentlyAsync(QuarantineEntry entry, CancellationToken cancellationToken = default);
    Task<int> GetExpiredCountAsync(int reminderDays, CancellationToken cancellationToken = default);
}
