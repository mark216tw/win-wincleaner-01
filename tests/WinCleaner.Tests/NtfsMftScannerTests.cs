using System.Buffers.Binary;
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
