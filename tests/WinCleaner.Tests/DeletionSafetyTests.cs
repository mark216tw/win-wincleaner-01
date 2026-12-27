using System.IO;
using System.Text.RegularExpressions;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services;
using Com.WinCleaner.Services.Deletion;
using Com.WinCleaner.Services.Scanners;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Com.WinCleaner.Tests;

public sealed class DeletionSafetyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"WinCleanerTests_Del_{Guid.NewGuid():N}");
    private readonly ExclusionService _exclusions;
    private readonly QuarantineService _quarantine;
    private readonly DeletionService _deletion;

    public DeletionSafetyTests()
    {
        Directory.CreateDirectory(_root);
        _exclusions = new ExclusionService(NullLogger<ExclusionService>.Instance, Path.Combine(_root, "config"));
        // 隔離區建在測試目錄內，不碰磁碟機根目錄
        _quarantine = new QuarantineService(NullLogger<QuarantineService>.Instance, _ => _root);
        _deletion = new DeletionService(_quarantine, _exclusions, NullLogger<DeletionService>.Instance);
    }

    private string IndexPath => Path.Combine(_root, QuarantineService.QuarantineFolderName, "index.json");

    public void Dispose()
    {
        foreach (var file in new DirectoryInfo(_root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            file.Attributes = FileAttributes.Normal;
        }

        Directory.Delete(_root, recursive: true);
    }

    private string CreateFile(string name, int size = 16)
    {
        var path = Path.GetFullPath(Path.Combine(_root, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    private static ScanItem Item(string path, bool isDirectory = false) => new()
    {
        FullPath = path,
        DisplayName = Path.GetFileName(path),
        GroupName = "test",
        Category = ScanCategory.Custom,
        RiskLevel = RiskLevel.Review,
        SizeBytes = 16,
        IsDirectory = isDirectory
    };

    private sealed class CancelOnFirstReport(CancellationTokenSource cts)
        : IProgress<(int Done, int Total, string CurrentPath)>
    {
        public void Report((int Done, int Total, string CurrentPath) value) => cts.Cancel();
    }

    [Fact]
    public async Task Quarantine_CancelledMidBatch_MovedFilesStayIndexedAndRestorable()
    {
        var paths = Enumerable.Range(0, 5).Select(i => CreateFile($"data/{i}.bin")).ToList();
        using var cts = new CancellationTokenSource();

        var moved = await _quarantine.MoveBatchToQuarantineAsync(
            paths.Select(p => (p, false, 16L)).ToList(), cts.Token, new CancelOnFirstReport(cts));

        Assert.Single(moved);
        Assert.Equal(4, paths.Count(File.Exists));
        var index = await File.ReadAllTextAsync(IndexPath);
        Assert.Single(Regex.Matches(index, "quarantinedPath", RegexOptions.IgnoreCase));

        var entry = moved.Values.Single();
        Assert.True(await _quarantine.RestoreAsync(entry));
        Assert.All(paths, p => Assert.True(File.Exists(p)));
    }

    [Fact]
    public async Task Delete_Quarantine_ReportsMovedBytesNotFreedBytes()
    {
        var path = CreateFile("data/a.bin");

        var result = await _deletion.DeleteAsync([Item(path)], DeleteStrategy.Quarantine);

        Assert.Equal(1, result.DeletedCount);
        Assert.Equal(0, result.FreedBytes);
        Assert.Equal(16, result.MovedBytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delete_DirectoryContainingWhitelistedFile_IsSkipped(bool useWildcard)
    {
        var kept = CreateFile("cache/sub/keep.cfg");
        await _exclusions.AddRuleAsync(useWildcard ? "*.cfg" : kept, isDirectory: false);

        var result = await _deletion.DeleteAsync(
            [Item(Path.Combine(_root, "cache"), isDirectory: true)], DeleteStrategy.Permanent);

        Assert.Equal(1, result.SkippedCount);
        Assert.True(File.Exists(kept));
    }

    [Theory]
    [InlineData(Environment.SpecialFolder.Windows)]
    [InlineData(Environment.SpecialFolder.ProgramFiles)]
    [InlineData(Environment.SpecialFolder.UserProfile)]
    [InlineData(Environment.SpecialFolder.ApplicationData)]
    public void IsCriticalDirectory_SystemAndProfileRoots(Environment.SpecialFolder folder)
    {
        var path = Environment.GetFolderPath(folder);

        Assert.True(_exclusions.IsCriticalDirectory(path));
        Assert.True(_exclusions.IsCriticalDirectory(Path.GetDirectoryName(path) ?? path));
        Assert.False(_exclusions.IsCriticalDirectory(Path.Combine(path, "SomeApp", "cache")));
    }

    [Fact]
    public void TempScan_OnlyIncludesFilesOlderThanCutoff()
    {
        var old = CreateFile("temp/old.tmp");
        CreateFile("temp/fresh.tmp");
        var extracted = CreateFile("temp/extracted.tmp");
        var longAgo = DateTime.UtcNow.AddDays(-3);
        File.SetCreationTimeUtc(old, longAgo);
        File.SetLastWriteTimeUtc(old, longAgo);
        File.SetLastWriteTimeUtc(extracted, longAgo);

        var items = new List<ScanItem>();
        long bytes = 0;
        var skipped = 0;
        DirectoryScanHelper.ScanFilesInDirectory(
            Path.Combine(_root, "temp"), "temp", ScanCategory.SystemTemp, RiskLevel.Safe, false, "test", "*",
            _exclusions, items, ref bytes, ref skipped, null, CancellationToken.None,
            onlyOlderThanUtc: DateTime.UtcNow.AddHours(-24));

        Assert.Equal(old, Assert.Single(items).FullPath);
    }

    [Fact]
    public void MergeDuplicates_ReplacesListedCopiesAndHidesKeeper()
    {
        var keeper = CreateFile("dup/a.bin");
        var copy = CreateFile("dup/b.bin");
        var items = new List<ScanItem> { Item(keeper), Item(copy) };

        SmartAnalyzerScanner.MergeDuplicates(
            items, [new[] { new FileInfo(keeper), new FileInfo(copy), new FileInfo(keeper) }]);

        var only = Assert.Single(items);
        Assert.Equal(copy, only.FullPath);
        Assert.Equal(ScanCategory.DuplicateFile, only.Category);
        Assert.False(only.IsSelected);
    }
}
