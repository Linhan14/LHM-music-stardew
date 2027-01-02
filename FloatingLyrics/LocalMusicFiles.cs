using System.Runtime.InteropServices;

namespace FloatingLyrics;

/// <summary>Use the Windows shell directly. SMAPI runs without the Windows Forms runtime.</summary>
internal static class LocalMusicFiles
{
    public static Task<string[]> PickAsync(bool folder, string title, string filter, CancellationToken token)
    {
        var completion = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        IntPtr owner = GetActiveWindow();
        var thread = new Thread(() =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                completion.TrySetResult(Pick(owner, folder, title, filter));
            }
            catch (Exception error) { completion.TrySetException(error); }
        }) { IsBackground = true, Name = "LHM local music picker" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static string[] Pick(IntPtr owner, bool folder, string title, string filter)
    {
        const uint pickFolders = 0x20, fileSystem = 0x40, multiSelect = 0x200, noChangeDir = 8,
            pathMustExist = 0x800, fileMustExist = 0x1000, noRecent = 0x2000000;
        var dialog = (IFileOpenDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(
            new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7"), throwOnError: true)!)!;
        try
        {
            dialog.SetTitle(title);
            dialog.SetOptions(fileSystem | noChangeDir | pathMustExist | noRecent |
                (folder ? pickFolders : multiSelect | fileMustExist));
            if (!folder)
                dialog.SetFileTypes(1, new[] { new Filter { Name = filter, Pattern = "*.m3u;*.m3u8;" + LocalMusicCatalog.AudioFilter } });
            int result = dialog.Show(owner);
            if (result == unchecked((int)0x800704C7)) // HRESULT_FROM_WIN32(ERROR_CANCELLED)
                return Array.Empty<string>();
            Marshal.ThrowExceptionForHR(result);
            dialog.GetResults(out var items);
            try
            {
                items.GetCount(out uint count);
                var files = new string[count];
                for (uint i = 0; i < count; i++)
                {
                    items.GetItemAt(i, out var item);
                    try { item.GetDisplayName(0x80058000, out files[i]); }
                    finally { Marshal.ReleaseComObject(item); }
                }
                return files;
            }
            finally { Marshal.ReleaseComObject(items); }
        }
        finally { Marshal.ReleaseComObject(dialog); }
    }

    public static (string? Title, string? Artist, long Duration) ReadTags(string path)
    {
        Guid iid = typeof(IShellItem2).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var item) < 0)
            return default;
        try
        {
            // System.Title, System.Music.Artist, System.Media.Duration (100 ns).
            var title = new PropertyKey("F29F85E0-4FF9-1068-AB91-08002B27B3D9", 2);
            var artist = new PropertyKey("56A3372E-CE9C-11D2-9F0E-006097C686F6", 2);
            var duration = new PropertyKey("64440490-4C8B-11D1-8B70-080036B11A03", 3);
            string? Read(PropertyKey key) => item.GetString(ref key, out string? value) >= 0 &&
                !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
            return (Read(title), Read(artist), item.GetUInt64(ref duration, out ulong time) >= 0 ? (long)(time / 10000) : 0);
        }
        finally { Marshal.ReleaseComObject(item); }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetActiveWindow();
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem2 item);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Filter
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Pattern;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey
    {
        private readonly Guid fmtid;
        private readonly uint pid;
        public PropertyKey(string format, uint id) => (fmtid, pid) = (new Guid(format), id);
    }

    // The unused slots preserve the native COM vtable order.
    [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr window);
        void SetFileTypes(uint count, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] Filter[] filters);
        void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
        void SetOptions(uint options);
        void GetOptions(); void SetDefaultFolder(); void SetFolder(); void GetFolder();
        void GetCurrentSelection(); void SetFileName(); void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel(); void SetFileNameLabel(); void GetResult(); void AddPlace();
        void SetDefaultExtension(); void Close(); void SetClientGuid(); void ClearClientData(); void SetFilter();
        void GetResults(out IShellItemArray results);
    }

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler(); void GetPropertyStore(); void GetPropertyDescriptionList(); void GetAttributes();
        void GetCount(out uint count);
        void GetItemAt(uint index, out IShellItem item);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(); void GetParent();
        void GetDisplayName(uint type, [MarshalAs(UnmanagedType.LPWStr)] out string path);
    }

    [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        void BindToHandler(); void GetParent(); void GetDisplayName(); void GetAttributes(); void Compare();
        void GetPropertyStore(); void GetPropertyStoreWithCreateObject(); void GetPropertyStoreForKeys();
        void GetPropertyDescriptionList(); void Update(); void GetProperty(); void GetCLSID(); void GetFileTime(); void GetInt32();
        [PreserveSig] int GetString(ref PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string? value);
        void GetUInt32();
        [PreserveSig] int GetUInt64(ref PropertyKey key, out ulong value);
    }
}
