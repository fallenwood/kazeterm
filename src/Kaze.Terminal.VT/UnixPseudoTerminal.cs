namespace Kaze.Terminal.VT;

using System.ComponentModel;
using System.Runtime.InteropServices;

internal sealed partial class UnixPseudoTerminal(string shell, string[] arguments, string directory, int columns, int rows, IReadOnlyDictionary<string, string>? environment = null) : IPseudoTerminal
{
    // The spawn structures are opaque: 512 bytes accommodates Linux libc; Darwin stores a pointer.
    private const int SpawnStorageSize = 512;
    private const short LinuxSetSessionId = 0x80;
    private const short DarwinSetSessionId = 0x0400;
    private int master = -1;
    private int pid;
    private int running;
    private int disposed;
    private int exitCode;
    private static int resolverRegistered;

    public bool IsRunning => Volatile.Read(ref this.running) != 0;
    public event Action<byte[], int>? Output;
    public event Action<int>? Exited;
    public event Action<string>? Error;

    internal static void RegisterLibraryResolver()
    {
        if (Interlocked.Exchange(ref resolverRegistered, 1) != 0) return;
        NativeLibrary.SetDllImportResolver(typeof(UnixPseudoTerminal).Assembly, (name, _, _) =>
        {
            if (name == "terminal_libc")
            {
                if (OperatingSystem.IsMacOS()) return NativeLibrary.TryLoad("/usr/lib/libSystem.B.dylib", out var mac) ? mac : 0;
                if (NativeLibrary.TryLoad("libc.so.6", out var handle))
                {
                    if (NativeLibrary.TryGetExport(handle, "shm_open", out _)) return handle;
                    if (NativeLibrary.TryLoad("librt.so.1", out var rt)) return rt;
                    return handle;
                }
                return 0;
            }

            if (name == "terminal_util")
            {
                if (OperatingSystem.IsMacOS())
                {
                    if (NativeLibrary.TryLoad("/usr/lib/libutil.dylib", out var mac)) return mac;
                    return NativeLibrary.TryLoad("/usr/lib/libSystem.B.dylib", out var system) ? system : 0;
                }

                return NativeLibrary.TryLoad("libutil.so.1", out var linux) ? linux : 0;
            }

            return 0;
        });
    }

