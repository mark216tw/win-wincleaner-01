using System.IO;
using System.Runtime.InteropServices;

namespace Com.WinCleaner.Services.Deletion;

public static class RecycleBinHelper
{
    private const uint FoDelete = 0x0003;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;

    private const uint FofxRecycleOnDelete = 0x00080000;
    private const uint FofFlags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi | FofxRecycleOnDelete;

    private const uint SherbNoConfirmation = 0x00000001;
    private const uint SherbNoProgressUi = 0x00000002;
    private const uint SherbNoSound = 0x00000004;

    private const int HResultUnexpected = unchecked((int)0x8000FFFF);

    private static readonly Guid ClsidFileOperation = new("3AD05575-8857-4850-9277-11B85BDB8E09");

    public static bool MoveToRecycleBin(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (RunOnSta(() => TryMoveViaIFileOperation(path)))
        {
            return true;
        }

        // 若部分情境下檔案已移入回收筒但 COM 回傳非零，避免誤判
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return true;
        }

        // Fallback：舊版 SHFileOperation（僅適用一般長度路徑）
        if (path.Length >= 260)
        {
            return false;
        }

        var fileOp = new ShFileOpStruct
        {
            wFunc = FoDelete,
            pFrom = path + '\0' + '\0',
            fFlags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi
        };

        var result = SHFileOperation(ref fileOp);
        return result == 0 && !fileOp.fAnyOperationsAborted;
    }

    /// <summary>
    /// 透過單一 IFileOperation COM 實例於 STA 執行緒批次移至資源回收筒，大幅降低 Shell 通知與 COM 建立成本。
    /// 若整批執行失敗（例如其中一檔被鎖定），會先辨識已成功移走的路徑，再對剩餘路徑逐檔重試以最大化成功數。
    /// </summary>
    public static HashSet<string> MoveBatchToRecycleBin(IReadOnlyCollection<string> paths)
    {
        var succeeded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (paths.Count == 0)
        {
            return succeeded;
        }

        if (paths.Count == 1)
        {
            var single = paths.First();
            if (MoveToRecycleBin(single))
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

            if (MoveToRecycleBin(path))
            {
                succeeded.Add(path);
            }
        }

        return succeeded;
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
        int Advise(IntPtr pfops, out uint pdwCookie);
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszProgressTitle;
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

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct fileOp);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref ShQueryRbInfo pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);
}
