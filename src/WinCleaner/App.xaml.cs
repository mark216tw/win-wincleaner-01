using System.Windows;
using System.Windows.Threading;
using Com.WinCleaner.Services;
using Com.WinCleaner.Services.Deletion;
using Com.WinCleaner.Services.DiskAnalysis;
using Com.WinCleaner.Services.Interfaces;
using Com.WinCleaner.Services.Scanners;
using Com.WinCleaner.ViewModels;
using Com.WinCleaner.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner;

public partial class App : Application
{
    private IHost? _host;
    private SingleInstanceService? _singleInstance;
    private ILogger<App>? _logger;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new SingleInstanceService();
        if (!_singleInstance.TryAcquire())
        {
            SingleInstanceService.SignalExistingInstance();
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            _host = Host.CreateDefaultBuilder(e.Args)
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddProvider(new FileLoggerProvider());
                    logging.SetMinimumLevel(LogLevel.Information);
                })
                .ConfigureServices(services =>
                {
                    services.AddSingleton<ISettingsService, SettingsService>();
                    services.AddSingleton<IThemeService, ThemeService>();
                    services.AddSingleton<IWindowStateService, WindowStateService>();
                    services.AddSingleton<IElevationService, ElevationService>();
                    services.AddSingleton<IDiskInfoService, DiskInfoService>();
                    services.AddSingleton<IExclusionService, ExclusionService>();
                    services.AddSingleton<IQuarantineService, QuarantineService>();
                    services.AddSingleton<IDeletionService, DeletionService>();
                    services.AddSingleton<INotificationService, NotificationService>();
                    services.AddSingleton<ICustomScanRuleService, CustomScanRuleService>();
                    services.AddSingleton<ICleanupHistoryService, CleanupHistoryService>();
                    services.AddSingleton<IDirectoryAnalyzerService, DirectoryAnalyzerService>();
                    services.AddSingleton<SystemCleanerScanner>();
                    services.AddSingleton<BrowserCacheScanner>();
                    services.AddSingleton<DeveloperCacheScanner>();
                    services.AddSingleton<SmartAnalyzerScanner>();
                    services.AddSingleton<CustomScanScanner>();
                    services.AddSingleton<MainViewModel>();
                    services.AddSingleton<MainWindow>();
                })
                .Build();

            await _host.StartAsync();
            _logger = _host.Services.GetRequiredService<ILogger<App>>();

            var settingsService = _host.Services.GetRequiredService<ISettingsService>();
            await settingsService.LoadAsync();

            var elevationService = _host.Services.GetRequiredService<IElevationService>();
            if (settingsService.Current.StartAsAdministrator && !elevationService.IsRunningAsAdministrator)
            {
                _singleInstance.Release();
                if (elevationService.TryRestartAsAdministrator())
                {
                    _logger.LogInformation("依設定自動以系統管理員身分重新啟動。");
                    Shutdown();
                    return;
                }

                // 使用者取消 UAC 或啟動失敗時，取回單一實例鎖定並以一般權限繼續
                if (!_singleInstance.TryAcquire())
                {
                    _logger.LogWarning("取消提權後無法重新取得單一實例鎖定（可能已有另一個實例啟動），將喚醒既有視窗。");
                    SingleInstanceService.SignalExistingInstance();
                    Shutdown();
                    return;
                }

                _logger.LogWarning("自動提權未完成，改以一般權限繼續啟動。");
            }

            var exclusionService = _host.Services.GetRequiredService<IExclusionService>();
            await exclusionService.LoadAsync();

            var customRuleService = _host.Services.GetRequiredService<ICustomScanRuleService>();
            await customRuleService.LoadAsync();

            var historyService = _host.Services.GetRequiredService<ICleanupHistoryService>();
            await historyService.LoadAsync();

            var themeService = _host.Services.GetRequiredService<IThemeService>();
            themeService.Initialize();

            var mainWindow = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
            mainWindow.Show();

            _singleInstance.StartListening(() =>
                Dispatcher.Invoke(() => mainWindow.BringToFront()));

            _logger.LogInformation("WinCleaner 啟動完成。");
        }
        catch (Exception ex)
        {
            _logger?.LogCritical(ex, "啟動過程中發生未預期的錯誤");
            MessageBox.Show(
                $"WinCleaner 啟動失敗：{ex.Message}",
                "WinCleaner",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            try
            {
                var settingsService = _host.Services.GetService<ISettingsService>();
                if (settingsService is not null)
                {
                    settingsService.SaveAsync().GetAwaiter().GetResult();
                }

                if (_host.Services.GetService<IThemeService>() is IDisposable disposableTheme)
                {
                    disposableTheme.Dispose();
                }

                _host.StopAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "結束應用程式時儲存或釋放資源發生異常。");
            }
            finally
            {
                _host.Dispose();
            }
        }

        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "未處理的 UI 執行緒例外");
        MessageBox.Show(
            $"發生未預期的錯誤：{e.Exception.Message}",
            "WinCleaner",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            _logger?.LogCritical(ex, "未處理的非 UI 執行緒例外（IsTerminating={IsTerminating}）", e.IsTerminating);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "未觀察的背景工作例外");
        e.SetObserved();
    }
}
