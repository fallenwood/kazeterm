namespace Kaze.Terminal.VT;

using System.Globalization;
using System.Text;

public enum TerminalProgramState { Idle, Working, Done, Blocked, Error }
public readonly record struct TerminalProgramStatus(string Id, TerminalProgramState State, int? Progress, string? Application, string? Title, string? Message);

public enum TerminalProgressState { None = 0, Normal = 1, Error = 2, Indeterminate = 3, Paused = 4 }
public readonly record struct TerminalProgress(TerminalProgressState State, int Value);
public readonly record struct TerminalNotification(string Title, string Body);
public readonly record struct TerminalColorPalette(TerminalColor Foreground, TerminalColor Background, TerminalColor Cursor, TerminalColor[]? Ansi = null, bool DarkTheme = true);

public sealed class TerminalProtocols
{
    private readonly Dictionary<string, TerminalProgramStatus> statuses = new(StringComparer.Ordinal);
    private readonly Dictionary<int, TerminalColor> paletteOverrides = [];
    private readonly object paletteGate = new();
    private int paletteVersion;
    public IReadOnlyDictionary<string, TerminalProgramStatus> Statuses => this.statuses;
    public IReadOnlyDictionary<int, TerminalColor> PaletteOverrides => this.paletteOverrides;
    internal int PaletteVersion => Volatile.Read(ref this.paletteVersion);
    public string? WorkingDirectory { get; private set; }
    public string? Clipboard { get; private set; }
    public string? Hyperlink { get; private set; }
    public bool Bell { get; private set; }
    public bool Prompt { get; private set; }
    public TerminalProgress Progress { get; private set; }
    public TerminalNotification? Notification { get; private set; }
    public TerminalColor? ForegroundColorOverride { get; private set; }
    public TerminalColor? BackgroundColorOverride { get; private set; }
    public TerminalColor? CursorColorOverride { get; private set; }
    public TerminalShellIntegrationState ShellIntegration { get; } = new();
    public Func<TerminalColorPalette>? PaletteProvider { get; set; }
    public Func<string?>? ClipboardProvider { get; set; }
    public event Action<string>? Response;

    public bool Handle(string command) => this.Handle(command, "\u001b\\", 0, 0);

    public bool Handle(string command, string terminator) => this.Handle(command, terminator, 0, 0);

    public bool Handle(string command, string terminator, long absoluteRow, int column)
    {
        var separator = command.IndexOf(';');
        if (separator < 0)
        {
            if (int.TryParse(command, out var bareCode))
                return this.HandleReset(bareCode);
            return false;
        }
        if (!int.TryParse(command.AsSpan(0, separator), out var code)) return false;
        var data = command[(separator + 1)..];
        switch (code)
        {
            case 4:
                return this.HandlePalette(data, terminator);
            case 7:
                if (Uri.TryCreate(data, UriKind.Absolute, out var uri) && uri.IsFile) this.WorkingDirectory = Uri.UnescapeDataString(uri.LocalPath);
                else if (data.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) this.WorkingDirectory = null;
                return true;
            case 8:
                var parts = data.Split(';', 2);
                if (parts.Length == 2) this.Hyperlink = parts[1].Length == 0 ? null : parts[1];
                return true;
            case 9:
                return this.HandleOsc9(data);
            case 10:
                return this.HandleDynamicColor(10, data, terminator);
            case 11:
                return this.HandleDynamicColor(11, data, terminator);
            case 12:
                return this.HandleDynamicColor(12, data, terminator);
            case 52:
                var value = data.Split(';', 2);
                if (value.Length == 2 && value[1] != "?")
                {
                    try { this.Clipboard = Encoding.UTF8.GetString(Convert.FromBase64String(value[1])); }
                    catch (FormatException) { return true; }
                }
                else if (value.Length == 2 && value[1] == "?")
                {
                    var text = this.ClipboardProvider?.Invoke();
                    if (text is not null)
                    {
                        var selection = value[0].Length > 0 ? value[0] : "c";
                        this.Response?.Invoke($"\u001b]52;{selection};{Convert.ToBase64String(Encoding.UTF8.GetBytes(text))}{terminator}");
                    }
                    else
                    {
                        this.Response?.Invoke("\u001b]52;c;?\u001b\\");
                    }
                }
                return true;
            case 104:
                this.ResetPalette(data);
                return true;
            case 110:
                this.ForegroundColorOverride = null;
                return true;
            case 111:
                this.BackgroundColorOverride = null;
                return true;
            case 112:
                this.CursorColorOverride = null;
                return true;
            case 133:
                this.Prompt = data.StartsWith('A');
                this.ShellIntegration.HandleOsc133(data, absoluteRow, column);
                return true;
            case 777:
                return this.HandleOsc777(data);
            case 7501:
                this.Status(data);
                return true;
            default: return false;
        }
    }

