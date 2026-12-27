using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Com.WinCleaner.Services.Deletion;

public static class RecycleBinHelper
{
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;

    private const uint TsfDeleteRecycleIfPossible = 0x00000080;
    private const int HResultAbort = unchecked((int)0x80004004);

    private const uint FofxRecycleOnDelete = 0x00080000;
    private const uint FofFlags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi | FofxRecycleOnDelete;

    private const uint SherbNoConfirmation = 0x00000001;
    private const uint SherbNoProgressUi = 0x00000002;
    private const uint SherbNoSound = 0x00000004;

    private const int HResultUnexpected = unchecked((int)0x8000FFFF);

    private static readonly Guid ClsidFileOperation = new("3AD05575-8857-4850-9277-11B85BDB8E09");

    public static bool MoveToRecycleBin(string path)
    {
        return !string.IsNullOrWhiteSpace(path) &&
               FilterRecyclable([path]).Count == 1 &&
               RecycleCore(path);
    }

    private static bool RecycleCore(string path)
    {
        if (RunOnSta(() => TryMoveViaIFileOperation(path)))
        {
            return true;
        }

        // 若部分情境下檔案已移入回收筒但 COM 回傳非零，避免誤判。
        // 不可退回 SHFileOperation：超過回收筒容量時它會直接永久刪除。
        return !File.Exists(path) && !Directory.Exists(path);
    }

    /// <summary>
    /// 透過單一 IFileOperation COM 實例於 STA 執行緒批次移至資源回收筒，大幅降低 Shell 通知與 COM 建立成本。
    /// 若整批執行失敗（例如其中一檔被鎖定），會先辨識已成功移走的路徑，再對剩餘路徑逐檔重試以最大化成功數。
    /// </summary>
    public static HashSet<string> MoveBatchToRecycleBin(IReadOnlyCollection<string> paths)
    {
        var succeeded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        paths = FilterRecyclable(paths);
        if (paths.Count == 0)
        {
            return succeeded;
        }

        if (paths.Count == 1)
        {
            var single = paths.First();
            if (RecycleCore(single))
            {
                succeeded.Add(single);
            }

            return succeeded;
        }

        var batchResult = RunOnSta(() =>
        {
            var ok = TryMoveBatchViaIFileOperation(paths, out var queued);
            return (ok, queued);
        });

        if (batchResult.ok)
        {
            foreach (var p in batchResult.queued)
            {
                succeeded.Add(p);
            }

            return succeeded;
        }

        // Fallback：先辨識批次中已實際移除的項目（避免部分成功被誤報為略過），剩餘項目逐檔重試
        var queuedSet = new HashSet<string>(batchResult.queued, StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            if (queuedSet.Contains(path) &&
                !File.Exists(path) &&
                !Directory.Exists(path))
            {
                succeeded.Add(path);
                continue;
            }

            if (RecycleCore(path))
            {
                succeeded.Add(path);
            }
        }

        return succeeded;
    }

    /// <summary>
    /// 排除放不進回收筒的檔案。超過容量的單一檔案 Shell 會直接永久刪除，且刪除前回呼無法分辨，必須事先擋下。
    /// 資料夾由 <see cref="RecycleOnlySink"/> 把關。
    /// </summary>
    private static List<string> FilterRecyclable(IReadOnlyCollection<string> paths)
    {
        var result = new List<string>(paths.Count);
        var remaining = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var file = new FileInfo(path);
            if (!file.Exists)
            {
                result.Add(path);
                continue;
            }

            var root = Path.GetPathRoot(file.FullName) ?? string.Empty;
            if (!remaining.TryGetValue(root, out var capacity))
            {
                capacity = GetRecycleCapacityBytes(root);
            }

            // 同一批的累計大小也不可超過容量，否則較早放入的項目會被擠出
            if (file.Length <= capacity)
            {
                remaining[root] = capacity - file.Length;
                result.Add(path);
            }
        }

