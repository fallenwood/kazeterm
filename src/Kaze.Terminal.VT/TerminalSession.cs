namespace Kaze.Terminal.VT;

using System.ComponentModel;
using System.Diagnostics;
using System.Text;

public sealed class TerminalSession : IDisposable
{
    private readonly object writeGate = new();
    private readonly Action<string>? report;
    private readonly Func<string?>? clipboard;
    private readonly IReadOnlyDictionary<string, string>? environment;
    private IPseudoTerminal? terminal;
    private string? workingDirectory;
    private string? checkedWorkingDirectory;
    private int exitCode;
    private int exited;
    private int disposed;
    private byte[] filteredOutput = [];

    public TerminalSession(string? workingDirectory = null, Action<string>? report = null, Func<string?>? clipboard = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        this.workingDirectory = workingDirectory;
        this.report = report;
        this.clipboard = clipboard;
        this.environment = environment;
        this.Buffer = new TerminalBuffer();
        this.Buffer.Response += this.Write;
        this.Buffer.Changed += () => this.Changed?.Invoke();
    }

    internal TerminalSession(IPseudoTerminal terminal, Func<string?>? clipboard = null) : this(clipboard: clipboard)
    {
        this.terminal = terminal;
        this.Connect();
        terminal.Start();
    }

    public TerminalBuffer Buffer { get; }
    public string Name { get; set; } = TerminalStrings.Terminal;
    public bool IsRunning => this.terminal?.IsRunning == true;
    public bool IsStarted => this.terminal is not null;
    public bool HasExited => Volatile.Read(ref this.exited) != 0;
    public int ExitCode => this.exitCode;
    public string? WorkingDirectory => this.workingDirectory;
    public string? Shell { get; private set; }
    public string[] Arguments { get; private set; } = [];
    public event Action? Changed;
    public event Action<byte[]>? Output;
    public event Action<int>? Exited;

