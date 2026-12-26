using System.IO;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services;
using Xunit;

namespace Com.WinCleaner.Tests;

public sealed class AtomicFileWriterTests : IDisposable
{
    private readonly string _tempDir;

    public AtomicFileWriterTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WinCleanerTests_Atomic_{Guid.NewGuid():N}");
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
    public async Task WriteJsonAsync_WritesAndOverwritesWithoutLeavingTempFiles()
    {
        var path = Path.Combine(_tempDir, "settings.json");
        var first = new AppSettings { QuarantineReminderDays = 7 };
        await AtomicFileWriter.WriteJsonAsync(path, first, WinCleanerJsonContext.Default.AppSettings);

        var second = new AppSettings { QuarantineReminderDays = 30 };
        await AtomicFileWriter.WriteJsonAsync(path, second, WinCleanerJsonContext.Default.AppSettings);

        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
        var content = await File.ReadAllTextAsync(path);
        Assert.Contains("30", content);
    }

    [Fact]
    public void BackupCorruptFile_MovesOriginalToCorruptBackup()
    {
        var path = Path.Combine(_tempDir, "index.json");
        File.WriteAllText(path, "{ invalid json");

        var backupPath = AtomicFileWriter.BackupCorruptFile(path);

        Assert.NotNull(backupPath);
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(backupPath));
    }
}
