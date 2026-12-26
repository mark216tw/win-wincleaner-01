using Com.WinCleaner.Models;

namespace Com.WinCleaner.Services.Interfaces;

public interface IScannerService
{
    Task<ScanResult> ScanAsync(
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