    public void Start(string? shell = null, string[]? arguments = null)
    {
        if (this.terminal is not null) return;
        var selected = shell ?? DefaultShell();
        this.Shell = selected;
        this.Name = Path.GetFileNameWithoutExtension(selected);
        var directory = this.workingDirectory;
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) directory = Environment.CurrentDirectory;
        this.workingDirectory = directory;
        var args = arguments ?? DefaultArguments(selected);
        this.Arguments = args;
        if (OperatingSystem.IsWindows()) this.terminal = new WindowsPseudoTerminal(selected, args, directory, this.Buffer.Columns, this.Buffer.Rows, this.environment);
        else if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) this.terminal = new UnixPseudoTerminal(selected, args, directory, this.Buffer.Columns, this.Buffer.Rows, this.environment);
        else throw new PlatformNotSupportedException();
        this.Connect();
        this.terminal.Start();
    }

    private void Connect()
    {
        if (this.terminal is not { } terminal) return;
        terminal.Output += (data, count) =>
        {
            var bytes = data.AsSpan(0, count);
            if (this.terminal is WindowsPseudoTerminal windows)
            {
                if (this.filteredOutput.Length < count + WindowsPseudoTerminal.TeardownCapacity) this.filteredOutput = new byte[count + WindowsPseudoTerminal.TeardownCapacity];
                var filtered = windows.FilterOutput(bytes, this.filteredOutput);
                this.Buffer.Write(this.filteredOutput.AsSpan(0, filtered));
            }
            else this.Buffer.Write(bytes);
            var current = this.Buffer.Protocols.WorkingDirectory;
            if (current is { Length: > 0 } && !string.Equals(current, this.checkedWorkingDirectory, StringComparison.Ordinal))
            {
                this.checkedWorkingDirectory = current;
                if (Directory.Exists(current)) this.workingDirectory = current;
            }
            if (this.Output is { } output) output(bytes.ToArray());
        };
        terminal.Exited += code =>
        {
            this.exitCode = code;
            Volatile.Write(ref this.exited, 1);
            this.Exited?.Invoke(code);
            this.Changed?.Invoke();
        };
        terminal.Error += message =>
        {
            this.report?.Invoke(message);
            this.Changed?.Invoke();
        };
    }

    public void Write(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        this.WriteBytes(Encoding.UTF8.GetBytes(text));
    }

    private void WriteBytes(byte[] data)
    {
        lock (this.writeGate)
        {
            try
            {
                this.terminal?.Write(data);
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException or Win32Exception)
            {
                this.report?.Invoke(TerminalStrings.CannotWriteTerminal(exception.Message));
            }
        }
    }

    internal void WriteInput(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (this.Buffer.ScrollOffset > 0)
        {
            this.Buffer.ScrollTo(0);
            this.Changed?.Invoke();
        }
        this.Write(text);
    }

    public void Paste(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        this.WriteInput(this.Buffer.BracketedPaste ? "\u001b[200~" + text + "\u001b[201~" : text.Replace("\r\n", "\r").Replace('\n', '\r'));
    }

    public void Mouse(int column, int row, int button, bool release = false)
    {
        if (!this.Buffer.ApplicationMouse) return;
        if (column < 0 || row < 0) return;
        if (this.Buffer.MouseTracking == 9 && (release || button >= 32)) return;
        if (this.Buffer.SgrMouse) this.Write($"\u001b[<{button};{column + 1};{row + 1}{(release ? 'm' : 'M')}");
        else if (this.Buffer.UrxvtMouse) this.Write($"\u001b[{(release ? 3 : button)};{column + 1};{row + 1}M");
        else if (column < 223 && row < 223) this.WriteBytes([0x1b, (byte)'[', (byte)'M', (byte)(32 + (release ? 3 : button)), (byte)(33 + column), (byte)(33 + row)]);
    }

    public void SendKey(TerminalKey key, bool control = false, bool shift = false, bool alt = false)
    {
        if (control && !shift && !alt && key is >= TerminalKey.A and <= TerminalKey.Z)
        {
            this.WriteInput(((char)(key - TerminalKey.A + 1)).ToString());
            return;
        }

        if (key == TerminalKey.V && control && shift)
        {
            this.Paste(this.clipboard?.Invoke());
            return;
        }

        var prefix = this.Buffer.ApplicationCursor ? "\u001bO" : "\u001b[";
        var text = key switch
        {
            TerminalKey.Enter => "\r",
            TerminalKey.Tab => shift ? "\u001b[Z" : "\t",
            TerminalKey.Backspace => "\u007f",
            TerminalKey.Escape => "\u001b",
            TerminalKey.Up => prefix + "A",
            TerminalKey.Down => prefix + "B",
            TerminalKey.Right => prefix + "C",
            TerminalKey.Left => prefix + "D",
            TerminalKey.Home => prefix + "H",
            TerminalKey.End => prefix + "F",
            TerminalKey.Insert => "\u001b[2~",
            TerminalKey.Delete => "\u001b[3~",
            TerminalKey.PageUp => "\u001b[5~",
            TerminalKey.PageDown => "\u001b[6~",
            TerminalKey.F1 => "\u001bOP",
            TerminalKey.F2 => "\u001bOQ",
            TerminalKey.F3 => "\u001bOR",
            TerminalKey.F4 => "\u001bOS",
            TerminalKey.F5 => "\u001b[15~",
            TerminalKey.F6 => "\u001b[17~",
            TerminalKey.F7 => "\u001b[18~",
            TerminalKey.F8 => "\u001b[19~",
            TerminalKey.F9 => "\u001b[20~",
            TerminalKey.F10 => "\u001b[21~",
            TerminalKey.F11 => "\u001b[23~",
            TerminalKey.F12 => "\u001b[24~",
            _ => null
        };
        if (text is not null) this.WriteInput(alt ? "\u001b" + text : text);
    }

    public void Resize(int columns, int rows)
    {
        if (columns == this.Buffer.Columns && rows == this.Buffer.Rows) return;
        this.Buffer.Resize(columns, rows);
        this.terminal?.Resize(this.Buffer.Columns, this.Buffer.Rows);
        this.Changed?.Invoke();
    }

    public static string DefaultShell()
    {
        if (OperatingSystem.IsWindows())
        {
            var comspec = Environment.GetEnvironmentVariable("COMSPEC");
            var powershell = FindOnPath("pwsh.exe") ?? FindOnPath("powershell.exe");
            return powershell ?? (string.IsNullOrEmpty(comspec) ? "cmd.exe" : comspec);
        }

        return Environment.GetEnvironmentVariable("SHELL") is { Length: > 0 } shell ? shell : "/bin/sh";
    }

    private static string[] DefaultArguments(string shell)
        => OperatingSystem.IsWindows() && (Path.GetFileNameWithoutExtension(shell).Equals("pwsh", StringComparison.OrdinalIgnoreCase)
            || Path.GetFileNameWithoutExtension(shell).StartsWith("powershell", StringComparison.OrdinalIgnoreCase))
            ? ["-NoLogo"] : [];

    private static string? FindOnPath(string file)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        return path.Split(Path.PathSeparator).Select(directory => Path.Combine(directory, file)).FirstOrDefault(File.Exists);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) != 0) return;
        this.Buffer.Response -= this.Write;
        this.Buffer.Graphics.Dispose();
        this.terminal?.Dispose();
    }
}

public enum TerminalKey
{
    None, A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    Enter, Tab, Backspace, Escape, Up, Down, Right, Left, Home, End, Insert, Delete, PageUp, PageDown,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12
}

internal interface IPseudoTerminal : IDisposable
{
    bool IsRunning { get; }
    event Action<byte[], int>? Output;
    event Action<int>? Exited;
    event Action<string>? Error;
    void Start();
    void Write(byte[] data);
    void Resize(int columns, int rows);
}
