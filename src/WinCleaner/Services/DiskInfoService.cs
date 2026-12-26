using System.IO;
using System.Runtime.InteropServices;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;

namespace Com.WinCleaner.Services;

public sealed class DiskInfoService : IDiskInfoService
{
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const int PropertyStandardQuery = 0;
    private const int StorageDeviceSeekPenaltyProperty = 7;
    private const int StorageDeviceProperty = 0;
    private const int BusTypeNvme = 17;

    private readonly ILogger<DiskInfoService> _logger;

    public DiskInfoService(ILogger<DiskInfoService> logger)
    {
        _logger = logger;
    }

    public Task<IReadOnlyList<DiskDriveInfo>> GetDrivesAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run<IReadOnlyList<DiskDriveInfo>>(() =>
        {
            var results = new List<DiskDriveInfo>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                try
                {
                    var letter = drive.Name.TrimEnd('\\');
                    var mediaType = DetectMediaType(letter);
                    results.Add(new DiskDriveInfo
                    {
                        DriveLetter = letter,
                        VolumeLabel = drive.VolumeLabel,
                        MediaType = mediaType,
                        FileSystem = drive.DriveFormat,
                        TotalBytes = drive.TotalSize,
                        FreeBytes = drive.TotalFreeSpace
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "讀取磁碟資訊失敗：{Drive}", drive.Name);
                }
            }

            return results;
        }, cancellationToken);
    }

    private static string DetectMediaType(string driveLetter)
    {
        try
        {
            var volumePath = $@"\\.\{driveLetter}";
            using var handle = CreateFile(
                volumePath,
                0,
                FileShareRead | FileShareWrite,
                IntPtr.Zero,
                OpenExisting,
                0,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                return "未知";
            }

            if (IsNvmeBus(handle))
            {
                return "NVMe SSD";
            }

            var hasSeekPenalty = QuerySeekPenalty(handle);
            if (hasSeekPenalty.HasValue)
            {
                return hasSeekPenalty.Value ? "HDD" : "SSD";
            }
        }
        catch
        {
            // 無權限或虛擬磁碟時回傳未知
        }

        return "未知";
    }

    private static bool IsNvmeBus(SafeFileHandle handle)
    {
        var query = new StoragePropertyQuery
        {
            PropertyId = StorageDeviceProperty,
            QueryType = PropertyStandardQuery
        };

        var buffer = new byte[1024];
        if (!DeviceIoControl(
                handle,
                IoctlStorageQueryProperty,
                ref query,
                Marshal.SizeOf<StoragePropertyQuery>(),
                buffer,
                buffer.Length,
                out var bytesReturned,
                IntPtr.Zero) || bytesReturned < 32)
        {
            return false;
        }

        // STORAGE_DEVICE_DESCRIPTOR.BusType 位於 offset 28（4 bytes）
        var busType = BitConverter.ToInt32(buffer, 28);
        return busType == BusTypeNvme;
    }

    private static bool? QuerySeekPenalty(SafeFileHandle handle)
    {
        var query = new StoragePropertyQuery
        {
            PropertyId = StorageDeviceSeekPenaltyProperty,
            QueryType = PropertyStandardQuery
        };

        var buffer = new byte[Marshal.SizeOf<DeviceSeekPenaltyDescriptor>()];
        if (!DeviceIoControl(
                handle,
                IoctlStorageQueryProperty,
                ref query,
                Marshal.SizeOf<StoragePropertyQuery>(),
                buffer,
                buffer.Length,
                out var bytesReturned,
                IntPtr.Zero) || bytesReturned < 9)
        {
            return null;
        }

        return buffer[8] != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StoragePropertyQuery
    {
        public int PropertyId;
        public int QueryType;
        public byte AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceSeekPenaltyDescriptor
    {
        public int Version;
        public int Size;
        [MarshalAs(UnmanagedType.U1)]
        public bool IncursSeekPenalty;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        ref StoragePropertyQuery lpInBuffer,
        int nInBufferSize,
        byte[] lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);
}
