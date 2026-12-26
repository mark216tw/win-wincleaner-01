using Com.WinCleaner.Models;

namespace Com.WinCleaner.Services.Interfaces;

public interface IDiskInfoService
{
    Task<IReadOnlyList<DiskDriveInfo>> GetDrivesAsync(CancellationToken cancellationToken = default);
}
