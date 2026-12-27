using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Win32.SafeHandles;

namespace Com.WinCleaner.Services.DiskAnalysis;

/// <summary>
/// 唯讀直讀 NTFS $MFT（需系統管理員權限）。
/// 任何步驟失敗（非 NTFS、權限不足、格式異常）皆安全回傳 null，由呼叫端退回 FileSystemEnumerable。
/// </summary>
internal static class NtfsMftScanner
{
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint FsctlGetNtfsVolumeData = 0x00090064;

    private const uint FileSignature = 0x454C4946; // "FILE"
    private const uint AttrTypeStandardInformation = 0x10;
    private const uint AttrTypeFileName = 0x30;
    private const uint AttrTypeData = 0x80;
    private const uint AttrTypeEnd = 0xFFFFFFFF;

    private const ulong RecordIndexMask = 0x0000_FFFF_FFFF_FFFFUL;
    private const ulong NtfsRootRecordIndex = 5;
    private const int ChunkTargetBytes = 4 * 1024 * 1024;
    private const long ProgressIntervalMs = 100;

    private const ushort AttrCompressedOrSparse = 0x80FF;
    private const string WofStreamName = "WofCompressedData";
    private const byte NamespaceNone = 0xFF;

    private const byte NamespacePosix = 0;
    private const byte NamespaceWin32 = 1;
    private const byte NamespaceDos = 2;
    private const byte NamespaceWin32AndDos = 3;

