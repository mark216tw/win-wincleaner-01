using System.Buffers;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Com.WinCleaner.Services.Scanners;

public static class DuplicateFileDetector
{
    private const int SampleSize = 64 * 1024;
    private const int PartialHashThreshold = SampleSize * 3;
    private const int StreamBufferSize = 128 * 1024;

    public static IReadOnlyList<IReadOnlyList<FileInfo>> FindDuplicates(
        IEnumerable<FileInfo> files,
        long minSizeBytes = 1024,
        CancellationToken cancellationToken = default)
    {
        var results = new List<IReadOnlyList<FileInfo>>();

        // 階段 1：依檔案大小分組（避免額外呼叫 FileInfo.Exists 造成重複 stat）
        var sizeBuckets = new Dictionary<long, List<FileInfo>>();
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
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

        foreach (var (fileLength, sizeGroup) in sizeBuckets)
        {
            if (sizeGroup.Count < 2)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();

            // 小於 192 KB 的檔案直接進完整雜湊，避免重複讀檔兩次
            if (fileLength <= PartialHashThreshold)
            {
                GroupByFullHash(sizeGroup, results, cancellationToken);
                continue;
            }

            // 階段 2：部分雜湊（前 / 中 / 後 64 KB，零字串配置 64-bit hash）
            var partialGroups = new Dictionary<ulong, List<FileInfo>>();
            foreach (var file in sizeGroup)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var partialHash = ComputePartialHash(file);
                if (!partialHash.HasValue)
                {
                    continue;
                }

                if (!partialGroups.TryGetValue(partialHash.Value, out var bucket))
                {
                    bucket = [];
                    partialGroups[partialHash.Value] = bucket;
                }

                bucket.Add(file);
            }

            // 階段 3：完整 SHA-256（硬體加速 + 零字串配置 HashKey）
            foreach (var bucket in partialGroups.Values)
            {
                if (bucket.Count > 1)
                {
                    GroupByFullHash(bucket, results, cancellationToken);
                }
            }
        }

        return results;
    }

    private static void GroupByFullHash(
        List<FileInfo> candidates,
        List<IReadOnlyList<FileInfo>> results,
        CancellationToken cancellationToken)
    {
        var fullGroups = new Dictionary<HashKey32, List<FileInfo>>();
        foreach (var file in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fullHash = ComputeFullHash(file);
            if (!fullHash.HasValue)
            {
                continue;
            }

            if (!fullGroups.TryGetValue(fullHash.Value, out var dupes))
            {
                dupes = [];
                fullGroups[fullHash.Value] = dupes;
            }

            dupes.Add(file);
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

    private static HashKey32? ComputeFullHash(FileInfo file)
    {
        try
        {
            using var stream = new FileStream(
                file.FullName,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: StreamBufferSize,
                FileOptions.SequentialScan);

            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(stream, digest);
            return HashKey32.FromSpan(digest);
        }
        catch
        {
            return null;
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
