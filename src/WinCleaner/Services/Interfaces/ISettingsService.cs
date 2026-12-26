using Com.WinCleaner.Models;

namespace Com.WinCleaner.Services.Interfaces;

public interface ISettingsService
{
    AppSettings Current { get; }
    Task LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(CancellationToken cancellationToken = default);
}