    internal bool TryGetPaletteOverride(int index, out TerminalColor color)
    {
        lock (this.paletteGate) return this.paletteOverrides.TryGetValue(index, out color);
    }

    public TerminalColor ResolvePaletteColor(int index)
    {
        if (this.TryGetPaletteOverride(index, out var overridden)) return overridden;
        var palette = this.PaletteProvider?.Invoke();
        if (palette is { Ansi: { } ansi } && index >= 0 && index < ansi.Length) return ansi[index];
        return TerminalColor.FromIndex(Math.Clamp(index, 0, 255));
    }

    public void ClearBell() => this.Bell = false;
    public void Ring() => this.Bell = true;
    public void ClearPrompt() => this.Prompt = false;
    public void ClearNotification() => this.Notification = null;

    public void Reset()
    {
        this.statuses.Clear();
        this.ResetPalette(string.Empty);
        this.Hyperlink = null;
        this.Prompt = false;
        this.Bell = false;
        this.Progress = default;
        this.Notification = null;
        this.ForegroundColorOverride = null;
        this.BackgroundColorOverride = null;
        this.CursorColorOverride = null;
        this.ShellIntegration.Reset();
    }

    private bool HandleReset(int code)
    {
        switch (code)
        {
            case 104: this.ResetPalette(string.Empty); return true;
            case 110: this.ForegroundColorOverride = null; return true;
            case 111: this.BackgroundColorOverride = null; return true;
            case 112: this.CursorColorOverride = null; return true;
            default: return false;
        }
    }

    private bool HandleOsc9(string data)
    {
        if (data.StartsWith("4;", StringComparison.Ordinal))
        {
            var rest = data[2..];
            var parts = rest.Split(';');
            if (parts.Length >= 1 && int.TryParse(parts[0], out var stateNum) && stateNum is >= 0 and <= 4)
            {
                var state = (TerminalProgressState)stateNum;
                var value = parts.Length >= 2 && int.TryParse(parts[1], out var parsed) ? Math.Clamp(parsed, 0, 100) : 0;
                this.Progress = state == TerminalProgressState.None ? default : new(state, value);
                return true;
            }
            return true;
        }
        if (data.Length > 0) this.Notification = new(string.Empty, data);
        return true;
    }

    private bool HandleOsc777(string data)
    {
        if (!data.StartsWith("notify;", StringComparison.OrdinalIgnoreCase)) return true;
        var rest = data[7..];
        var split = rest.IndexOf(';');
        if (split < 0) this.Notification = new(rest, string.Empty);
        else this.Notification = new(rest[..split], rest[(split + 1)..]);
        return true;
    }

    private bool HandlePalette(string data, string terminator)
    {
        var parts = data.Split(';');
        for (var index = 0; index + 1 < parts.Length; index += 2)
        {
            if (!int.TryParse(parts[index], out var colorIndex) || colorIndex is < 0 or > 255) continue;
            var spec = parts[index + 1];
            if (spec == "?")
            {
                var color = this.ResolvePaletteColor(colorIndex);
                this.Response?.Invoke($"\u001b]4;{colorIndex};{FormatX11Color(color)}{terminator}");
            }
            else if (TryParseX11Color(spec, out var parsed))
            {
                lock (this.paletteGate)
                {
                    if (!this.paletteOverrides.TryGetValue(colorIndex, out var previous) || previous != parsed)
                    {
                        this.paletteOverrides[colorIndex] = parsed;
                        Interlocked.Increment(ref this.paletteVersion);
                    }
                }
            }
        }
        return true;
    }

