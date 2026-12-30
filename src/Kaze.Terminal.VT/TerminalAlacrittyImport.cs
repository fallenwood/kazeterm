namespace Kaze.Terminal.VT;

using System.Globalization;
using System.Text.RegularExpressions;

public static class TerminalAlacrittyImport
{
    public static string? DefaultPath()
    {
        var root = OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) : Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        var path = Path.Combine(root, "alacritty", "alacritty.toml");
        return File.Exists(path) ? path : null;
    }

    public static Dictionary<string, string> Parse(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var section = "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] == '[' && line.EndsWith(']')) { section = line[1..^1].Trim(); continue; }
            var match = Regex.Match(line, "^([A-Za-z0-9_.-]+)\\s*=\\s*(.*)$");
            if (!match.Success) continue;
            var key = section.Length == 0 ? match.Groups[1].Value : section + "." + match.Groups[1].Value;
            var value = match.Groups[2].Value.Trim();
            if (value.Length == 0) continue;
            if (value[0] == '"')
            {
                var end = Regex.Match(value, "^\"((?:\\\\.|[^\"\\\\])*)\"");
                if (end.Success) value = Regex.Replace(end.Groups[1].Value, @"\\([\\\""])", "$1");
                else continue;
            }
            else if (value[0] == '\'')
            {
                var end = value.IndexOf('\'', 1);
                if (end < 0) continue;
                value = value[1..end];
            }
            else value = value.Split('#')[0].Trim();
            result[key] = value;
        }
        return result;
    }

    public static TerminalConfiguration Import(string path, TerminalConfiguration current)
    {
        var values = Parse(File.ReadAllText(path));
        string? Get(string key) => values.GetValueOrDefault(key);
        if (Get("font.normal.family") is { } family) current.FontFamily = family;
        if (float.TryParse(Get("font.size"), NumberStyles.Float, CultureInfo.InvariantCulture, out var size)) current.FontSize = size;
        if (int.TryParse(Get("scrolling.history"), out var history)) current.Scrollback = history;
        if (Get("cursor.style.shape") is { } shape) current.Cursor = shape;
        if (Get("cursor.style.blinking") is { } blinking) current.BlinkingCursor = blinking is "Always" or "On";
        if (float.TryParse(Get("window.opacity"), NumberStyles.Float, CultureInfo.InvariantCulture, out var opacity) && float.IsFinite(opacity)) current.BackgroundOpacity = opacity;
        if (bool.TryParse(Get("window.blur"), out var blur)) current.BackgroundBlur = blur;
        if (bool.TryParse(Get("selection.save_to_clipboard"), out var copy)) current.CopyOnSelect = copy;
        if (bool.TryParse(Get("mouse.hide_when_typing"), out var hide)) current.HideMouseWhenTyping = hide;
        if ((Get("general.working_directory") ?? Get("working_directory")) is { } directory) current.WorkingDirectory = directory;
        foreach (var value in values.Where(value => value.Key.StartsWith("env.", StringComparison.OrdinalIgnoreCase))) current.Environment[value.Key[4..]] = value.Value;
        foreach (var value in values.Where(value => value.Key.StartsWith("colors.", StringComparison.OrdinalIgnoreCase)))
        {
            var key = value.Key[7..];
            if (key.StartsWith("primary.", StringComparison.OrdinalIgnoreCase) || key.StartsWith("cursor.", StringComparison.OrdinalIgnoreCase) || key.StartsWith("normal.", StringComparison.OrdinalIgnoreCase) || key.StartsWith("bright.", StringComparison.OrdinalIgnoreCase)) current.Colors[key] = value.Value;
        }
        var shell = Get("terminal.shell.program") ?? Get("shell.program") ?? Get("terminal.shell") ?? Get("shell");
        var inlineArgs = (string?)null;
        if (shell?.StartsWith('{') == true)
        {
            var inline = shell;
            var program = Regex.Match(inline, "program\\s*=\\s*(?:\"([^\"]+)\"|'([^']+)')");
            shell = program.Groups[1].Success ? program.Groups[1].Value : program.Groups[2].Value;
            inlineArgs = Regex.Match(inline, @"args\s*=\s*(\[[^\]]*\])").Groups[1].Value;
        }
        if (shell is not null && !shell.StartsWith('{'))
        {
            var args = inlineArgs ?? Get("terminal.shell.args") ?? Get("shell.args");
            var profile = current.Profiles.FirstOrDefault(value => value.Name == "Alacritty") ?? new TerminalProfile { Name = "Alacritty" };
            profile.Shell = shell;
            if (args is not null) profile.Arguments = Regex.Matches(args, "\"((?:\\\\.|[^\"\\\\])*)\"|'([^']*)'").Select(value => value.Groups[1].Success ? Regex.Replace(value.Groups[1].Value, @"\\([\\\""])", "$1") : value.Groups[2].Value).ToList();
            if (!current.Profiles.Contains(profile)) current.Profiles.Add(profile);
        }
        current.Normalize();
        return current;
    }
}
