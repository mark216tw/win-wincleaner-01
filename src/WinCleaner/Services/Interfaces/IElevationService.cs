namespace Com.WinCleaner.Services.Interfaces;

public interface IElevationService
{
    bool IsRunningAsAdministrator { get; }
    bool TryRestartAsAdministrator();
}
