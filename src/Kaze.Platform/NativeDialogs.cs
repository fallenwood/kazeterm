namespace Kaze;

using System.Runtime.InteropServices;

public static class NativeDialogs
{
    public static string? PickFileToOpen()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        return PickFile(false, "All files\0*.*\0Text files\0*.txt;*.md;*.cs;*.json;*.toml;*.xml\0\0", "Open file");
    }

    public static string? PickFileToSave(string fileName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        return PickFile(true, "All files\0*.*\0Text files\0*.txt;*.md\0\0", "Save file", fileName);
    }

    public static string? PickSettingsToOpen()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        return PickFile(false, "TOML configuration\0*.toml\0JSON configuration\0*.json\0All files\0*.*\0\0", "Import configuration");
    }

    public static string? PickSettingsToSave()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        return PickFile(true, "TOML configuration\0*.toml\0JSON configuration\0*.json\0All files\0*.*\0\0", "Export configuration", "kaze-settings.toml");
    }

    public static string? PickFolder(nint owner = 0)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var initialization = OleInitialize(0);
        if (initialization < 0)
        {
            throw new COMException("Cannot initialize the Windows folder dialog.", initialization);
        }

        try
        {
            var title = Marshal.StringToHGlobalUni("Open folder");
            try
            {
                var displayName = Marshal.AllocHGlobal(260 * 2);
                try
                {
                    var browse = new BrowseInfo
                    {
                        Owner = owner,
                        DisplayName = displayName,
                        Title = title,
                        Flags = BifReturnOnlyFsDirs | BifNewDialogStyle
                    };
                    var item = SHBrowseForFolderW(ref browse);
                    if (item == 0)
                    {
                        return null;
                    }

                    try
                    {
                        var buffer = new char[32768];
                        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                        try
                        {
                            unsafe
                            {
                                if (!SHGetPathFromIDListW(item, (IntPtr)handle.AddrOfPinnedObject()))
                                {
                                    throw new COMException("Cannot resolve the selected folder.", unchecked((int)0x80004005));
                                }

                                return new string(buffer).TrimEnd('\0');
                            }
                        }
                        finally
                        {
                            handle.Free();
                        }
                    }
                    finally
                    {
                        CoTaskMemFree(item);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(displayName);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(title);
            }
        }
        finally
        {
            if (initialization == 0)
            {
                OleUninitialize();
            }
        }
    }

    public static void RevealInShell(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"",
                    UseShellExecute = true
                });
                return;
            }

            if (OperatingSystem.IsMacOS())
            {
                System.Diagnostics.Process.Start("open", $"-R \"{path}\"");
            }
            else
            {
                var directory = File.Exists(path) ? System.IO.Path.GetDirectoryName(path) ?? path : path;
                System.Diagnostics.Process.Start("xdg-open", $"\"{directory}\"");
            }
        }
        catch
        {
            // Shell integration is best-effort. The editor remains usable when no file manager is available.
        }
    }

    private static string? PickFile(bool save, string filter, string title, string? initialName = null)
    {
        var buffer = new char[32_768];
        if (initialName is not null)
        {
            initialName.AsSpan().CopyTo(buffer);
        }

        var fileHandle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            unsafe
            {
                var options = new OpenFileNameW
                {
                    StructSize = (uint)sizeof(OpenFileNameW),
                    Filter = Marshal.StringToHGlobalUni(filter),
                    File = (IntPtr)fileHandle.AddrOfPinnedObject(),
                    MaxFile = (uint)buffer.Length,
                    Title = Marshal.StringToHGlobalUni(title),
                    Flags = OfnExplorer | OfnPathMustExist | OfnLongNames | (save ? OfnOverwritePrompt : OfnFileMustExist)
                };

                try
                {
                    var result = save ? GetSaveFileNameW(ref options) : GetOpenFileNameW(ref options);
                    if (!result)
                    {
                        return null;
                    }

                    return new string(buffer).TrimEnd('\0');
                }
                finally
                {
                    Marshal.FreeHGlobal(options.Filter);
                    Marshal.FreeHGlobal(options.Title);
                }
            }
        }
        finally
        {
            fileHandle.Free();
        }
    }

    private const uint BifReturnOnlyFsDirs = 0x0001;
    private const uint BifNewDialogStyle = 0x0040;
    private const uint OfnOverwritePrompt = 0x00000002;
    private const uint OfnFileMustExist = 0x00001000;
    private const uint OfnPathMustExist = 0x00000800;
    private const uint OfnExplorer = 0x00080000;
    private const uint OfnLongNames = 0x00200000;

    [DllImport("ole32.dll")]
    private static extern int OleInitialize(nint reserved);

    [DllImport("ole32.dll")]
    private static extern void OleUninitialize();

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHBrowseForFolderW(ref BrowseInfo browseInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SHGetPathFromIDListW(nint item, IntPtr path);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(nint buffer);

    [DllImport("comdlg32.dll", EntryPoint = "GetOpenFileNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOpenFileNameW(ref OpenFileNameW options);

    [DllImport("comdlg32.dll", EntryPoint = "GetSaveFileNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSaveFileNameW(ref OpenFileNameW options);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BrowseInfo
    {
        public nint Owner;
        public nint Root;
        public nint DisplayName;
        public nint Title;
        public uint Flags;
        public nint Callback;
        public nint UserData;
        public int Image;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OpenFileNameW
    {
        public uint StructSize;
        public IntPtr Owner;
        public IntPtr Instance;
        public IntPtr Filter;
        public IntPtr CustomFilter;
        public uint MaxCustomFilter;
        public uint FilterIndex;
        public IntPtr File;
        public uint MaxFile;
        public IntPtr FileTitle;
        public uint MaxFileTitle;
        public IntPtr InitialDirectory;
        public IntPtr Title;
        public uint Flags;
        public ushort FileOffset;
        public ushort FileExtension;
        public IntPtr DefaultExtension;
        public IntPtr CustomData;
        public IntPtr Hook;
        public IntPtr TemplateName;
        public IntPtr Reserved;
        public uint ReservedSize;
        public uint FlagsExtended;
    }
}
