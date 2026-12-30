namespace Kaze.Terminal.VT;

using System.Text.RegularExpressions;

public sealed class TerminalKeyBindings
{
    public static IReadOnlyDictionary<string, string> Defaults { get; } = new Dictionary<string, string>
    {
        [TerminalIds.NewTab] = "Ctrl+Shift+T", [TerminalIds.ClosePane] = "Ctrl+Shift+W", [TerminalIds.SplitRight] = "Ctrl+Shift+D", [TerminalIds.SplitDown] = "Ctrl+Shift+E",
        [TerminalIds.Search] = "Ctrl+Shift+F", [TerminalIds.Copy] = "Ctrl+Shift+C", [TerminalIds.Paste] = "Ctrl+Shift+V", [TerminalIds.ToggleTabBar] = "Ctrl+Shift+B",
        [TerminalIds.SwapPanes] = "Ctrl+Shift+X", [TerminalIds.NewWindow] = "Ctrl+Shift+N", [TerminalIds.Settings] = "Ctrl+,", [TerminalIds.Fullscreen] = "F11",
        [TerminalIds.NextPane] = "Ctrl+Shift+]", [TerminalIds.PreviousPane] = "Ctrl+Shift+[", [TerminalIds.NextTab] = "Ctrl+Tab", [TerminalIds.PreviousTab] = "Ctrl+Shift+Tab",
        [TerminalIds.FocusLeft] = "Alt+Left", [TerminalIds.FocusRight] = "Alt+Right", [TerminalIds.FocusUp] = "Alt+Up", [TerminalIds.FocusDown] = "Alt+Down",
        [TerminalIds.RenameTab] = "F2", [TerminalIds.NextMatch] = "F3", [TerminalIds.PreviousMatch] = "Shift+F3",
        [TerminalIds.PreviousPrompt] = "Ctrl+Shift+Up", [TerminalIds.NextPrompt] = "Ctrl+Shift+Down", [TerminalIds.CopyLastOutput] = "Ctrl+Shift+O",
        [TerminalIds.Hints] = "Ctrl+Shift+U", [TerminalIds.ZoomPane] = "Ctrl+Shift+Z", [TerminalIds.EqualizePanes] = "Ctrl+Shift+=",
        [TerminalIds.ResizePaneLeft] = "Ctrl+Alt+Left", [TerminalIds.ResizePaneRight] = "Ctrl+Alt+Right",
        [TerminalIds.ResizePaneUp] = "Ctrl+Alt+Up", [TerminalIds.ResizePaneDown] = "Ctrl+Alt+Down",
        [TerminalIds.CommandPalette] = "Ctrl+Shift+P",
        [TerminalIds.IncreaseFont] = "Ctrl+=", [TerminalIds.DecreaseFont] = "Ctrl+-", [TerminalIds.ResetFont] = "Ctrl+0"
    };

    public static string Key(string key, bool control, bool shift, bool alt, bool super = false)
    {
        if (key.StartsWith("Number", StringComparison.Ordinal)) key = key[6..];
        if (key is "Equal") key = "=";
        if (key is "Minus") key = "-";
        if (key is "Comma") key = ",";
        if (key is "RightBracket") key = "]";
        if (key is "LeftBracket") key = "[";
        if (key is "KeypadAdd") key = "=";
        if (key is "KeypadSubtract") key = "-";
        if (key is "KeypadEnter") key = "Enter";
        return (control ? "Ctrl+" : "") + (shift ? "Shift+" : "") + (alt ? "Alt+" : "") + (super ? "Super+" : "") + key;
    }

    public static string? Normalize(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split('+');
        var key = parts[^1];
        if (key.Length == 0 && parts.Length > 1 && parts[^2].Length == 0) key = "+";
        if (key.Length == 0) return null;
        var mods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in parts[..(key == "+" ? ^2 : ^1)])
        {
            if (part.Equals("Control", StringComparison.OrdinalIgnoreCase) || part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) mods.Add("Ctrl");
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase)) mods.Add("Shift");
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase) || part.Equals("Option", StringComparison.OrdinalIgnoreCase) || part.Equals("Opt", StringComparison.OrdinalIgnoreCase)) mods.Add("Alt");
            else if (part.Equals("Super", StringComparison.OrdinalIgnoreCase) || part.Equals("Cmd", StringComparison.OrdinalIgnoreCase) || part.Equals("Command", StringComparison.OrdinalIgnoreCase) || part.Equals("Meta", StringComparison.OrdinalIgnoreCase) || part.Equals("Win", StringComparison.OrdinalIgnoreCase)) mods.Add("Super");
            else return null;
        }
        key = key.ToLowerInvariant() switch { "pageup" => "PageUp", "pagedown" => "PageDown", "escape" => "Escape", "enter" => "Enter", "tab" => "Tab", "space" => "Space", "backspace" => "Backspace", "left" => "Left", "right" => "Right", "up" => "Up", "down" => "Down", "home" => "Home", "end" => "End", "delete" => "Delete", "insert" => "Insert", "plus" => "+", "minus" => "-", "equal" => "=", "comma" => ",", "period" => ".", "grave" or "graveaccent" or "`" => "`", _ => key.Length == 1 ? key.ToUpperInvariant() : Regex.IsMatch(key, "^F([1-9]|1[0-9]|2[0-4])$", RegexOptions.IgnoreCase) ? key.ToUpperInvariant() : null };
        if (key is null) return null;
        return (mods.Contains("Ctrl") ? "Ctrl+" : "") + (mods.Contains("Shift") ? "Shift+" : "") + (mods.Contains("Alt") ? "Alt+" : "") + (mods.Contains("Super") ? "Super+" : "") + key;
    }

    public static string? Resolve(IReadOnlyDictionary<string, string> configured, string key)
    {
        var normalized = Normalize(key);
        if (normalized is null) return null;
        foreach (var entry in configured) if (entry.Value.Length > 0 && Normalize(entry.Value) == normalized) return entry.Key;
        foreach (var entry in Defaults) if (!configured.ContainsKey(entry.Key) && entry.Value == normalized) return entry.Key;
        return null;
    }

    public static bool TrySet(Dictionary<string, string> configured, string action, string value, out string? error)
    {
        error = null;
        if (!Defaults.ContainsKey(action)) { error = TerminalStrings.UnknownAction; return false; }
        var normalized = Normalize(value);
        if (value.Length > 0 && normalized is null) { error = TerminalStrings.InvalidShortcut; return false; }
        foreach (var entry in configured) if (entry.Key != action && entry.Value.Length > 0 && Normalize(entry.Value) == normalized) { error = TerminalStrings.ShortcutAssigned(TerminalStrings.Label(entry.Key)); return false; }
        foreach (var entry in Defaults) if (entry.Key != action && !configured.ContainsKey(entry.Key) && entry.Value == normalized) { error = TerminalStrings.ShortcutAssigned(TerminalStrings.Label(entry.Key)); return false; }
        configured[action] = normalized ?? "";
        return true;
    }
}
