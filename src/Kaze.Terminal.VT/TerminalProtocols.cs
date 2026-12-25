namespace Kaze.Terminal.VT;

using System.Text;

public enum TerminalProgramState { Idle, Working, Done, Blocked, Error }
public readonly record struct TerminalProgramStatus(string Id, TerminalProgramState State, int? Progress, string? Application, string? Title, string? Message);

public sealed class TerminalProtocols
{
    private readonly Dictionary<string, TerminalProgramStatus> statuses = new(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, TerminalProgramStatus> Statuses => this.statuses;
    public string? WorkingDirectory { get; private set; }
    public string? Clipboard { get; private set; }
    public string? Hyperlink { get; private set; }
    public bool Bell { get; private set; }
    public bool Prompt { get; private set; }
    public event Action<string>? Response;

    public bool Handle(string command)
    {
        var separator = command.IndexOf(';');
        if (separator < 0) return false;
        if (!int.TryParse(command.AsSpan(0, separator), out var code)) return false;
        var data = command[(separator + 1)..];
        switch (code)
        {
            case 7:
                if (Uri.TryCreate(data, UriKind.Absolute, out var uri) && uri.IsFile) this.WorkingDirectory = Uri.UnescapeDataString(uri.LocalPath);
                else if (data.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) this.WorkingDirectory = null;
                return true;
            case 8:
                var parts = data.Split(';', 2);
                if (parts.Length == 2) this.Hyperlink = parts[1].Length == 0 ? null : parts[1];
                return true;
            case 52:
                var value = data.Split(';', 2);
                if (value.Length == 2 && value[1] != "?")
                {
                    try { this.Clipboard = Encoding.UTF8.GetString(Convert.FromBase64String(value[1])); }
                    catch (FormatException) { return true; }
                }
                else if (value.Length == 2 && value[1] == "?") this.Response?.Invoke("\u001b]52;c;?\u001b\\");
                return true;
            case 133:
                this.Prompt = data.StartsWith('A');
                return true;
            case 7501:
                this.Status(data);
                return true;
            default: return false;
        }
    }

    public void ClearBell() => this.Bell = false;
    public void Ring() => this.Bell = true;
    public void ClearPrompt() => this.Prompt = false;
    public void Reset() { this.statuses.Clear(); this.Hyperlink = null; this.Prompt = false; this.Bell = false; }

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
