using System.Diagnostics;
using System.Security.Principal;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.Services;

public sealed class ElevationService : IElevationService
{
    private readonly SingleInstanceService _singleInstance;
    private readonly ILogger<ElevationService> _logger;

    public ElevationService(SingleInstanceService singleInstance, ILogger<ElevationService> logger)
    {
        _singleInstance = singleInstance;
        _logger = logger;
    }

    public bool IsRunningAsAdministrator
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public bool TryRestartAsAdministrator()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return false;
        }

        // 必須先釋放單一實例鎖定，否則新程序可能在本程序結束前啟動而自行退出
        _singleInstance.Release();
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(startInfo);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "使用者取消或無法以系統管理員身分重新啟動");
            if (!_singleInstance.TryAcquire())
            {
                _logger.LogWarning("取消提權後無法重新取得單一實例鎖定（可能已有另一個實例啟動）。");
            }

            return false;
        }
    }
}
