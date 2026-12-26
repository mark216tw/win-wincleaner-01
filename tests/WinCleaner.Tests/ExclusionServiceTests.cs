using System.IO;
using Com.WinCleaner.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Com.WinCleaner.Tests;

public sealed class ExclusionServiceTests : IDisposable
{
    private readonly string _tempDir;

    public ExclusionServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WinCleanerTests_Excl_{Guid.NewGuid():N}");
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

    [Theory]
    [InlineData(@"C:\Windows\System32\kernel32.dll")]
    [InlineData(@"C:\Windows\WinSxS\amd64_test\file.dll")]
    [InlineData(@"C:\Windows\SystemApps\ShellExperienceHost\app.exe")]
    [InlineData(@"D:\.WinCleanerQuarantine\abc_temp.tmp")]
    [InlineData(@"C:\")]
    public void IsExcluded_HardProtectedPaths_ReturnsTrue(string path)
    {
        var service = new ExclusionService(NullLogger<ExclusionService>.Instance, _tempDir);
        Assert.True(service.IsExcluded(path));
    }

    [Fact]
    public void IsExcluded_SelfAppDataDirectory_ReturnsTrue()
    {
        var service = new ExclusionService(NullLogger<ExclusionService>.Instance, _tempDir);
        var selfConfig = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "WinCleaner",
            "settings.json");
        Assert.True(service.IsExcluded(selfConfig));
    }

    [Fact]
    public async Task AddRuleAsync_WildcardAndDirectoryRules_MatchExpectedPaths()
    {
        var service = new ExclusionService(NullLogger<ExclusionService>.Instance, _tempDir);
        var uniqueDir = $@"C:\TestWinCleaner_{Guid.NewGuid():N}";
        await service.AddRuleAsync(uniqueDir, isDirectory: true, "test dir");
        await service.AddRuleAsync("*.keep", isDirectory: false, "keep files");

        Assert.True(service.IsExcluded($@"{uniqueDir}\sub\temp.log"));
        Assert.True(service.IsExcluded(@"D:\Work\important.keep"));
        Assert.False(service.IsExcluded(@"D:\Work\temp.tmp"));

        // 確認已寫入隔離暫存目錄並可重新載入
        var reloaded = new ExclusionService(NullLogger<ExclusionService>.Instance, _tempDir);
        await reloaded.LoadAsync();
        Assert.True(reloaded.IsExcluded($@"{uniqueDir}\sub\temp.log"));
        Assert.True(reloaded.IsExcluded(@"D:\Work\important.keep"));

        await service.RemoveRuleAsync(uniqueDir);
        await service.RemoveRuleAsync("*.keep");
        Assert.False(service.IsExcluded($@"{uniqueDir}\sub\temp.log"));
    }
}