        return result;
    }

    private static long GetRecycleCapacityBytes(string root)
    {
        try
        {
            var drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed)
            {
                return 0;
            }

            var volumeName = new StringBuilder(64);
            if (GetVolumeNameForVolumeMountPoint(root, volumeName, volumeName.Capacity))
            {
                // 格式為 \\?\Volume{GUID}\
                var name = volumeName.ToString();
                var start = name.IndexOf('{');
                var end = name.IndexOf('}');
                if (start >= 0 && end > start)
                {
                    using var key = Registry.CurrentUser.OpenSubKey(
                        $@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\{name[start..(end + 1)]}");
                    if (key?.GetValue("NukeOnDelete") is 1)
                    {
                        return 0;
                    }

                    if (key?.GetValue("MaxCapacity") is int megabytes)
                    {
                        return megabytes * 1024L * 1024L;
                    }
                }
            }

            // 尚無設定值時取保守估計
            return drive.TotalSize / 20;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return 0;
        }
    }

    private static T RunOnSta<T>(Func<T> action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return action();
        }

        T result = default!;
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        })
        {
            IsBackground = true,
            Name = "WinCleaner.RecycleBin.STA"
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured is not null)
        {
            throw captured;
        }

        return result;
    }

    public static (long SizeBytes, long ItemCount) QueryRecycleBin()
    {
        var info = new ShQueryRbInfo
        {
            cbSize = (uint)Marshal.SizeOf<ShQueryRbInfo>()
        };

        var hr = SHQueryRecycleBin(null, ref info);
        return hr == 0 ? (info.i64Size, info.i64NumItems) : (0, 0);
    }

    public static bool EmptyRecycleBin()
    {
        var hr = SHEmptyRecycleBin(
            IntPtr.Zero,
            null,
            SherbNoConfirmation | SherbNoProgressUi | SherbNoSound);
        // 資源回收筒已空時 Windows 會回傳 E_UNEXPECTED，視為成功
        return hr == 0 || hr == HResultUnexpected;
    }

    private static bool TryMoveViaIFileOperation(string path)
    {
        IFileOperation? fileOp = null;
        IShellItem? shellItem = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidFileOperation);
            if (type is null)
            {
                return false;
            }

            fileOp = (IFileOperation?)Activator.CreateInstance(type);
            if (fileOp is null)
            {
                return false;
            }

            if (fileOp.SetOperationFlags(FofFlags) != 0)
            {
                return false;
            }

            fileOp.Advise(new RecycleOnlySink(), out _);

            var riid = typeof(IShellItem).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref riid, out shellItem) != 0 || shellItem is null)
            {
                return false;
            }

            if (fileOp.DeleteItem(shellItem, IntPtr.Zero) != 0)
            {
                return false;
            }

            if (fileOp.PerformOperations() != 0)
            {
                return false;
            }

            return fileOp.GetAnyOperationsAborted(out var aborted) == 0 && !aborted;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (shellItem is not null)
            {
                Marshal.ReleaseComObject(shellItem);
            }

            if (fileOp is not null)
            {
                Marshal.ReleaseComObject(fileOp);
            }
        }
    }

    private static bool TryMoveBatchViaIFileOperation(IReadOnlyCollection<string> paths, out List<string> queuedPaths)
    {
        queuedPaths = new List<string>(paths.Count);
        IFileOperation? fileOp = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidFileOperation);
            if (type is null)
            {
                return false;
            }

            fileOp = (IFileOperation?)Activator.CreateInstance(type);
            if (fileOp is null || fileOp.SetOperationFlags(FofFlags) != 0)
            {
                return false;
            }

            fileOp.Advise(new RecycleOnlySink(), out _);
            var riid = typeof(IShellItem).GUID;
            foreach (var path in paths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                IShellItem? shellItem = null;
                try
                {
                    if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref riid, out shellItem) == 0 &&
                        shellItem is not null &&
                        fileOp.DeleteItem(shellItem, IntPtr.Zero) == 0)
                    {
                        queuedPaths.Add(path);
                    }
                }
                finally
                {
                    if (shellItem is not null)
                    {
                        Marshal.ReleaseComObject(shellItem);
                    }
                }
            }

            if (queuedPaths.Count == 0)
            {
                return false;
            }

            if (fileOp.PerformOperations() != 0)
            {
                return false;
            }

            return fileOp.GetAnyOperationsAborted(out var aborted) == 0 && !aborted;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (fileOp is not null)
            {
                Marshal.ReleaseComObject(fileOp);
            }
        }
    }

    [ComImport]
    [Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        int Advise(IFileOperationProgressSink pfops, out uint pdwCookie);
        int Unadvise(uint dwCookie);
        int SetOperationFlags(uint dwOperationFlags);
        int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string pszMessage);
        int SetProgressDialog(IntPtr popd);
        int SetProperties(IntPtr pproparray);
        int SetOwnerWindow(IntPtr hwndOwner);
        int ApplyPropertiesToItem(IShellItem psiItem);
        int ApplyPropertiesToItems(IntPtr punkItems);
        int RenameItem(IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
        int RenameItems(IntPtr pUnkItems, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
        int MoveItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, IntPtr pfopsItem);
        int MoveItems(IntPtr punkItems, IShellItem psiDestinationFolder);
        int CopyItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszCopyName, IntPtr pfopsItem);
        int CopyItems(IntPtr punkItems, IShellItem psiDestinationFolder);
        int DeleteItem(IShellItem psiItem, IntPtr pfopsItem);
        int DeleteItems(IntPtr punkItems);
        int NewItem(IShellItem psiDestinationFolder, uint dwFileAttributes, [MarshalAs(UnmanagedType.LPWStr)] string pszName, [MarshalAs(UnmanagedType.LPWStr)] string? pszTemplateName, IntPtr pfopsItem);
        int PerformOperations();
        int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool pfAnyOperationsAborted);
    }

    [ComImport]
    [Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int hr);
        [PreserveSig] int PreRenameItem(uint flags, IntPtr item, IntPtr name);
        [PreserveSig] int PostRenameItem(uint flags, IntPtr item, IntPtr name, int hr, IntPtr created);
        [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int hr, IntPtr created);
        [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int hr, IntPtr created);
        [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
        [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int hr, IntPtr created);
        [PreserveSig] int PreNewItem(uint flags, IntPtr folder, IntPtr name);
        [PreserveSig] int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int hr, IntPtr created);
        [PreserveSig] int UpdateProgress(uint total, uint soFar);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    private sealed class RecycleOnlySink : IFileOperationProgressSink
    {
        public int StartOperations() => 0;
        public int FinishOperations(int hr) => 0;
        public int PreRenameItem(uint flags, IntPtr item, IntPtr name) => 0;
        public int PostRenameItem(uint flags, IntPtr item, IntPtr name, int hr, IntPtr created) => 0;
        public int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => 0;
        public int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int hr, IntPtr created) => 0;
        public int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) => 0;
        public int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int hr, IntPtr created) => 0;
        // 系統未打算放入回收筒（超過容量、磁碟機不支援等）時中止，避免靜默永久刪除
        public int PreDeleteItem(uint flags, IntPtr item) =>
            (flags & TsfDeleteRecycleIfPossible) != 0 ? 0 : HResultAbort;
        public int PostDeleteItem(uint flags, IntPtr item, int hr, IntPtr created) => 0;
        public int PreNewItem(uint flags, IntPtr folder, IntPtr name) => 0;
        public int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int hr, IntPtr created) => 0;
        public int UpdateProgress(uint total, uint soFar) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    [ComImport]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        int GetParent(out IShellItem ppsi);
        int GetDisplayName(uint sigdnName, out IntPtr ppszName);
        int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        int Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        public uint cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        out IShellItem? ppv);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(
        string lpszVolumeMountPoint,
        StringBuilder lpszVolumeName,
        int cchBufferLength);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref ShQueryRbInfo pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);
}
