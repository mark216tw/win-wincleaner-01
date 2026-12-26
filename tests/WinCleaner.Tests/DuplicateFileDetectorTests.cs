using System.IO;
using Com.WinCleaner.Services.Scanners;
using Xunit;

namespace Com.WinCleaner.Tests;

public sealed class DuplicateFileDetectorTests
{
    [Fact]
    public void FindDuplicates_DetectsIdenticalContentAndSkipsDifferentContent()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"WinCleanerDupTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var payload = new byte[4096];
            new Random(42).NextBytes(payload);
            var otherPayload = new byte[4096];
            new Random(99).NextBytes(otherPayload);

            var fileA = Path.Combine(tempDir, "report.bin");
            var fileB = Path.Combine(tempDir, "report - 複製.bin");
            var fileC = Path.Combine(tempDir, "different.bin");

            File.WriteAllBytes(fileA, payload);
            File.WriteAllBytes(fileB, payload);
            File.WriteAllBytes(fileC, otherPayload);

            var files = new[] { new FileInfo(fileA), new FileInfo(fileB), new FileInfo(fileC) };
            var groups = DuplicateFileDetector.FindDuplicates(files, minSizeBytes: 1024);

            Assert.Single(groups);
            Assert.Equal(2, groups[0].Count);
            Assert.Equal("report.bin", groups[0][0].Name);
            Assert.Equal("report - 複製.bin", groups[0][1].Name);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
