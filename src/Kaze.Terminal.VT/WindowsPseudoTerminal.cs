namespace Kaze.Terminal.VT;

using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal sealed partial class WindowsPseudoTerminal(string shell, string[] arguments, string directory, int columns, int rows, IReadOnlyDictionary<string, string>? environment = null) : IPseudoTerminal
{
    // ConPTY clears the screen during teardown; retain the final shell output in the host.
    private static readonly byte[] Teardown = "\u001b[?9001l\u001b[?1004l\u001b[2J\u001b[m\u001b[H"u8.ToArray();
    internal const int TeardownCapacity = 32;
    private static readonly Lazy<ConPtyApi> Api = new(ConPtyApi.Load);
    private SafeFileHandle? inputRead;
    private SafeFileHandle? inputWrite;
    private SafeFileHandle? outputRead;
    private SafeFileHandle? outputWrite;
    private NativeHandle? pseudo;
    private NativeHandle? process;
    private int running;
    private int disposed;
    private int exitCode;
    private readonly TaskCompletionSource readerDone = new();
    private int teardownLength;
    private bool teardownSeen;

    public bool IsRunning => Volatile.Read(ref this.running) != 0;
    public event Action<byte[], int>? Output;
    public event Action<int>? Exited;
    public event Action<string>? Error;

    public unsafe void Start()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        try
        {
            if (Native.CreatePipe(out var inputR, out var inputW, 0, 0) == 0) throw WinError();
            this.inputRead = new SafeFileHandle(inputR, true);
            this.inputWrite = new SafeFileHandle(inputW, true);
            if (Native.CreatePipe(out var outputR, out var outputW, 0, 0) == 0) throw WinError();
            this.outputRead = new SafeFileHandle(outputR, true);
            this.outputWrite = new SafeFileHandle(outputW, true);
            int result = Api.Value.Create(new Native.Size((short)columns, (short)rows), this.inputRead, this.outputWrite, 0, out var pseudoHandle);
            if (result < 0) throw new Win32Exception(result);
            this.pseudo = new NativeHandle(pseudoHandle, true, Api.Value.Close);
            nuint length = 0;
            Native.InitializeProcThreadAttributeList(0, 1, 0, ref length);
            var attributes = Marshal.AllocHGlobal((nint)length);
            try
            {
                if (Native.InitializeProcThreadAttributeList(attributes, 1, 0, ref length) == 0) throw WinError();
                var added = false;
                this.pseudo.DangerousAddRef(ref added);
                try
                {
                    nint pseudoPointer = this.pseudo.DangerousGetHandle();
                    if (Native.UpdateProcThreadAttribute(attributes, 0, 0x00020016, pseudoPointer, (nuint)sizeof(nint), 0, 0) == 0) throw WinError();
                    // Null standard handles with this flag let Windows create fresh console handles instead of inheriting the GUI parent's handles.
                    var info = new Native.Startup { Size = (uint)sizeof(Native.Startup), Attributes = attributes, Flags = 0x100 };
                    var command = Quote(shell) + arguments.Select(argument => " " + Quote(argument)).JoinToString("");
                    var commandBuffer = command.ToCharArray();
                    var mutable = new char[commandBuffer.Length + 1];
                    commandBuffer.CopyTo(mutable, 0);
                    var envBlock = BuildEnvironment(environment);
                    var envHandle = envBlock is null ? default : GCHandle.Alloc(envBlock, GCHandleType.Pinned);
                    fixed (char* commandPointer = mutable)
                    fixed (char* directoryPointer = directory)
                    {
                        try
                        {
                            var envPointer = envHandle.IsAllocated ? envHandle.AddrOfPinnedObject() : 0;
                            if (Native.CreateProcessW(null, commandPointer, 0, 0, 0, 0x00080000 | 0x00000400, envPointer, directoryPointer, ref info, out var processInfo) == 0) throw WinError();
                            this.process = new NativeHandle(processInfo.Process, false);
                            if (processInfo.Thread != 0) Native.CloseHandle(processInfo.Thread);
                        }
                        finally { if (envHandle.IsAllocated) envHandle.Free(); }
                    }
                }
                finally
                {
                    if (added) this.pseudo.DangerousRelease();
                }
            }
            finally
            {
                Native.DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(attributes);
            }

            this.outputWrite.Dispose();
            this.inputRead.Dispose();
            Volatile.Write(ref this.running, 1);
            new Thread(this.ReadLoop) { IsBackground = true, Name = "Kaze terminal reader" }.Start();
            new Thread(this.Monitor) { IsBackground = true, Name = "Kaze terminal process" }.Start();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            this.Error?.Invoke(exception.Message);
            this.Dispose();
        }
    }

    public unsafe void Write(byte[] data)
    {
        if (this.inputWrite is not { } handle || handle.IsClosed) return;
        fixed (byte* pointer = data)
        {
            var offset = 0;
            while (offset < data.Length)
            {
                if (Native.WriteFile(handle, pointer + offset, (uint)(data.Length - offset), out var written, 0) == 0)
                {
                    var error = WinError();
                    if (error.NativeErrorCode is 109 or 232) return;
                    throw error;
                }
                offset += (int)written;
            }
        }
    }

    public void Resize(int columns, int rows)
    {
        if (this.pseudo is { } handle && !handle.IsClosed)
        {
            var result = Api.Value.Resize(handle, new Native.Size((short)columns, (short)rows));
            if (result < 0) this.Error?.Invoke(new Win32Exception(result).Message);
        }
    }

    public byte[] FilterOutput(byte[] data)
    {
        var destination = new byte[data.Length + TeardownCapacity];
        var count = this.FilterOutput(data, destination);
        return destination[..count];
    }

    internal int FilterOutput(ReadOnlySpan<byte> data, Span<byte> destination)
    {
        if (this.teardownSeen) return 0;
        var count = 0;
        var index = 0;
        while (index < data.Length)
        {
            if (this.teardownLength == 0)
            {
                var remaining = data[index..];
                var esc = remaining.IndexOf(Teardown[0]);
                if (esc < 0)
                {
                    remaining.CopyTo(destination[count..]);
                    return count + remaining.Length;
                }
                if (esc > 0)
                {
                    remaining[..esc].CopyTo(destination[count..]);
                    count += esc;
                    index += esc;
                }
            }
            var value = data[index++];
            if (value == Teardown[this.teardownLength])
            {
                this.teardownLength++;
                if (this.teardownLength == Teardown.Length)
                {
                    this.teardownSeen = true;
                    break;
                }
            }
            else
            {
                if (this.teardownLength > 0)
                {
                    Teardown.AsSpan(0, this.teardownLength).CopyTo(destination[count..]);
                    count += this.teardownLength;
                    this.teardownLength = 0;
                }
                if (value == Teardown[0]) this.teardownLength = 1;
                else destination[count++] = value;
            }
        }
        return count;
    }

    private unsafe void ReadLoop()
    {
        var data = new byte[65536];
        try
        {
            while (Volatile.Read(ref this.disposed) == 0 && this.outputRead is { } handle)
            {
                fixed (byte* pointer = data)
                {
                    var success = Native.ReadFile(handle, pointer, (uint)data.Length, out var read, 0);
                    if (success == 0)
                    {
                        var error = WinError();
                        if (error.NativeErrorCode != 109 && Volatile.Read(ref this.disposed) == 0) this.Error?.Invoke(error.Message);
                        break;
                    }
                    if (read == 0) break;
                    this.Output?.Invoke(data, (int)read);
                }
            }
        }
        catch (Exception exception) when (exception is ObjectDisposedException or Win32Exception or IOException)
        {
            if (Volatile.Read(ref this.disposed) == 0) this.Error?.Invoke(exception.Message);
        }
        finally
        {
            this.readerDone.TrySetResult();
        }
    }

    private void Monitor()
    {
        if (this.process is not { } process) return;
        if (Native.WaitForSingleObject(process, uint.MaxValue) == uint.MaxValue)
        {
            if (Volatile.Read(ref this.disposed) == 0) this.Error?.Invoke(WinError().Message);
            return;
        }
        if (Volatile.Read(ref this.disposed) != 0) return;
        if (Native.GetExitCodeProcess(process, out var code) != 0) this.exitCode = (int)code;
        this.readerDone.Task.Wait(TimeSpan.FromMilliseconds(500));
        if (Volatile.Read(ref this.disposed) != 0) return;
        this.pseudo?.Dispose();
        Volatile.Write(ref this.running, 0);
        this.Exited?.Invoke(this.exitCode);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) != 0) return;
        if (this.process is { } process && !process.IsClosed) Native.TerminateProcess(process, 1);
        this.pseudo?.Dispose();
        this.inputRead?.Dispose();
        this.inputWrite?.Dispose();
        this.outputRead?.Dispose();
        this.outputWrite?.Dispose();
        this.process?.Dispose();
    }

    private static Win32Exception WinError() => new(Marshal.GetLastPInvokeError());

    internal static char[] BuildEnvironment(IReadOnlyDictionary<string, string>? overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && entry.Value is string value) values[key] = value;
        }
        values.TryAdd("TERM", TerminalTerminfo.FallbackTermName);
        values.TryAdd("COLORTERM", TerminalTerminfo.ColorTerm);
        values.TryAdd("TERM_PROGRAM", TerminalTerminfo.TermProgram);
        if (overrides is not null)
        {
            foreach (var item in overrides) values[item.Key] = item.Value;
        }
        return values.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase).Select(item => item.Key + "=" + item.Value + "\0").JoinToString("").ToCharArray().Append('\0').ToArray();
    }

    private static string Quote(string value)
    {
        if (value.Length > 0 && !value.Any(character => char.IsWhiteSpace(character) || character == '"')) return value;
        var result = new System.Text.StringBuilder("\"");
        var slashes = 0;
        foreach (var character in value)
        {
            if (character == '\\') { slashes++; continue; }
            if (character == '"') result.Append('\\', slashes * 2 + 1);
            else result.Append('\\', slashes);
            result.Append(character);
            slashes = 0;
        }

        return result.Append('\\', slashes * 2).Append('"').ToString();
    }

    private sealed class NativeHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private readonly bool pseudo;
        private readonly Action<nint> close;
        public NativeHandle(nint handle, bool pseudo, Action<nint>? close = null) : base(true)
        {
            this.handle = handle;
            this.pseudo = pseudo;
            this.close = close ?? Native.ClosePseudoConsole;
        }

        protected override bool ReleaseHandle()
        {
            if (this.pseudo) { this.close(this.handle); return true; }
            return Native.CloseHandle(this.handle) != 0;
        }

        private NativeHandle() : this(0, false) { }
    }

    private sealed class ConPtyApi
    {
        private readonly CreateDelegate? create;
        private readonly ResizeDelegate? resize;
        private readonly CloseDelegate? close;

        private ConPtyApi(nint library)
        {
            if (library == 0) return;
            this.create = Marshal.GetDelegateForFunctionPointer<CreateDelegate>(NativeLibrary.GetExport(library, "ConptyCreatePseudoConsole"));
            this.resize = Marshal.GetDelegateForFunctionPointer<ResizeDelegate>(NativeLibrary.GetExport(library, "ConptyResizePseudoConsole"));
            this.close = Marshal.GetDelegateForFunctionPointer<CloseDelegate>(NativeLibrary.GetExport(library, "ConptyClosePseudoConsole"));
        }

        public static ConPtyApi Load()
        {
            var architecture = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "x64",
                Architecture.Arm64 => "arm64",
                Architecture.X86 => "x86",
                _ => null
            };
            if (architecture is null) return new(0);
            var directory = AppContext.BaseDirectory;
            var runtime = Path.Combine(directory, "runtimes", "win-" + architecture, "native", "conpty.dll");
            var local = Path.Combine(directory, "conpty.dll");
            // The bundled host forwards Kitty APCs that the inbox ConPTY may discard.
            if (NativeLibrary.TryLoad(runtime, out var library) || NativeLibrary.TryLoad(local, out library)) return new(library);
            return new(0);
        }

        public int Create(Native.Size size, SafeHandle input, SafeHandle output, uint flags, out nint handle)
        {
            if (this.create is null) return Native.CreatePseudoConsole(size, input, output, flags, out handle);
            var inputAdded = false;
            var outputAdded = false;
            input.DangerousAddRef(ref inputAdded);
            output.DangerousAddRef(ref outputAdded);
            try { return this.create(size, input.DangerousGetHandle(), output.DangerousGetHandle(), flags, out handle); }
            finally
            {
                if (outputAdded) output.DangerousRelease();
                if (inputAdded) input.DangerousRelease();
            }
        }

        public int Resize(SafeHandle handle, Native.Size size)
        {
            if (this.resize is null) return Native.ResizePseudoConsole(handle, size);
            var added = false;
            handle.DangerousAddRef(ref added);
            try { return this.resize(handle.DangerousGetHandle(), size); }
            finally { if (added) handle.DangerousRelease(); }
        }

        public void Close(nint handle)
        {
            if (this.close is not null) this.close(handle);
            else Native.ClosePseudoConsole(handle);
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CreateDelegate(Native.Size size, nint input, nint output, uint flags, out nint handle);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int ResizeDelegate(nint handle, Native.Size size);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void CloseDelegate(nint handle);
    }

    private static partial class Native
    {
        [StructLayout(LayoutKind.Sequential)] internal readonly record struct Size(short X, short Y);
        [StructLayout(LayoutKind.Sequential)] internal struct Startup
        {
            public uint Size; public nint Reserved; public nint Desktop; public nint Title;
            public int X, Y, Width, Height, XCount, YCount, Fill, Flags;
            public short ShowWindow, Reserved2; public nint Reserved3, Input, Output, Error, Attributes;
        }
        [StructLayout(LayoutKind.Sequential)] internal struct ProcessInformation { public nint Process, Thread; public uint ProcessId, ThreadId; }

        [LibraryImport("kernel32.dll", SetLastError = true)] internal static partial int CreatePipe(out nint read, out nint write, nint security, uint size);
        [LibraryImport("kernel32.dll")] internal static partial int CreatePseudoConsole(Size size, SafeHandle input, SafeHandle output, uint flags, out nint handle);
        [LibraryImport("kernel32.dll")] internal static partial int ResizePseudoConsole(SafeHandle handle, Size size);
        [LibraryImport("kernel32.dll")] internal static partial void ClosePseudoConsole(nint handle);
        [LibraryImport("kernel32.dll", SetLastError = true)] internal static partial int CloseHandle(nint handle);
        [LibraryImport("kernel32.dll", SetLastError = true)] internal static partial int InitializeProcThreadAttributeList(nint list, int count, uint flags, ref nuint size);
        [LibraryImport("kernel32.dll", SetLastError = true)] internal static partial int UpdateProcThreadAttribute(nint list, uint flags, nuint attribute, nint value, nuint size, nint previous, nint returnSize);
        [LibraryImport("kernel32.dll")] internal static partial void DeleteProcThreadAttributeList(nint list);
        [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true)]
        internal static unsafe partial int CreateProcessW(char* application, char* command, nint processSecurity, nint threadSecurity, int inherit, uint flags, nint environment, char* directory, ref Startup startup, out ProcessInformation process);
        [LibraryImport("kernel32.dll", SetLastError = true)] internal static unsafe partial int ReadFile(SafeHandle handle, byte* data, uint size, out uint read, nint overlapped);
        [LibraryImport("kernel32.dll", SetLastError = true)] internal static unsafe partial int WriteFile(SafeHandle handle, byte* data, uint size, out uint written, nint overlapped);
        [LibraryImport("kernel32.dll", SetLastError = true)] internal static partial int GetExitCodeProcess(SafeHandle handle, out uint code);
        [LibraryImport("kernel32.dll", SetLastError = true)] internal static partial uint WaitForSingleObject(SafeHandle handle, uint milliseconds);
        [LibraryImport("kernel32.dll", SetLastError = true)] internal static partial int TerminateProcess(SafeHandle handle, uint code);
    }
}
