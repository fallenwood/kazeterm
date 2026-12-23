namespace Kaze.Terminal.VT;

using System.ComponentModel;
using System.Runtime.InteropServices;

internal sealed partial class UnixPseudoTerminal(string shell, string[] arguments, string directory, int columns, int rows, IReadOnlyDictionary<string, string>? environment = null) : IPseudoTerminal
{
    private int master = -1;
    private int pid;
    private int running;
    private int disposed;
    private int exitCode;
    private static int resolverRegistered;

    public bool IsRunning => Volatile.Read(ref this.running) != 0;
    public event Action<byte[]>? Output;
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
        nint shellPointer = 0;
        nint directoryPointer = 0;
        nint term = 0;
        nint termValue = 0;
        nint color = 0;
        nint colorValue = 0;
        var extra = new List<nint>();
        try
        {
            shellPointer = Marshal.StringToCoTaskMemUTF8(shell);
            directoryPointer = Marshal.StringToCoTaskMemUTF8(directory);
            term = Marshal.StringToCoTaskMemUTF8("TERM");
            termValue = Marshal.StringToCoTaskMemUTF8("xterm-256color");
            color = Marshal.StringToCoTaskMemUTF8("COLORTERM");
            colorValue = Marshal.StringToCoTaskMemUTF8("truecolor");
            if (environment is not null)
            {
                foreach (var pair in environment)
                {
                    extra.Add(Marshal.StringToCoTaskMemUTF8(pair.Key));
                    extra.Add(Marshal.StringToCoTaskMemUTF8(pair.Value));
                }
            }
            pointers.Add(shellPointer);
            foreach (var argument in arguments) pointers.Add(Marshal.StringToCoTaskMemUTF8(argument));
            pointers.Add(0);
            argv = Marshal.AllocHGlobal(pointers.Count * sizeof(nint));
            for (var index = 0; index < pointers.Count; index++) ((nint*)argv)[index] = pointers[index];
            var size = new Native.Size((ushort)rows, (ushort)columns);
            this.pid = Native.ForkPty(out this.master, 0, 0, ref size);
            if (this.pid < 0) throw new Win32Exception(Marshal.GetLastPInvokeError());
            if (this.pid == 0)
            {
                Native.Chdir((byte*)directoryPointer);
                Native.SetEnv((byte*)term, (byte*)termValue, 1);
                Native.SetEnv((byte*)color, (byte*)colorValue, 1);
                for (var index = 0; index < extra.Count; index += 2) Native.SetEnv((byte*)extra[index], (byte*)extra[index + 1], 1);
                Native.ExecVp((byte*)shellPointer, (byte**)argv);
                Native.Exit(127);
            }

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
            if (argv != 0) Marshal.FreeHGlobal(argv);
            foreach (var pointer in pointers) if (pointer != 0 && pointer != shellPointer) Marshal.FreeCoTaskMem(pointer);
            if (shellPointer != 0) Marshal.FreeCoTaskMem(shellPointer);
            if (directoryPointer != 0) Marshal.FreeCoTaskMem(directoryPointer);
            if (term != 0) Marshal.FreeCoTaskMem(term);
            if (termValue != 0) Marshal.FreeCoTaskMem(termValue);
            if (color != 0) Marshal.FreeCoTaskMem(color);
            if (colorValue != 0) Marshal.FreeCoTaskMem(colorValue);
            foreach (var pointer in extra) Marshal.FreeCoTaskMem(pointer);
        }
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
        var data = new byte[4096];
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
                            this.Output?.Invoke(data[..(int)count]);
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
            this.Exited?.Invoke(this.exitCode);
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
        [LibraryImport("terminal_util", EntryPoint = "forkpty", SetLastError = true)] internal static partial int ForkPty(out int master, nint name, nint termios, ref Size size);
        [LibraryImport("terminal_libc", EntryPoint = "execvp", SetLastError = true)] internal static unsafe partial int ExecVp(byte* file, byte** argv);
        [LibraryImport("terminal_libc", EntryPoint = "chdir", SetLastError = true)] internal static unsafe partial int Chdir(byte* path);
        [LibraryImport("terminal_libc", EntryPoint = "setenv", SetLastError = true)] internal static unsafe partial int SetEnv(byte* name, byte* value, int overwrite);
        [LibraryImport("terminal_libc", EntryPoint = "read", SetLastError = true)] internal static unsafe partial nint Read(int descriptor, byte* data, nuint size);
        [LibraryImport("terminal_libc", EntryPoint = "write", SetLastError = true)] internal static unsafe partial nint Write(int descriptor, byte* data, nuint size);
        [LibraryImport("terminal_libc", EntryPoint = "ioctl", SetLastError = true)] internal static partial int Ioctl(int descriptor, nuint request, ref Size size);
        [LibraryImport("terminal_libc", EntryPoint = "poll", SetLastError = true)] internal static partial int PollFd(ref Poll poll, nuint count, int timeout);
        [LibraryImport("terminal_libc", EntryPoint = "waitpid", SetLastError = true)] internal static partial int WaitPid(int pid, out int status, int options);
        [LibraryImport("terminal_libc", EntryPoint = "kill", SetLastError = true)] internal static partial int Kill(int pid, int signal);
        [LibraryImport("terminal_libc", EntryPoint = "close", SetLastError = true)] internal static partial int Close(int descriptor);
        [LibraryImport("terminal_libc", EntryPoint = "_exit")] internal static partial void Exit(int code);
    }
}
