using System.Collections.Concurrent;
using System.IO;
using System.IO.Enumeration;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.Services.DiskAnalysis;

public sealed class DirectoryAnalyzerService : IDirectoryAnalyzerService
{
    private const long ProgressIntervalMs = 100;

    private static readonly EnumerationOptions ScanOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false
    };

    private readonly IExclusionService _exclusionService;
    private readonly IElevationService _elevationService;
    private readonly ILogger<DirectoryAnalyzerService> _logger;

    public DirectoryAnalyzerService(
        IExclusionService exclusionService,
        IElevationService elevationService,
        ILogger<DirectoryAnalyzerService> logger)
    {
        _exclusionService = exclusionService;
        _elevationService = elevationService;
        _logger = logger;
    }

    public Task<DiskTreeNode> AnalyzeAsync(
        string rootPath,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var rootInfo = new DirectoryInfo(rootPath);
            var rootNode = new DiskTreeNode
            {
                Name = string.IsNullOrWhiteSpace(rootInfo.Name) ? rootPath : rootInfo.Name,
                FullPath = rootInfo.FullName,
                IsDirectory = true,
                LastWriteTime = rootInfo.Exists ? rootInfo.LastWriteTime : DateTime.MinValue
            };

            if (!rootInfo.Exists)
            {
                return rootNode;
            }

            // 管理員模式且為 NTFS 磁碟機根目錄時，優先直讀 $MFT 加速
            if (_elevationService.IsRunningAsAdministrator)
            {
                try
                {
                    var mftRoot = NtfsMftScanner.TryScanVolume(
                        rootInfo.FullName,
                        _exclusionService,
                        progress,
                        cancellationToken);
                    if (mftRoot is not null)
                    {
                        _logger.LogInformation("已透過 NTFS MFT 直讀完成磁碟空間分析：{Root}", rootInfo.FullName);
                        return mftRoot;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "NTFS MFT 直讀失敗，退回 FileSystemEnumerable：{Root}", rootInfo.FullName);
                }
            }

            long lastReportTicks = Environment.TickCount64;
            var subDirNodes = new List<DiskTreeNode>();

            // 先枚舉根目錄（單次 Win32 FindFirstFileEx）
            foreach (var entry in EnumerateEntries(rootInfo.FullName))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (entry.IsDirectory)
                {
                    if (_exclusionService.IsExcludedNormalized(entry.FullPath.AsSpan()))
                    {
                        continue;
                    }

                    subDirNodes.Add(new DiskTreeNode
                    {
                        Name = entry.Name,
                        FullPath = entry.FullPath,
                        IsDirectory = true,
                        LastWriteTime = entry.LastWriteTime
                    });
                }
                else
                {
                    rootNode.Children.Add(new DiskTreeNode
                    {
                        Name = entry.Name,
                        FullPath = entry.FullPath,
                        IsDirectory = false,
                        SizeBytes = entry.SizeBytes,
                        FileCount = 1,
                        LastWriteTime = entry.LastWriteTime
                    });
                    rootNode.SizeBytes += entry.SizeBytes;
                    rootNode.FileCount++;
                }
            }

            // 頂層子目錄受控平行掃描（對 NVMe SSD 有顯著加速）
            var validSubDirs = new ConcurrentBag<DiskTreeNode>();
            var parallelOptions = new ParallelOptions
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4)
            };

            Parallel.ForEach(subDirNodes, parallelOptions, childNode =>
            {
                ScanSubtreeIterative(childNode, ref lastReportTicks, progress, parallelOptions.CancellationToken);
                if (childNode.SizeBytes > 0)
                {
                    validSubDirs.Add(childNode);
                }
            });

            foreach (var subNode in validSubDirs)
            {
                rootNode.Children.Add(subNode);
                rootNode.SizeBytes += subNode.SizeBytes;
                rootNode.FileCount += subNode.FileCount;
            }

            rootNode.Children.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));
            ComputePercentages(rootNode);
            return rootNode;
        }, cancellationToken);
    }

    private void ScanSubtreeIterative(
        DiskTreeNode startNode,
        ref long lastReportTicks,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        var stack = new Stack<DiskTreeNode>();
        var postOrder = new List<DiskTreeNode>();
        stack.Push(startNode);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = stack.Pop();
            postOrder.Add(current);

            if (progress is not null)
            {
                var now = Environment.TickCount64;
                var prev = Interlocked.Read(ref lastReportTicks);
                if (now - prev >= ProgressIntervalMs &&
                    Interlocked.CompareExchange(ref lastReportTicks, now, prev) == prev)
                {
                    progress.Report(current.FullPath);
                }
            }

            try
            {
                foreach (var entry in EnumerateEntries(current.FullPath))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (entry.IsDirectory)
                    {
                        if (_exclusionService.IsExcludedNormalized(entry.FullPath.AsSpan()))
                        {
                            continue;
                        }

                        var childDir = new DiskTreeNode
                        {
                            Name = entry.Name,
                            FullPath = entry.FullPath,
                            IsDirectory = true,
                            LastWriteTime = entry.LastWriteTime
                        };
                        current.Children.Add(childDir);
                        stack.Push(childDir);
                    }
                    else
                    {
                        current.Children.Add(new DiskTreeNode
                        {
                            Name = entry.Name,
                            FullPath = entry.FullPath,
                            IsDirectory = false,
                            SizeBytes = entry.SizeBytes,
                            FileCount = 1,
                            LastWriteTime = entry.LastWriteTime
                        });
                        current.SizeBytes += entry.SizeBytes;
                        current.FileCount++;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 略過鎖定或無權限目錄
            }
        }

        // 由底向上彙整大小與檔案數，並移除空目錄
        for (var i = postOrder.Count - 1; i >= 0; i--)
        {
            var node = postOrder[i];
            if (node.Children.Count == 0)
            {
                continue;
            }

            var writeIdx = 0;
            for (var j = 0; j < node.Children.Count; j++)
            {
                var child = node.Children[j];
                if (child.IsDirectory)
                {
                    if (child.SizeBytes <= 0)
                    {
                        continue;
                    }

                    node.SizeBytes += child.SizeBytes;
                    node.FileCount += child.FileCount;
                }

                node.Children[writeIdx++] = child;
            }

            if (writeIdx < node.Children.Count)
            {
                node.Children.RemoveRange(writeIdx, node.Children.Count - writeIdx);
            }

            node.Children.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));
        }
    }

    private static IEnumerable<EntryData> EnumerateEntries(string directoryPath)
    {
        return new FileSystemEnumerable<EntryData>(
            directoryPath,
            (ref FileSystemEntry entry) => new EntryData(
                entry.FileName.ToString(),
                entry.ToFullPath(),
                entry.IsDirectory,
                entry.IsDirectory ? 0 : entry.Length,
                entry.LastWriteTimeUtc.LocalDateTime),
            ScanOptions);
    }

    private static void ComputePercentages(DiskTreeNode node)
    {
        if (node.SizeBytes <= 0)
        {
            return;
        }

        var invTotal = 100.0 / node.SizeBytes;
        foreach (var child in node.Children)
        {
            child.PercentageOfParent = Math.Round(child.SizeBytes * invTotal, 1);
            if (child.IsDirectory)
            {
                ComputePercentages(child);
            }
        }
    }

    private readonly record struct EntryData(
        string Name,
        string FullPath,
        bool IsDirectory,
        long SizeBytes,
        DateTime LastWriteTime);
}
