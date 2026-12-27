using System.Security;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Com.WinCleaner.Services;

public sealed class NotificationService : INotificationService
{
    private const string AppUserModelId = "Com.WinCleaner";
    private const string DisplayName = "WinCleaner";
    private const string RegistryKeyPath = $@"Software\Classes\AppUserModelId\{AppUserModelId}";

    private readonly ISettingsService _settingsService;
    private readonly ILogger<NotificationService> _logger;
    private bool _aumidRegistered;

    public NotificationService(ISettingsService settingsService, ILogger<NotificationService> logger)
    {
        _settingsService = settingsService;
        _logger = logger;
    }

    public void ShowCleanupCompleted(string title, string message)
    {
        if (!_settingsService.Current.EnableWindowsNotifications)
        {
            return;
        }

        try
        {
            EnsureAppUserModelIdRegistered();

            var safeTitle = SecurityElement.Escape(title) ?? DisplayName;
            var safeMessage = SecurityElement.Escape(message) ?? string.Empty;
            var toastXml =
                $"<toast><visual><binding template=\"ToastGeneric\">" +
                $"<text>{safeTitle}</text>" +
                $"<text>{safeMessage}</text>" +
                $"</binding></visual></toast>";

            var xmlDocument = new XmlDocument();
            xmlDocument.LoadXml(toastXml);

            var toast = new ToastNotification(xmlDocument);
            ToastNotificationManager.CreateToastNotifier(AppUserModelId).Show(toast);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "發送 Windows 通知失敗：{Title}", title);
        }
    }

    private void EnsureAppUserModelIdRegistered()
    {
        if (_aumidRegistered)
        {
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(RegistryKeyPath, writable: true);
        if (key is not null)
        {
            key.SetValue("DisplayName", DisplayName);
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                key.SetValue("IconUri", exePath);
            }
        }

        _aumidRegistered = true;
    }
}