    private void ResetPalette(string data)
    {
        lock (this.paletteGate)
        {
            if (string.IsNullOrEmpty(data))
            {
                if (this.paletteOverrides.Count > 0) Interlocked.Increment(ref this.paletteVersion);
                this.paletteOverrides.Clear();
                return;
            }
            foreach (var part in data.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part, out var index) && this.paletteOverrides.Remove(index)) Interlocked.Increment(ref this.paletteVersion);
            }
        }
    }

    private bool HandleDynamicColor(int code, string data, string terminator)
    {
        var parts = data.Split(';');
        var currentCode = code;
        foreach (var part in parts)
        {
            if (currentCode > 12) break;
            if (part == "?")
            {
                var color = this.GetDynamicColor(currentCode);
                this.Response?.Invoke($"\u001b]{currentCode};{FormatX11Color(color)}{terminator}");
            }
            else if (TryParseX11Color(part, out var parsed))
            {
                this.SetDynamicColor(currentCode, parsed);
            }
            currentCode++;
        }
        return true;
    }

    private TerminalColor GetDynamicColor(int code)
    {
        var palette = this.PaletteProvider?.Invoke() ?? new TerminalColorPalette(new(229, 229, 229), new(24, 24, 28), new(229, 229, 229));
        return code switch
        {
            10 => this.ForegroundColorOverride ?? palette.Foreground,
            11 => this.BackgroundColorOverride ?? palette.Background,
            12 => this.CursorColorOverride ?? palette.Cursor,
            _ => palette.Foreground
        };
    }

    private void SetDynamicColor(int code, TerminalColor color)
    {
        switch (code)
        {
            case 10: this.ForegroundColorOverride = color; break;
            case 11: this.BackgroundColorOverride = color; break;
            case 12: this.CursorColorOverride = color; break;
        }
    }

    internal static string FormatX11Color(TerminalColor color)
        => $"rgb:{color.R:x2}{color.R:x2}/{color.G:x2}{color.G:x2}/{color.B:x2}{color.B:x2}";

    internal static bool TryParseX11Color(string spec, out TerminalColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(spec)) return false;
        spec = spec.Trim();
        if (spec.StartsWith("rgb:", StringComparison.OrdinalIgnoreCase))
        {
            var channels = spec[4..].Split('/');
            if (channels.Length != 3) return false;
            if (!TryParseChannel(channels[0], out var r) || !TryParseChannel(channels[1], out var g) || !TryParseChannel(channels[2], out var b))
                return false;
            color = new(r, g, b);
            return true;
        }
        if (spec.StartsWith('#'))
        {
            var hex = spec[1..];
            if (hex.Length == 6 && byte.TryParse(hex[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
                && byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
                && byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                color = new(r, g, b);
                return true;
            }
            if (hex.Length == 12 && ushort.TryParse(hex[0..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r16)
                && ushort.TryParse(hex[4..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g16)
                && ushort.TryParse(hex[8..12], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b16))
            {
                color = new((byte)(r16 >> 8), (byte)(g16 >> 8), (byte)(b16 >> 8));
                return true;
            }
            if (hex.Length == 3 && TryParseChannel(hex[0..1], out var r4) && TryParseChannel(hex[1..2], out var g4) && TryParseChannel(hex[2..3], out var b4))
            {
                color = new(r4, g4, b4);
                return true;
            }
        }
        return false;
    }

    private static bool TryParseChannel(string text, out byte value)
    {
        value = 0;
        if (text.Length is < 1 or > 4) return false;
        if (!uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed)) return false;
        value = text.Length switch
        {
            1 => (byte)(parsed * 0x11),
            2 => (byte)parsed,
            3 => (byte)(parsed >> 4),
            4 => (byte)(parsed >> 8),
            _ => 0
        };
        return true;
    }

    private void Status(string data)
    {
        if (data == "?") { this.Response?.Invoke("\u001b]7501;states=idle,working,done,blocked,error\u001b\\"); return; }
        if (data.Length == 0) return;
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in data.Split(':'))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2) fields[pair[0]] = pair[1];
        }
        var id = fields.GetValueOrDefault("id") ?? string.Empty;
        if (fields.GetValueOrDefault("state") == "clear")
        {
            if (id.Length == 0) this.statuses.Clear();
            else foreach (var key in this.statuses.Keys.Where(key => key == id || key.StartsWith(id + "/", StringComparison.Ordinal)).ToArray()) this.statuses.Remove(key);
            return;
        }
        var state = fields.GetValueOrDefault("state") switch
        {
            "idle" => TerminalProgramState.Idle, "working" => TerminalProgramState.Working, "done" => TerminalProgramState.Done,
            "blocked" => TerminalProgramState.Blocked, "error" => TerminalProgramState.Error, _ => (TerminalProgramState?)null
        };
        if (state is null) return;
        int? progress = int.TryParse(fields.GetValueOrDefault("progress"), out var parsed) ? Math.Clamp(parsed, 0, 100) : null;
        this.statuses[id] = new(id, state.Value, progress, fields.GetValueOrDefault("app"), Decode(fields.GetValueOrDefault("title")), Decode(fields.GetValueOrDefault("msg")));
        if (this.statuses.Count > 256) this.statuses.Remove(this.statuses.Keys.First());
    }

    private static string? Decode(string? value)
    {
        if (value is null) return null;
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(value)); }
        catch (FormatException) { return value; }
    }
}