    public static DiskTreeNode? TryScanVolume(
        string rootPath,
        IExclusionService exclusionService,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        if (!IsNtfsVolumeRoot(rootPath, out var volumeLetter, out var normalizedRoot))
        {
            return null;
        }

        var devicePath = $@"\\.\{volumeLetter}:";
        using var handle = CreateFileW(
            devicePath,
            GenericRead,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            0,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            return null;
        }

        if (!TryGetNtfsVolumeData(handle, out var volData))
        {
            return null;
        }

        var bytesPerSector = (int)volData.BytesPerSector;
        var bytesPerCluster = (int)volData.BytesPerCluster;
        var recordSize = (int)volData.BytesPerFileRecordSegment;
        if (bytesPerSector <= 0 || bytesPerCluster <= 0 || recordSize < 512 || recordSize > 16 * 1024)
        {
            return null;
        }

        // 讀取 Record 0 ($MFT) 以取得完整 $DATA data runs
        var record0Buffer = ArrayPool<byte>.Shared.Rent(recordSize);
        List<DataRun> mftRuns;
        long mftValidDataLength;
        try
        {
            var record0Offset = volData.MftStartLcn * bytesPerCluster;
            var read = RandomAccess.Read(handle, record0Buffer.AsSpan(0, recordSize), record0Offset);
            if (read != recordSize)
            {
                return null;
            }

            var record0 = record0Buffer.AsSpan(0, recordSize);
            if (!ApplyFixup(record0, bytesPerSector))
            {
                return null;
            }

            if (!TryExtractMftDataRuns(record0, out mftRuns, out mftValidDataLength) || mftRuns.Count == 0)
            {
                return null;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(record0Buffer);
        }

        progress?.Report($"正在直讀 {volumeLetter}: NTFS MFT…");

        var estimatedRecords = (int)Math.Clamp(mftValidDataLength / recordSize, 1024, 4_000_000);
        var entries = new Dictionary<ulong, MftEntry>(estimatedRecords / 2);
        var extraSizes = new Dictionary<ulong, long>();
        var extraNames = new Dictionary<ulong, MftName>();

        var chunkCapacity = Math.Max(recordSize, (ChunkTargetBytes / bytesPerCluster) * bytesPerCluster);
        var chunkBuffer = ArrayPool<byte>.Shared.Rent(chunkCapacity);
        long lastReportTicks = Environment.TickCount64;
        ulong currentRecordIndex = 0;
        long totalBytesProcessed = 0;

        try
        {
            foreach (var run in mftRuns)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var runBytes = run.ClusterCount * bytesPerCluster;
                var remaining = Math.Min(runBytes, Math.Max(0, mftValidDataLength - totalBytesProcessed));
                if (remaining <= 0)
                {
                    break;
                }

                // Sparse run：跳過對應數量的空記錄索引
                if (run.Lcn < 0)
                {
                    currentRecordIndex += (ulong)(remaining / recordSize);
                    totalBytesProcessed += remaining;
                    continue;
                }

                var volumeOffset = run.Lcn * bytesPerCluster;
                var runPos = 0L;

                while (runPos < remaining)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var toRead = (int)Math.Min(chunkCapacity, remaining - runPos);
                    // 對齊到 recordSize 邊界
                    toRead -= toRead % recordSize;
                    if (toRead <= 0)
                    {
                        break;
                    }

                    var bytesRead = RandomAccess.Read(handle, chunkBuffer.AsSpan(0, toRead), volumeOffset + runPos);
                    if (bytesRead < recordSize)
                    {
                        break;
                    }

                    var usableBytes = bytesRead - (bytesRead % recordSize);
                    for (var offset = 0; offset < usableBytes; offset += recordSize)
                    {
                        var recIndex = currentRecordIndex++;
                        var recSpan = chunkBuffer.AsSpan(offset, recordSize);
                        ParseRecord(recIndex, recSpan, bytesPerSector, entries, extraSizes, extraNames);
                    }

                    runPos += usableBytes;
                    totalBytesProcessed += usableBytes;

                    if (progress is not null)
                    {
                        var now = Environment.TickCount64;
                        if (now - lastReportTicks >= ProgressIntervalMs)
                        {
                            lastReportTicks = now;
                            var pct = mftValidDataLength > 0
                                ? (int)Math.Clamp(totalBytesProcessed * 100 / mftValidDataLength, 0, 100)
                                : 0;
                            progress.Report($"正在直讀 {volumeLetter}: NTFS MFT（{pct}%，{entries.Count:N0} 筆記錄）…");
                        }
                    }
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunkBuffer);
        }

        // 沒讀滿代表 $MFT 的區段清單不完整（例如嚴重碎片化），退回一般掃描避免少算
        if (mftValidDataLength - totalBytesProcessed >= recordSize)
        {
            return null;
        }

        if (!entries.ContainsKey(NtfsRootRecordIndex))
        {
            return null;
        }

        MergeExtensionRecords(entries, extraSizes, extraNames);

        progress?.Report($"正在組裝 {volumeLetter}: 目錄樹…");
        return BuildTree(normalizedRoot, entries, exclusionService, cancellationToken);
    }