    public unsafe void Start()
    {
        RegisterLibraryResolver();
        var pointers = new List<nint>();
        var argv = nint.Zero;
        var envp = nint.Zero;
        nint shellPointer = 0;
        nint directoryPointer = 0;
        nint name = 0;
        nint actions = 0;
        nint attributes = 0;
        var slave = -1;
        var actionsInitialized = false;
        var attributesInitialized = false;
        try
        {
            shellPointer = Marshal.StringToCoTaskMemUTF8(shell);
            directoryPointer = Marshal.StringToCoTaskMemUTF8(directory);
            pointers.Add(shellPointer);
            foreach (var argument in arguments) pointers.Add(Marshal.StringToCoTaskMemUTF8(argument));
            pointers.Add(0);
            argv = AllocatePointers(pointers);
            var variables = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables()) variables[(string)entry.Key] = (string)entry.Value!;
            var terminfoDir = TerminalTerminfo.DefaultTerminfoDirectory;
            // Nested shells inherit TERM too; .NET/PowerShell only enables cursor movement for recognized names.
            variables["TERM"] = TerminalTerminfo.FallbackTermName;
            if (TerminalTerminfo.TryCompileLocal(terminfoDir))
            {
                var existingTerminfo = variables.TryGetValue("TERMINFO_DIRS", out var cur) ? cur : string.Empty;
                variables["TERMINFO_DIRS"] = string.IsNullOrEmpty(existingTerminfo) ? terminfoDir + ":" : terminfoDir + ":" + existingTerminfo;
            }
            variables["COLORTERM"] = TerminalTerminfo.ColorTerm;
            variables["TERM_PROGRAM"] = TerminalTerminfo.TermProgram;
            if (environment is not null)
                foreach (var (key, value) in environment) variables[key] = value;
            var values = new List<nint>();
            foreach (var (key, value) in variables)
            {
                if (key.Length == 0 || key.Contains('=')) continue;
                values.Add(Marshal.StringToCoTaskMemUTF8(key + "=" + value));
            }
            values.Add(0);
            envp = AllocatePointers(values);
            pointers.AddRange(values);

            var size = new Native.Size((ushort)rows, (ushort)columns);
            name = Marshal.AllocHGlobal(256);
            if (Native.OpenPty(out var master, out var openedSlave, name, 0, ref size) < 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            this.master = master;
            slave = openedSlave;
            actions = Marshal.AllocHGlobal(SpawnStorageSize);
            attributes = Marshal.AllocHGlobal(SpawnStorageSize);
            CheckSpawn(Native.ActionsInit(actions));
            actionsInitialized = true;
            CheckSpawn(Native.AttributesInit(attributes));
            attributesInitialized = true;
            CheckSpawn(Native.SetFlags(attributes, OperatingSystem.IsMacOS() ? DarwinSetSessionId : LinuxSetSessionId));
            CheckSpawn(Native.AddChdir(actions, directoryPointer));
            if (this.master > 2) CheckSpawn(Native.AddClose(actions, this.master));
            if (slave > 2) CheckSpawn(Native.AddClose(actions, slave));
            // Reopen the slave after setsid so it becomes the child's controlling terminal.
            CheckSpawn(Native.AddOpen(actions, 0, name, 2, 0));
            CheckSpawn(Native.AddDup(actions, 0, 1));
            CheckSpawn(Native.AddDup(actions, 0, 2));
            CheckSpawn(Native.Spawn(out var pid, shellPointer, actions, attributes, argv, envp));
            this.pid = pid;

            Volatile.Write(ref this.running, 1);
            new Thread(this.ReadLoop) { IsBackground = true, Name = "Kaze terminal reader" }.Start();
        }
        catch (Exception exception) when (exception is Win32Exception or DllNotFoundException or EntryPointNotFoundException)
        {
            this.Error?.Invoke(exception.Message);
            this.Dispose();
        }
        finally
        {
            if (actionsInitialized) Native.ActionsDestroy(actions);
            if (attributesInitialized) Native.AttributesDestroy(attributes);
            if (actions != 0) Marshal.FreeHGlobal(actions);
            if (attributes != 0) Marshal.FreeHGlobal(attributes);
            if (slave >= 0) Native.Close(slave);
            if (name != 0) Marshal.FreeHGlobal(name);
            if (argv != 0) Marshal.FreeHGlobal(argv);
            if (envp != 0) Marshal.FreeHGlobal(envp);
            foreach (var pointer in pointers) if (pointer != 0 && pointer != shellPointer) Marshal.FreeCoTaskMem(pointer);
            if (shellPointer != 0) Marshal.FreeCoTaskMem(shellPointer);
            if (directoryPointer != 0) Marshal.FreeCoTaskMem(directoryPointer);
        }
    }

    private static void CheckSpawn(int result)
    {
        if (result != 0) throw new Win32Exception(result);
    }

    private static unsafe nint AllocatePointers(List<nint> pointers)
    {
        var buffer = Marshal.AllocHGlobal(pointers.Count * sizeof(nint));
        for (var index = 0; index < pointers.Count; index++) ((nint*)buffer)[index] = pointers[index];
        return buffer;
    }

    public unsafe void Write(byte[] data)
    {
        if (this.master < 0) return;
        fixed (byte* pointer = data)
        {
            var offset = 0;
            while (offset < data.Length)
            {
                var result = Native.Write(this.master, pointer + offset, (nuint)(data.Length - offset));
                if (result < 0)
                {
                    var error = Marshal.GetLastPInvokeError();
                    if (error == 4) continue;
                    if (error == 5) return;
                    throw new Win32Exception(error);
                }

                if (result == 0) return;
                offset += (int)result;
            }
        }
    }

