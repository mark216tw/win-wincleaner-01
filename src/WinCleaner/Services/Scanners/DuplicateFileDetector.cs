using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Com.WinCleaner.Services.Scanners;

public readonly record struct DuplicateScanProgress(
    string Stage,
    int ProcessedFiles,
    int TotalFiles,
    string? CurrentFile = null);

public static class DuplicateFileDetector
{
    private const int SampleSize = 64 * 1024;
    private const int PartialHashThreshold = SampleSize * 3;
    private const int StreamBufferSize = 128 * 1024;
    private const int ParallelThreshold = 4;
    private const long ProgressIntervalMs = 100;
    private const FileAttributes RecallOnOpenAttribute = (FileAttributes)0x00040000;
    private const FileAttributes RecallOnDataAccessAttribute = (FileAttributes)0x00400000;
    private const FileAttributes CloudPlaceholderMask =
        FileAttributes.Offline | RecallOnOpenAttribute | RecallOnDataAccessAttribute;

    private static int MaxDegreeOfParallelism => Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    public static IReadOnlyList<IReadOnlyList<FileInfo>> FindDuplicates(
        IEnumerable<FileInfo> files,
        long minSizeBytes = 1024,
        CancellationToken cancellationToken = default,
        Action<DuplicateScanProgress>? progress = null,
        long maxFullHashBytes = 0,
        Action<FileInfo>? onOversizedSkipped = null)
    {
        var results = new List<IReadOnlyList<FileInfo>>();

        // 階段 1：依檔案大小分組（避免額外呼叫 FileInfo.Exists 造成重複 stat）
        var sizeBuckets = new Dictionary<long, List<FileInfo>>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (IsCloudPlaceholder(file))
                {
                    continue;
                }

                var length = file.Length;
                if (length < minSizeBytes)
                {
                    continue;
                }

                if (!sizeBuckets.TryGetValue(length, out var list))
                {
                    list = [];
                    sizeBuckets[length] = list;
                }

                list.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
            {
                // 略過已移除或無權限檔案
            }
        }

        var candidateGroups = sizeBuckets
            .Where(kv => kv.Value.Count >= 2)
            .OrderByDescending(kv => kv.Key)
            .ToList();

        var totalCandidateFiles = candidateGroups.Sum(kv => kv.Value.Count);
        var processedFiles = 0;
        var lastReportTicks = 0L;

