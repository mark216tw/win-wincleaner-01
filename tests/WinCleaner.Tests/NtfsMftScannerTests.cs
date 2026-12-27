using System.Buffers.Binary;
using System.Text;
using Com.WinCleaner.Services.DiskAnalysis;
using Xunit;

namespace Com.WinCleaner.Tests;

public sealed class NtfsMftScannerTests
{
    [Fact]
    public void ApplyFixup_ValidRecord_RestoresSectorEndBytes()
    {
        const int bytesPerSector = 512;
        var record = new byte[1024];

        // "FILE" signature
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(0, 4), 0x454C4946);
        // USA offset = 48, USA count = 3 (1 USN + 2 sectors)
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4, 2), 48);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6, 2), 3);

        const ushort usn = 0x1234;
        const ushort origSector0 = 0xABCD;
        const ushort origSector1 = 0x5678;

        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(48, 2), usn);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(50, 2), origSector0);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(52, 2), origSector1);

        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(510, 2), usn);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(1022, 2), usn);

        var ok = NtfsMftScanner.ApplyFixup(record, bytesPerSector);

        Assert.True(ok);
        Assert.Equal(origSector0, BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(510, 2)));
        Assert.Equal(origSector1, BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(1022, 2)));
    }

    [Fact]
    public void ApplyFixup_UsnMismatch_ReturnsFalse()
    {
        var record = new byte[1024];
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(0, 4), 0x454C4946);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4, 2), 48);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6, 2), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(48, 2), 0x1234);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(510, 2), 0x9999);

        Assert.False(NtfsMftScanner.ApplyFixup(record, 512));
    }

    // 屬性內容依 NTFS 常駐／非常駐標頭排列
    private static byte[] Resident(uint type, byte[] content)
    {
        var attribute = new byte[(24 + content.Length + 7) / 8 * 8];
        BinaryPrimitives.WriteUInt32LittleEndian(attribute, type);
        BinaryPrimitives.WriteUInt32LittleEndian(attribute.AsSpan(4), (uint)attribute.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(attribute.AsSpan(16), (uint)content.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(attribute.AsSpan(20), 24);
        content.CopyTo(attribute, 24);
        return attribute;
    }

    private static byte[] NonResidentData(long realSize, long allocated, ushort flags = 0, long? totalAllocated = null, string name = "")
    {
        var nameBytes = Encoding.Unicode.GetBytes(name);
        var attribute = new byte[(72 + nameBytes.Length + 7) / 8 * 8];
        BinaryPrimitives.WriteUInt32LittleEndian(attribute, 0x80);
        BinaryPrimitives.WriteUInt32LittleEndian(attribute.AsSpan(4), (uint)attribute.Length);
        attribute[8] = 1;
        attribute[9] = (byte)name.Length;
        BinaryPrimitives.WriteUInt16LittleEndian(attribute.AsSpan(10), 72);
        BinaryPrimitives.WriteUInt16LittleEndian(attribute.AsSpan(12), flags);
        BinaryPrimitives.WriteInt64LittleEndian(attribute.AsSpan(40), allocated);
        BinaryPrimitives.WriteInt64LittleEndian(attribute.AsSpan(48), realSize);
        BinaryPrimitives.WriteInt64LittleEndian(attribute.AsSpan(64), totalAllocated ?? 0);
        nameBytes.CopyTo(attribute, 72);
        return attribute;
    }

    private static byte[] FileName(string name, long modified)
    {
        var content = new byte[66 + name.Length * 2];
        BinaryPrimitives.WriteUInt64LittleEndian(content, 5);
        BinaryPrimitives.WriteInt64LittleEndian(content.AsSpan(16), modified);
        content[64] = (byte)name.Length;
        content[65] = 1;
        Encoding.Unicode.GetBytes(name).CopyTo(content, 66);
        return Resident(0x30, content);
    }

    private static byte[] Record(ulong baseRef, params byte[][] attributes)
    {
        var record = new byte[1024];
        BinaryPrimitives.WriteUInt32LittleEndian(record, 0x454C4946);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4), 48);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(20), 56);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(32), baseRef);
        var offset = 56;
        foreach (var attribute in attributes)
        {
            attribute.CopyTo(record, offset);
            offset += attribute.Length;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(offset), 0xFFFFFFFF);
        return record;
    }

    private static Dictionary<ulong, NtfsMftScanner.MftEntry> Parse(params (ulong Index, byte[] Record)[] records)
    {
        var entries = new Dictionary<ulong, NtfsMftScanner.MftEntry>();
        var sizes = new Dictionary<ulong, long>();
        var names = new Dictionary<ulong, NtfsMftScanner.MftName>();
        foreach (var (index, record) in records)
        {
            NtfsMftScanner.ParseRecord(index, record, 512, entries, sizes, names);
        }

        NtfsMftScanner.MergeExtensionRecords(entries, sizes, names);
        return entries;
    }

    [Fact]
    public void ParseRecord_NameAndSizeInExtensionRecord_AreMergedIntoBase()
    {
        var entries = Parse(
            (100, Record(0)),
            (101, Record(100, FileName("big.bin", 0), NonResidentData(5000, 8192))),
            (102, Record(0)));

        var entry = Assert.Single(entries).Value;
        Assert.Equal("big.bin", entry.Name.Value);
        Assert.Equal(5000, entry.SizeBytes);
    }

    [Fact]
    public void ParseRecord_ModifiedTime_ComesFromStandardInformation()
    {
        var stale = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var current = new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var standardInfo = new byte[48];
        BinaryPrimitives.WriteInt64LittleEndian(standardInfo.AsSpan(8), current.ToFileTimeUtc());

        var entries = Parse((100, Record(0, Resident(0x10, standardInfo), FileName("a.txt", stale.ToFileTimeUtc()))));

        Assert.Equal(current.ToLocalTime(), entries[100].LastWriteTime);
    }

    [Theory]
    [InlineData((ushort)0x0001)]
    [InlineData((ushort)0x8000)]
    public void ParseRecord_CompressedOrSparse_UsesAllocatedSize(ushort flags)
    {
        var entries = Parse((100, Record(0, FileName("s.vhd", 0), NonResidentData(1_000_000, 1_048_576, flags, 4096))));

        Assert.Equal(4096, entries[100].SizeBytes);
    }

    [Fact]
    public void ParseRecord_WofCompressed_UsesCompressedStreamAllocation()
    {
        var entries = Parse((100, Record(
            0,
            FileName("app.dll", 0),
            NonResidentData(100_000, 102_400, 0x8000, 0),
            NonResidentData(30_000, 32_768, name: "WofCompressedData"),
            NonResidentData(900_000, 901_120, name: "other"))));

        Assert.Equal(32_768, entries[100].SizeBytes);
    }

    [Fact]
    public void DecodeDataRuns_PositiveAndNegativeDeltas_DecodesCorrectly()
    {
        // Run 1: len=1 byte (0x10=16 clusters), offset=2 bytes (+0x0100=256) => LCN 256, count 16
        // Run 2: len=1 byte (0x08=8 clusters), offset=1 byte (-16 = 0xF0) => LCN 240, count 8
        // Terminator: 0x00
        byte[] bytes = [0x21, 0x10, 0x00, 0x01, 0x11, 0x08, 0xF0, 0x00];

        var runs = NtfsMftScanner.DecodeDataRuns(bytes);

        Assert.Equal(2, runs.Count);
        Assert.Equal(256, runs[0].Lcn);
        Assert.Equal(16, runs[0].ClusterCount);
        Assert.Equal(240, runs[1].Lcn);
        Assert.Equal(8, runs[1].ClusterCount);
    }
}
