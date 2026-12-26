using System.IO;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Com.WinCleaner.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _tempDir;

    public SettingsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WinCleanerTests_Settings_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // 測試暫存目錄清理失敗不影響斷言
        }
    }

    [Fact]
    public async Task SaveAndLoadAsync_RoundTripsSettings()
    {
        var service = new SettingsService(NullLogger<SettingsService>.Instance, _tempDir);
        service.Current.DefaultDeleteStrategy = DeleteStrategy.Quarantine;
        service.Current.QuarantineReminderDays = 14;
        await service.SaveAsync();

        var reloaded = new SettingsService(NullLogger<SettingsService>.Instance, _tempDir);
        await reloaded.LoadAsync();

        Assert.Equal(DeleteStrategy.Quarantine, reloaded.Current.DefaultDeleteStrategy);
        Assert.Equal(14, reloaded.Current.QuarantineReminderDays);
    }

    [Fact]
    public async Task LoadAsync_CorruptFile_FallsBackToDefaults()
    {
        var path = Path.Combine(_tempDir, "settings.json");
        await File.WriteAllTextAsync(path, "{ broken json");

        var service = new SettingsService(NullLogger<SettingsService>.Instance, _tempDir);
        await service.LoadAsync();

        Assert.NotNull(service.Current);
        Assert.Equal(7, service.Current.QuarantineReminderDays);
    }
}