        void ReportProgress(string stage, string? currentFile, bool force = false)
        {
            if (progress is null)
            {
                return;
            }

            var now = Environment.TickCount64;
            if (!force)
            {
                var prev = Volatile.Read(ref lastReportTicks);
                if (now - prev < ProgressIntervalMs)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref lastReportTicks, now, prev) != prev)
                {
                    return;
                }
            }
            else
            {
                Interlocked.Exchange(ref lastReportTicks, now);
            }

            progress(new DuplicateScanProgress(stage, Volatile.Read(ref processedFiles), totalCandidateFiles, currentFile));
        }

        ReportProgress("已整理同大小群組", null, force: true);

        var parallelOptions = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = MaxDegreeOfParallelism
        };

        foreach (var (fileLength, sizeGroup) in candidateGroups)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 小於 192 KB 的檔案直接進完整雜湊，避免重複讀檔兩次
            if (fileLength <= PartialHashThreshold)
            {
                GroupByFullHash(
                    sizeGroup,
                    results,
                    parallelOptions,
                    file =>
                    {
                        Interlocked.Increment(ref processedFiles);
                        ReportProgress("完整雜湊", file.Name);
                    });
                continue;
            }

            // 階段 2：部分雜湊（前 / 中 / 後 64 KB，零字串配置 64-bit hash，大群組有限平行）
            var partialGroups = new ConcurrentDictionary<ulong, List<FileInfo>>();
            void HashPartialOne(FileInfo file)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReportProgress("部分雜湊", file.Name);
                var partialHash = ComputePartialHash(file);
                Interlocked.Increment(ref processedFiles);
                if (!partialHash.HasValue)
                {
                    return;
                }

                var bucket = partialGroups.GetOrAdd(partialHash.Value, _ => []);
                lock (bucket)
                {
                    bucket.Add(file);
                }
            }

            if (sizeGroup.Count >= ParallelThreshold && MaxDegreeOfParallelism > 1)
            {
                Parallel.ForEach(sizeGroup, parallelOptions, HashPartialOne);
            }
            else
            {
                foreach (var file in sizeGroup)
                {
                    HashPartialOne(file);
                }
            }

            // 階段 3：完整 SHA-256（硬體加速 + 零字串配置 HashKey + 分塊支援即時取消 + 超過上限跳過）
            foreach (var bucket in partialGroups.Values)
            {
                if (bucket.Count <= 1)
                {
                    continue;
                }

                if (maxFullHashBytes > 0 && fileLength > maxFullHashBytes)
                {
                    if (onOversizedSkipped is not null)
                    {
                        foreach (var file in bucket)
                        {
                            onOversizedSkipped(file);
                        }
                    }

                    continue;
                }

                GroupByFullHash(
                    bucket,
                    results,
                    parallelOptions,
                    file => ReportProgress("完整雜湊", file.Name));
            }
        }

        ReportProgress("比對完成", null, force: true);
        return results;
    }

    private static bool IsCloudPlaceholder(FileInfo file)
    {
        return (file.Attributes & CloudPlaceholderMask) != 0;
    }

    private static void GroupByFullHash(
        List<FileInfo> candidates,
        List<IReadOnlyList<FileInfo>> results,
        ParallelOptions parallelOptions,
        Action<FileInfo>? onFileProcessed = null)
    {
        var cancellationToken = parallelOptions.CancellationToken;
        var fullGroups = new ConcurrentDictionary<HashKey32, List<FileInfo>>();

        void HashFullOne(FileInfo file)
        {
            cancellationToken.ThrowIfCancellationRequested();
            onFileProcessed?.Invoke(file);
            var fullHash = ComputeFullHash(file, cancellationToken);
            if (!fullHash.HasValue)
            {
                return;
            }

            var dupes = fullGroups.GetOrAdd(fullHash.Value, _ => []);
            lock (dupes)
            {
                dupes.Add(file);
            }
        }

        if (candidates.Count >= ParallelThreshold && parallelOptions.MaxDegreeOfParallelism > 1)
        {
            Parallel.ForEach(candidates, parallelOptions, HashFullOne);
        }
        else
        {
            foreach (var file in candidates)
            {
                HashFullOne(file);
            }
        }

        foreach (var dupes in fullGroups.Values)
        {
            if (dupes.Count < 2)
            {
                continue;
            }

            // 排序：保留最舊/非副本名稱的原始檔，其餘標記為重複檔
            results.Add(dupes
                .OrderBy(IsLikelyCopyName)
                .ThenBy(f => f.CreationTimeUtc)
                .ToList());
        }
    }

    private static bool IsLikelyCopyName(FileInfo file)
    {
        var stem = Path.GetFileNameWithoutExtension(file.Name);
        return stem.Contains(" - 複製", StringComparison.OrdinalIgnoreCase) ||
               stem.Contains(" - Copy", StringComparison.OrdinalIgnoreCase) ||
               (stem.EndsWith(')') && stem.Contains('('));
    }

    private static ulong? ComputePartialHash(FileInfo file)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(SampleSize);
        try
        {
            using var stream = new FileStream(
                file.FullName,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: SampleSize,
                FileOptions.RandomAccess);

            var length = stream.Length;
            var hash = 14695981039346656037UL;
            hash = MixUInt64(hash, (ulong)length);

            // 開頭
            var chunkLength = (int)Math.Min(SampleSize, Math.Max(1, length));
            var read = stream.Read(buffer, 0, chunkLength);
            hash = UpdateFastHash(hash, buffer.AsSpan(0, read));

            if (length > SampleSize * 2)
            {
                // 中段
                stream.Seek(length / 2 - SampleSize / 2, SeekOrigin.Begin);
                read = stream.Read(buffer, 0, SampleSize);
                hash = UpdateFastHash(hash, buffer.AsSpan(0, read));
            }

            if (length > SampleSize)
            {
                // 結尾
                stream.Seek(Math.Max(0, length - SampleSize), SeekOrigin.Begin);
                read = stream.Read(buffer, 0, chunkLength);
                hash = UpdateFastHash(hash, buffer.AsSpan(0, read));
            }

            return hash;
        }
        catch
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static HashKey32? ComputeFullHash(FileInfo file, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(StreamBufferSize);
        try
        {
            using var stream = new FileStream(
                file.FullName,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: StreamBufferSize,
                FileOptions.SequentialScan);

            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                hasher.AppendData(buffer.AsSpan(0, read));
            }

            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            hasher.GetHashAndReset(digest);
            return HashKey32.FromSpan(digest);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong UpdateFastHash(ulong hash, ReadOnlySpan<byte> data)
    {
        var ulongSpan = MemoryMarshal.Cast<byte, ulong>(data);
        for (var i = 0; i < ulongSpan.Length; i++)
        {
            hash = MixUInt64(hash, ulongSpan[i]);
        }

        var remainderStart = ulongSpan.Length * sizeof(ulong);
        for (var i = remainderStart; i < data.Length; i++)
        {
            hash ^= data[i];
            hash *= 1099511628211UL;
        }

        return hash;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong MixUInt64(ulong hash, ulong value)
    {
        hash ^= value;
        hash *= 1099511628211UL;
        return hash ^ (hash >> 27);
    }

    private readonly struct HashKey32 : IEquatable<HashKey32>
    {
        private readonly ulong _a;
        private readonly ulong _b;
        private readonly ulong _c;
        private readonly ulong _d;

        private HashKey32(ulong a, ulong b, ulong c, ulong d)
        {
            _a = a;
            _b = b;
            _c = c;
            _d = d;
        }

        public static HashKey32 FromSpan(ReadOnlySpan<byte> digest)
        {
            var values = MemoryMarshal.Cast<byte, ulong>(digest);
            return new HashKey32(values[0], values[1], values[2], values[3]);
        }

        public bool Equals(HashKey32 other) =>
            _a == other._a && _b == other._b && _c == other._c && _d == other._d;

        public override bool Equals(object? obj) => obj is HashKey32 other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_a, _b, _c, _d);
    }
}