    public void Resize(int columns, int rows)
    {
        if (this.master < 0) return;
        var size = new Native.Size((ushort)rows, (ushort)columns);
        if (Native.Ioctl(this.master, OperatingSystem.IsMacOS() ? 0x80087467 : 0x5414, ref size) < 0)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != 9) this.Error?.Invoke(new Win32Exception(error).Message);
        }
    }

    private unsafe void ReadLoop()
    {
        var data = new byte[65536];
        try
        {
            while (Volatile.Read(ref this.disposed) == 0)
            {
                var poll = new Native.Poll { Descriptor = this.master, Events = 1 };
                var ready = Native.PollFd(ref poll, 1, 100);
                if (ready == 0) continue;
                if (ready < 0)
                {
                    var error = Marshal.GetLastPInvokeError();
                    if (error == 4) continue;
                    if (Volatile.Read(ref this.disposed) == 0) this.Error?.Invoke(new Win32Exception(error).Message);
                    break;
                }

                if ((poll.EventsReturned & 1) != 0)
                {
                    fixed (byte* pointer = data)
                    {
                        var count = Native.Read(this.master, pointer, (nuint)data.Length);
                        if (count > 0)
                        {
                            this.Output?.Invoke(data, (int)count);
                            continue;
                        }

                        if (count == 0) break;
                        var error = Marshal.GetLastPInvokeError();
                        if (error == 4) continue;
                        if (error != 5 && Volatile.Read(ref this.disposed) == 0) this.Error?.Invoke(new Win32Exception(error).Message);
                        break;
                    }
                }

                if ((poll.EventsReturned & (8 | 16 | 32)) != 0) break;
            }
        }
        finally
        {
            for (var attempt = 0; attempt < 20 && this.pid > 0; attempt++)
            {
                var result = Native.WaitPid(this.pid, out var status, 1);
                if (result == this.pid)
                {
                    this.exitCode = (status & 127) == 0 ? (status >> 8) & 255 : 128 + (status & 127);
                    break;
                }

                if (result < 0 || Volatile.Read(ref this.disposed) != 0) break;
                Thread.Sleep(10);
            }

            Volatile.Write(ref this.running, 0);
            if (Volatile.Read(ref this.disposed) == 0)
            {
                this.Exited?.Invoke(this.exitCode);
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) != 0) return;
        if (this.pid > 0)
        {
            Native.Kill(-this.pid, 15);
            Native.Kill(this.pid, 15);
        }

        if (this.master >= 0)
        {
            Native.Close(this.master);
            this.master = -1;
        }
    }

    private static partial class Native
    {
        [StructLayout(LayoutKind.Sequential)] internal readonly record struct Size(ushort Rows, ushort Columns, ushort X = 0, ushort Y = 0);
        [StructLayout(LayoutKind.Sequential)] internal struct Poll { public int Descriptor; public short Events, EventsReturned; }
        [LibraryImport("terminal_util", EntryPoint = "openpty", SetLastError = true)] internal static partial int OpenPty(out int master, out int slave, nint name, nint termios, ref Size size);
        [LibraryImport("terminal_libc", EntryPoint = "posix_spawn_file_actions_init")] internal static partial int ActionsInit(nint actions);
        [LibraryImport("terminal_libc", EntryPoint = "posix_spawn_file_actions_destroy")] internal static partial int ActionsDestroy(nint actions);
        [LibraryImport("terminal_libc", EntryPoint = "posix_spawnattr_init")] internal static partial int AttributesInit(nint attributes);
        [LibraryImport("terminal_libc", EntryPoint = "posix_spawnattr_destroy")] internal static partial int AttributesDestroy(nint attributes);
        [LibraryImport("terminal_libc", EntryPoint = "posix_spawnattr_setflags")] internal static partial int SetFlags(nint attributes, short flags);
        [LibraryImport("terminal_libc", EntryPoint = "posix_spawn_file_actions_addchdir_np")] internal static partial int AddChdir(nint actions, nint directory);
        [LibraryImport("terminal_libc", EntryPoint = "posix_spawn_file_actions_addclose")] internal static partial int AddClose(nint actions, int descriptor);
        [LibraryImport("terminal_libc", EntryPoint = "posix_spawn_file_actions_addopen")] internal static partial int AddOpen(nint actions, int descriptor, nint path, int flags, uint mode);
        [LibraryImport("terminal_libc", EntryPoint = "posix_spawn_file_actions_adddup2")] internal static partial int AddDup(nint actions, int from, int to);
        [LibraryImport("terminal_libc", EntryPoint = "posix_spawnp")] internal static partial int Spawn(out int pid, nint file, nint actions, nint attributes, nint argv, nint envp);
        [LibraryImport("terminal_libc", EntryPoint = "read", SetLastError = true)] internal static unsafe partial nint Read(int descriptor, byte* data, nuint size);
        [LibraryImport("terminal_libc", EntryPoint = "write", SetLastError = true)] internal static unsafe partial nint Write(int descriptor, byte* data, nuint size);
        [LibraryImport("terminal_libc", EntryPoint = "ioctl", SetLastError = true)] internal static partial int Ioctl(int descriptor, nuint request, ref Size size);
        [LibraryImport("terminal_libc", EntryPoint = "poll", SetLastError = true)] internal static partial int PollFd(ref Poll poll, nuint count, int timeout);
        [LibraryImport("terminal_libc", EntryPoint = "waitpid", SetLastError = true)] internal static partial int WaitPid(int pid, out int status, int options);
        [LibraryImport("terminal_libc", EntryPoint = "kill", SetLastError = true)] internal static partial int Kill(int pid, int signal);
        [LibraryImport("terminal_libc", EntryPoint = "close", SetLastError = true)] internal static partial int Close(int descriptor);
    }
}
