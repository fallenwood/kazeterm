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
        this.Buffer.Protocols.ClipboardProvider = this.clipboard;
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
    public bool ShellIntegration { get; set; } = true;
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
        var (launchArgs, launchEnv) = TerminalShellIntegration.PrepareLaunch(selected, args, this.environment, this.ShellIntegration);
        if (OperatingSystem.IsWindows()) this.terminal = new WindowsPseudoTerminal(selected, launchArgs, directory, this.Buffer.Columns, this.Buffer.Rows, launchEnv);
        else if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) this.terminal = new UnixPseudoTerminal(selected, launchArgs, directory, this.Buffer.Columns, this.Buffer.Rows, launchEnv);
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

    public void SendText(string text, bool control = false, bool shift = false, bool alt = false, TerminalKeyEventType eventType = TerminalKeyEventType.Press, bool super = false)
    {
        var encoded = TerminalKeyEncoder.EncodeText(text, control, shift, alt, this.Buffer.KittyKeyboardFlags, eventType, super);
        if (encoded is not null) this.WriteInput(encoded);
    }

    public void SendKey(TerminalKey key, bool control = false, bool shift = false, bool alt = false)
        => this.SendKey(key, control, shift, alt, TerminalKeyEventType.Press, false);

    public void SendKey(TerminalKey key, bool control, bool shift, bool alt, TerminalKeyEventType eventType, bool super = false)
    {
        if (eventType == TerminalKeyEventType.Press && key == TerminalKey.V && control && shift && !alt && !super)
        {
            this.Paste(this.clipboard?.Invoke());
            return;
        }

        var encoded = TerminalKeyEncoder.EncodeKey(
            key,
            control,
            shift,
            alt,
            this.Buffer.ApplicationCursor,
            this.Buffer.KittyKeyboardFlags,
            this.Buffer.ModifyOtherKeys,
            eventType,
            super);
        if (encoded is not null) this.WriteInput(encoded);
    }

    public void SetFocus(bool focused) => this.Buffer.ReportFocus(focused);

    public void SetTheme(bool dark) => this.Buffer.ReportTheme(dark);

    /// <summary>Moves the shell prompt cursor to the clicked viewport cell using Left/Right arrow keys when OSC 133 marks the active prompt input.</summary>
    public bool TryClickPromptCursor(int column, int row)
    {
        if (!this.Buffer.TryComputePromptClickDelta(column, row, out var delta)) return false;
        var key = delta < 0 ? TerminalKey.Left : TerminalKey.Right;
        var steps = Math.Min(Math.Abs(delta), 512);
        var encoded = TerminalKeyEncoder.EncodeKey(key, false, false, false, this.Buffer.ApplicationCursor, this.Buffer.KittyKeyboardFlags, this.Buffer.ModifyOtherKeys);
        if (string.IsNullOrEmpty(encoded)) return false;
        var sb = new StringBuilder(encoded.Length * steps);
        for (var i = 0; i < steps; i++) sb.Append(encoded);
        this.WriteInput(sb.ToString());
        return true;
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
