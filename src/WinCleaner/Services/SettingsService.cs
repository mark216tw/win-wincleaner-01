using System.IO;
using System.Text.Json;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.Services;

public sealed class SettingsService : ISettingsService
{
    private readonly string _settingsFilePath;
    private readonly ILogger<SettingsService> _logger;

    public SettingsService(ILogger<SettingsService> logger, string? storageDirectory = null)
    {
        _logger = logger;
        var appDataDir = string.IsNullOrWhiteSpace(storageDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinCleaner")
            : storageDirectory;
        _settingsFilePath = Path.Combine(appDataDir, "settings.json");
        Current = new AppSettings();
    }

    public AppSettings Current { get; private set; }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                Current = new AppSettings();
                return;
            }

            await using var stream = File.OpenRead(_settingsFilePath);
            var loaded = await JsonSerializer.DeserializeAsync(
                stream,
                WinCleanerJsonContext.Default.AppSettings,
                cancellationToken).ConfigureAwait(false);
            Current = loaded ?? new AppSettings();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "讀取設定檔失敗，改用預設值：{Path}", _settingsFilePath);
            Current = new AppSettings();
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await AtomicFileWriter.WriteJsonAsync(
                _settingsFilePath,
                Current,
                WinCleanerJsonContext.Default.AppSettings,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "儲存設定檔失敗：{Path}", _settingsFilePath);
        }
    }
}
