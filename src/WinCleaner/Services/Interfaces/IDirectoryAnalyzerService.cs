using Com.WinCleaner.Models;

namespace Com.WinCleaner.Services.Interfaces;

public interface IDirectoryAnalyzerService
{
    Task<DiskTreeNode> AnalyzeAsync(
        string rootPath,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default);
}