    private static bool IsNtfsVolumeRoot(string rootPath, out char volumeLetter, out string normalizedRoot)
    {
        volumeLetter = '\0';
        normalizedRoot = string.Empty;

        if (string.IsNullOrWhiteSpace(rootPath))
        {
            return false;
        }

        var full = Path.GetFullPath(rootPath);
        var pathRoot = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(pathRoot) ||
            !full.TrimEnd('\\').Equals(pathRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (pathRoot.Length < 2 || pathRoot[1] != ':' || !char.IsAsciiLetter(pathRoot[0]))
        {
            return false;
        }

        try
        {
            var drive = new DriveInfo(pathRoot);
            if (!drive.IsReady || !string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        catch
        {
            return false;
        }

        volumeLetter = char.ToUpperInvariant(pathRoot[0]);
        normalizedRoot = $"{volumeLetter}:\\";
        return true;
    }

    private static bool TryGetNtfsVolumeData(SafeFileHandle handle, out NtfsVolumeDataBuffer volData)
    {
        volData = default;
        var outSize = Marshal.SizeOf<NtfsVolumeDataBuffer>();
        var success = DeviceIoControl(
            handle,
            FsctlGetNtfsVolumeData,
            IntPtr.Zero,
            0,
            out volData,
            (uint)outSize,
            out _,
            IntPtr.Zero);
        return success && volData.BytesPerCluster > 0;
    }

    internal static bool ApplyFixup(Span<byte> record, int bytesPerSector)
    {
        if (record.Length < 48 || BinaryPrimitives.ReadUInt32LittleEndian(record) != FileSignature)
        {
            return false;
        }

        var usaOffset = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(4, 2));
        var usaCount = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(6, 2));
        if (usaCount < 2 || usaOffset + usaCount * 2 > record.Length)
        {
            return false;
        }

        var usn = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(usaOffset, 2));
        var sectorCount = record.Length / bytesPerSector;
        var entriesToApply = Math.Min(usaCount - 1, sectorCount);

        for (var i = 0; i < entriesToApply; i++)
        {
            var sectorEnd = (i + 1) * bytesPerSector - 2;
            if (sectorEnd + 2 > record.Length)
            {
                return false;
            }

            if (BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(sectorEnd, 2)) != usn)
            {
                return false;
            }

            var original = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(usaOffset + 2 + i * 2, 2));
            BinaryPrimitives.WriteUInt16LittleEndian(record.Slice(sectorEnd, 2), original);
        }

        return true;
    }

    private static bool TryExtractMftDataRuns(
        Span<byte> record0,
        out List<DataRun> runs,
        out long validDataLength)
    {
        runs = [];
        validDataLength = 0;

        var attrOffset = (int)BinaryPrimitives.ReadUInt16LittleEndian(record0.Slice(20, 2));
        while (attrOffset >= 48 && attrOffset + 8 <= record0.Length)
        {
            var attrType = BinaryPrimitives.ReadUInt32LittleEndian(record0.Slice(attrOffset, 4));
            if (attrType == AttrTypeEnd)
            {
                break;
            }

            var attrLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(record0.Slice(attrOffset + 4, 4));
            if (attrLength < 16 || attrOffset + attrLength > record0.Length)
            {
                break;
            }

            if (attrType == AttrTypeData && record0[attrOffset + 9] == 0 && record0[attrOffset + 8] != 0)
            {
                if (attrOffset + 64 > record0.Length)
                {
                    return false;
                }

                var runListOffset = BinaryPrimitives.ReadUInt16LittleEndian(record0.Slice(attrOffset + 32, 2));
                validDataLength = BinaryPrimitives.ReadInt64LittleEndian(record0.Slice(attrOffset + 48, 8));
                if (attrOffset + runListOffset >= attrOffset + attrLength)
                {
                    return false;
                }

                var runSpan = record0.Slice(attrOffset + runListOffset, attrLength - runListOffset);
                runs = DecodeDataRuns(runSpan);
                return runs.Count > 0 && validDataLength > 0;
            }

            attrOffset += attrLength;
        }

        return false;
    }

    internal static List<DataRun> DecodeDataRuns(ReadOnlySpan<byte> runBytes)
    {
        var runs = new List<DataRun>();
        var pos = 0;
        long currentLcn = 0;

        while (pos < runBytes.Length)
        {
            var header = runBytes[pos++];
            if (header == 0)
            {
                break;
            }

            var lenSize = header & 0x0F;
            var offSize = (header >> 4) & 0x0F;
            if (lenSize == 0 || lenSize > 8 || offSize > 8 || pos + lenSize + offSize > runBytes.Length)
            {
                break;
            }

            long clusterCount = 0;
            for (var i = 0; i < lenSize; i++)
            {
                clusterCount |= (long)runBytes[pos + i] << (i * 8);
            }
            pos += lenSize;

            if (offSize == 0)
            {
                runs.Add(new DataRun(-1, clusterCount));
                continue;
            }

            long lcnDelta = 0;
            for (var i = 0; i < offSize; i++)
            {
                lcnDelta |= (long)runBytes[pos + i] << (i * 8);
            }
            pos += offSize;

            // 有號數符號擴展
            var shift = (8 - offSize) * 8;
            if (shift > 0)
            {
                lcnDelta = (lcnDelta << shift) >> shift;
            }

            currentLcn += lcnDelta;
            runs.Add(new DataRun(currentLcn, clusterCount));
        }

        return runs;
    }

    /// <summary>將擴充記錄的 $DATA 大小與 $FILE_NAME 併回基底記錄，並移除仍無名稱者。</summary>
    internal static void MergeExtensionRecords(
        Dictionary<ulong, MftEntry> entries,
        Dictionary<ulong, long> extraSizes,
        Dictionary<ulong, MftName> extraNames)
    {
        foreach (var (baseRef, size) in extraSizes)
        {
            if (entries.TryGetValue(baseRef, out var entry) && !entry.IsDirectory && size > entry.SizeBytes)
            {
                entries[baseRef] = entry with { SizeBytes = size };
            }
        }

        foreach (var (baseRef, name) in extraNames)
        {
            if (entries.TryGetValue(baseRef, out var entry) &&
                IsBetterNamespace(name.Namespace, entry.Name.Namespace))
            {
                entries[baseRef] = entry with { Name = name };
            }
        }

        foreach (var (id, entry) in entries)
        {
            if (entry.Name.Value is null)
            {
                entries.Remove(id);
            }
        }
    }

    internal static void ParseRecord(
        ulong recordIndex,
        Span<byte> record,
        int bytesPerSector,
        Dictionary<ulong, MftEntry> entries,
        Dictionary<ulong, long> extraSizes,
        Dictionary<ulong, MftName> extraNames)
    {
        if (BinaryPrimitives.ReadUInt32LittleEndian(record) != FileSignature)
        {
            return;
        }

        var flags = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(22, 2));
        if ((flags & 0x01) == 0) // 未使用 / 已刪除
        {
            return;
        }

        if (!ApplyFixup(record, bytesPerSector))
        {
            return;
        }

        var isDirectory = (flags & 0x02) != 0;
        var baseRef = BinaryPrimitives.ReadUInt64LittleEndian(record.Slice(32, 8)) & RecordIndexMask;

        var bestName = new MftName(null, 0, NamespaceNone);
        DateTime lastWriteTime = DateTime.MinValue;
        long dataSize = 0;

        var attrOffset = (int)BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(20, 2));
        while (attrOffset >= 48 && attrOffset + 8 <= record.Length)
        {
            var attrType = BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(attrOffset, 4));
            if (attrType == AttrTypeEnd)
            {
                break;
            }

            var attrLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(attrOffset + 4, 4));
            if (attrLength < 16 || attrOffset + attrLength > record.Length)
            {
                break;
            }

            var nonResident = record[attrOffset + 8] != 0;
            var nameLength = record[attrOffset + 9];

            if (attrType == AttrTypeStandardInformation && !nonResident)
            {
                var contentLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(attrOffset + 16, 4));
                var contentOff = (int)BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(attrOffset + 20, 2));
                if (contentLen >= 16 && contentOff + contentLen <= attrLength)
                {
                    var modified = BinaryPrimitives.ReadInt64LittleEndian(record.Slice(attrOffset + contentOff + 8, 8));
                    lastWriteTime = ToLocalTime(modified);
                }
            }
            else if (attrType == AttrTypeFileName && !nonResident)
            {
                var contentLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(record.Slice(attrOffset + 16, 4));
                var contentOff = (int)BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(attrOffset + 20, 2));
                var fnStart = attrOffset + contentOff;
                if (contentLen >= 66 && fnStart + contentLen <= attrOffset + attrLength)
                {
                    var fnNameLen = record[fnStart + 64];
                    var fnNamespace = record[fnStart + 65];
                    var byteLen = fnNameLen * 2;
                    if (fnStart + 66 + byteLen <= attrOffset + attrLength &&
                        IsBetterNamespace(fnNamespace, bestName.Namespace))
                    {
                        bestName = new MftName(
                            Encoding.Unicode.GetString(record.Slice(fnStart + 66, byteLen)),
                            BinaryPrimitives.ReadUInt64LittleEndian(record.Slice(fnStart, 8)) & RecordIndexMask,
                            fnNamespace);
                    }
                }
            }
            else if (attrType == AttrTypeData && !isDirectory)
            {
                dataSize = Math.Max(dataSize, ReadDataSize(record.Slice(attrOffset, attrLength), nameLength));
            }

            attrOffset += attrLength;
        }

        // 擴充記錄只彙整 $DATA 大小與 $FILE_NAME
        if (baseRef != 0)
        {
            if (bestName.Value is not null &&
                (!extraNames.TryGetValue(baseRef, out var prevName) ||
                 IsBetterNamespace(bestName.Namespace, prevName.Namespace)))
            {
                extraNames[baseRef] = bestName;
            }

            if (dataSize > 0)
            {
                if (!extraSizes.TryGetValue(baseRef, out var prev) || dataSize > prev)
                {
                    extraSizes[baseRef] = dataSize;
                }
            }

            return;
        }

        // 略過 NTFS 內部系統檔（保留根目錄 index 5）
        if (recordIndex < 16 && recordIndex != NtfsRootRecordIndex)
        {
            return;
        }

        if (recordIndex == NtfsRootRecordIndex)
        {
            var rootName = new MftName(".", NtfsRootRecordIndex, NamespaceWin32);
            entries[recordIndex] = new MftEntry(rootName, true, 0, lastWriteTime);
            return;
        }

        entries[recordIndex] = new MftEntry(bestName, isDirectory, dataSize, lastWriteTime);
    }

    /// <summary>
    /// 回傳一個 $DATA 屬性代表的大小：一般檔案取邏輯大小；壓縮／稀疏檔取實際配置大小；
    /// WOF 壓縮（CompactOS）的內容放在具名資料流，取其配置大小。其他具名資料流不計。
    /// </summary>
    private static long ReadDataSize(ReadOnlySpan<byte> attribute, int nameLength)
    {
        var isWof = false;
        if (nameLength != 0)
        {
            var nameOffset = BinaryPrimitives.ReadUInt16LittleEndian(attribute.Slice(10, 2));
            if (nameOffset + nameLength * 2 > attribute.Length ||
                !Encoding.Unicode.GetString(attribute.Slice(nameOffset, nameLength * 2))
                    .Equals(WofStreamName, StringComparison.Ordinal))
            {
                return 0;
            }

            isWof = true;
        }

        if (attribute[8] == 0)
        {
            return attribute.Length >= 20 ? BinaryPrimitives.ReadUInt32LittleEndian(attribute.Slice(16, 4)) : 0;
        }

        // 只有起始 VCN 為 0 的片段帶有大小欄位
        if (attribute.Length < 64 || BinaryPrimitives.ReadInt64LittleEndian(attribute.Slice(16, 8)) != 0)
        {
            return 0;
        }

        if ((BinaryPrimitives.ReadUInt16LittleEndian(attribute.Slice(12, 2)) & AttrCompressedOrSparse) != 0)
        {
            return attribute.Length >= 72 ? BinaryPrimitives.ReadInt64LittleEndian(attribute.Slice(64, 8)) : 0;
        }

        return BinaryPrimitives.ReadInt64LittleEndian(attribute.Slice(isWof ? 40 : 48, 8));
    }

    private static DateTime ToLocalTime(long fileTime)
    {
        if (fileTime <= 0 || fileTime > DateTime.MaxValue.ToFileTimeUtc())
        {
            return DateTime.MinValue;
        }

        return DateTime.FromFileTimeUtc(fileTime).ToLocalTime();
    }

    private static bool IsBetterNamespace(byte candidate, byte current)
    {
        if (current == NamespaceNone)
        {
            return candidate != NamespaceNone;
        }

        static int Rank(byte ns) => ns switch
        {
            NamespaceWin32 => 4,
            NamespaceWin32AndDos => 3,
            NamespacePosix => 2,
            NamespaceDos => 1,
            _ => 0
        };

        return Rank(candidate) > Rank(current);
    }

    private static DiskTreeNode BuildTree(
        string normalizedRoot,
        Dictionary<ulong, MftEntry> entries,
        IExclusionService exclusionService,
        CancellationToken cancellationToken)
    {
        var childrenMap = new Dictionary<ulong, List<ulong>>();
        foreach (var (id, entry) in entries)
        {
            if (id == NtfsRootRecordIndex || entry.Name.ParentRef == id)
            {
                continue;
            }

            if (!childrenMap.TryGetValue(entry.Name.ParentRef, out var list))
            {
                list = [];
                childrenMap[entry.Name.ParentRef] = list;
            }

            list.Add(id);
        }

        var rootEntry = entries[NtfsRootRecordIndex];
        var rootNode = new DiskTreeNode
        {
            Name = normalizedRoot,
            FullPath = normalizedRoot,
            IsDirectory = true,
            LastWriteTime = rootEntry.LastWriteTime
        };

        var stack = new Stack<(ulong Id, DiskTreeNode Node)>();
        var postOrder = new List<DiskTreeNode>();
        stack.Push((NtfsRootRecordIndex, rootNode));

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (id, node) = stack.Pop();
            postOrder.Add(node);

            if (!childrenMap.TryGetValue(id, out var childIds))
            {
                continue;
            }

            foreach (var childId in childIds)
            {
                if (!entries.TryGetValue(childId, out var childEntry))
                {
                    continue;
                }

                var childName = childEntry.Name.Value!;
                var childPath = node.FullPath.EndsWith('\\')
                    ? node.FullPath + childName
                    : node.FullPath + "\\" + childName;

                if (exclusionService.IsExcludedNormalized(childPath.AsSpan()))
                {
                    continue;
                }

                if (childEntry.IsDirectory)
                {
                    var childNode = new DiskTreeNode
                    {
                        Name = childName,
                        FullPath = childPath,
                        IsDirectory = true,
                        LastWriteTime = childEntry.LastWriteTime
                    };
                    node.Children.Add(childNode);
                    stack.Push((childId, childNode));
                }
                else if (childEntry.SizeBytes > 0)
                {
                    node.Children.Add(new DiskTreeNode
                    {
                        Name = childName,
                        FullPath = childPath,
                        IsDirectory = false,
                        SizeBytes = childEntry.SizeBytes,
                        FileCount = 1,
                        LastWriteTime = childEntry.LastWriteTime
                    });
                    node.SizeBytes += childEntry.SizeBytes;
                    node.FileCount++;
                }
            }
        }

        // 由底向上彙整大小與檔案數並移除空目錄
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

        ComputePercentages(rootNode);
        return rootNode;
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

    internal readonly record struct DataRun(long Lcn, long ClusterCount);

    internal readonly record struct MftName(string? Value, ulong ParentRef, byte Namespace);

    internal readonly record struct MftEntry(MftName Name, bool IsDirectory, long SizeBytes, DateTime LastWriteTime);

    [StructLayout(LayoutKind.Sequential)]
    private struct NtfsVolumeDataBuffer
    {
        public long VolumeSerialNumber;
        public long NumberSectors;
        public long TotalClusters;
        public long FreeClusters;
        public long TotalReserved;
        public uint BytesPerSector;
        public uint BytesPerCluster;
        public uint BytesPerFileRecordSegment;
        public uint ClustersPerFileRecordSegment;
        public long MftValidDataLength;
        public long MftStartLcn;
        public long Mft2StartLcn;
        public long MftZoneStart;
        public long MftZoneEnd;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        out NtfsVolumeDataBuffer lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);
}
