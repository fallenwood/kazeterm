namespace Kaze.Terminal.VT;

using System.Collections;
using System.Globalization;
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Syntax;

internal static class TerminalKazeConfiguration
{
    private const string Version = "20261031.2";
    private const string LegacySection = "silky";
    private static readonly string[] SectionFields =
    [
        "ui_font_family", "ui_font_size", "tab_bar_visible", "transitions", "bell", "ui_style", "scrollback_mode",
        "remote_control", "remote_name", "update_url", "colors", "keybindings"
    ];

    private static readonly (string Action, string Kaze)[] KeyActions =
    [
        (TerminalIds.NewTab, "new_tab"), (TerminalIds.ClosePane, "close_pane"), (TerminalIds.SplitRight, "split_vertical"), (TerminalIds.SplitDown, "split_horizontal"),
        (TerminalIds.Search, "toggle_search"), (TerminalIds.Copy, "copy"), (TerminalIds.Paste, "paste"), (TerminalIds.ToggleTabBar, "toggle_tab_bar"),
        (TerminalIds.SwapPanes, "swap_split_panes"), (TerminalIds.NewWindow, "new_window"), (TerminalIds.Fullscreen, "toggle_fullscreen"),
        (TerminalIds.NextPane, "focus_next_pane"), (TerminalIds.PreviousPane, "focus_previous_pane"), (TerminalIds.NextTab, "next_tab"), (TerminalIds.PreviousTab, "previous_tab"),
        (TerminalIds.FocusLeft, "focus_pane_left"), (TerminalIds.FocusRight, "focus_pane_right"), (TerminalIds.FocusUp, "focus_pane_up"), (TerminalIds.FocusDown, "focus_pane_down"),
        (TerminalIds.PreviousPrompt, "jump_to_previous_prompt"), (TerminalIds.NextPrompt, "jump_to_next_prompt"), (TerminalIds.CopyLastOutput, "copy_last_output"),
        (TerminalIds.Hints, "toggle_hints"), (TerminalIds.ZoomPane, "toggle_split_zoom"), (TerminalIds.EqualizePanes, "equalize_splits"),
        (TerminalIds.ResizePaneLeft, "resize_split_left"), (TerminalIds.ResizePaneRight, "resize_split_right"), (TerminalIds.ResizePaneUp, "resize_split_up"), (TerminalIds.ResizePaneDown, "resize_split_down"),
        (TerminalIds.CommandPalette, "toggle_command_palette"),
        (TerminalIds.IncreaseFont, "zoom_in"), (TerminalIds.DecreaseFont, "zoom_out"), (TerminalIds.ResetFont, "zoom_reset")
    ];

    public static TerminalConfiguration Load(string path)
    {
        var config = new TerminalConfiguration();
        config.UseKazeConfiguration();
        var (effective, _) = ReadEffective(path);
        Apply(config, effective);
        return config;
    }

    internal static (TomlTable Effective, HashSet<string> Files) ReadEffective(string path)
    {
        path = Path.GetFullPath(path);
        var files = new HashSet<string>(PathComparer) { path };
        var root = File.Exists(path) ? Read(path) : new TomlTable();
        var visited = new HashSet<string>(PathComparer) { path };
        var effective = MergeImports(root, path, visited, files);
        return (effective, files);
    }

    internal static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static HashSet<string> DiscoverFiles(string path)
    {
        path = Path.GetFullPath(path);
        var files = new HashSet<string>(PathComparer) { path };
        var visited = new HashSet<string>(PathComparer);
        void Visit(string current)
        {
            if (!visited.Add(current) || !File.Exists(current)) return;
            try
            {
                var root = Read(current);
                foreach (var import in Array(root, "imports"))
                {
                    if (import.Length == 0) continue;
                    var full = ImportPath(current, import);
                    files.Add(full);
                    Visit(full);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
        Visit(path);
        return files;
    }

    private static void Apply(TerminalConfiguration config, TomlTable effective)
    {
        if (String(effective, "colors", "theme") is { } theme)
        {
            config.ThemeMode = String(effective, "colors", "theme_mode");
            config.Theme = TerminalThemeIds.FromShared(theme, config.ThemeMode);
        }
        config.FontFamily = String(effective, "font", "family") is { Length: > 0 } family ? family : TerminalConfiguration.DefaultFontFamily;
        config.BoldFontFamily = String(effective, "font", "bold_family") is { Length: > 0 } boldFamily ? boldFamily : null;
        config.ItalicFontFamily = String(effective, "font", "italic_family") is { Length: > 0 } italicFamily ? italicFamily : null;
        config.BoldItalicFontFamily = String(effective, "font", "bold_italic_family") is { Length: > 0 } boldItalicFamily ? boldItalicFamily : null;
        config.FallbackFontFamilies = Array(effective, "font", "fallback");
        if (Get(effective, "font", "codepoint_map") is TomlTable cpMap)
        {
            config.FontCodepointMap = [];
            foreach (var entry in cpMap)
            {
                if (!TerminalFontCodepointRange.TryParseRange(entry.Key, out var cpStart, out var cpEnd)) continue;
                if (entry.Value is string cpFamily && !string.IsNullOrWhiteSpace(cpFamily))
                {
                    config.FontCodepointMap.Add(new TerminalFontCodepointRange(cpStart, cpEnd, cpFamily.Trim()));
                }
                else if (entry.Value is TomlTable cpTable && String(cpTable, "family") is { Length: > 0 } tblFamily)
                {
                    var scale = Number(cpTable, 1f, "scale");
                    config.FontCodepointMap.Add(new TerminalFontCodepointRange(cpStart, cpEnd, tblFamily.Trim(), float.IsFinite(scale) ? Math.Clamp(scale, 0.5f, 2f) : 1f));
                }
            }
        }
        config.FontFeatures = Array(effective, "font", "features");
        config.FontLigatures = Boolean(effective, config.FontLigatures, "font", "ligatures");
        config.CustomBoxDrawing = Boolean(effective, config.CustomBoxDrawing, "font", "custom_box_drawing");
        config.LineHeight = Number(effective, config.LineHeight, "font", "line_height");
        config.CellWidthScale = Number(effective, config.CellWidthScale, "font", "cell_width");
        config.BaselineOffset = Number(effective, config.BaselineOffset, "font", "baseline");
        config.MinimumContrast = Number(effective, config.MinimumContrast, "colors", "minimum_contrast");
        config.BoldAsBright = Boolean(effective, config.BoldAsBright, "colors", "bold_as_bright");
        config.FontSize = Number(effective, config.FontSize, "font", "size");
        config.UiFontFamily = String(effective, "kaze", "ui_font_family") is { Length: > 0 } uiFamily ? uiFamily : null;
        if (Get(effective, "kaze", "ui_font_size") is { } uiSize)
        {
            if (uiSize is not (long or double or float) || !float.IsFinite(Number(effective, config.UiFontSize, "kaze", "ui_font_size")))
            {
                throw new IOException("Invalid kaze.ui_font_size: expected a finite number.");
            }
            config.UiFontSize = Number(effective, config.UiFontSize, "kaze", "ui_font_size");
        }
        config.Width = (int)Number(effective, config.Width, "window", "width");
        config.Height = (int)Number(effective, config.Height, "window", "height");
        config.RestoreWorkspace = Boolean(effective, config.RestoreWorkspace, "window", "restore_workspace");
        config.KeyDebug = Boolean(effective, config.KeyDebug, "window", "key_debug_mode");
        if (Get(effective, "appearance", "background_opacity") is { } opacity)
        {
            if (opacity is not (long or double or float))
            {
                throw new IOException("Invalid appearance.background_opacity: expected a finite number between 0 and 1.");
            }
            var value = Number(effective, config.BackgroundOpacity, "appearance", "background_opacity");
            if (!float.IsFinite(value) || value < 0 || value > 1)
            {
                throw new IOException("Invalid appearance.background_opacity: expected a finite number between 0 and 1.");
            }
            config.BackgroundOpacity = value;
        }
        config.BackgroundBlur = Boolean(effective, config.BackgroundBlur, "appearance", "background_blur");
        config.BackgroundImage = String(effective, "appearance", "background_image");
        config.BackgroundImageOpacity = Number(effective, config.BackgroundImageOpacity, "appearance", "background_image_opacity");
        config.BackgroundImageFit = String(effective, "appearance", "background_image_fit") ?? config.BackgroundImageFit;
        config.CustomShader = String(effective, "appearance", "custom_shader");
        config.ShellIntegration = Boolean(effective, config.ShellIntegration, "terminal", "shell_integration");
        if (String(effective, "selection", "semantic_escape_chars") is { } escapeChars)
            config.SemanticEscapeChars = escapeChars;
        if (String(effective, "hints", "alphabet") is { Length: > 0 } hintAlpha)
            config.HintAlphabet = hintAlpha;
        if (Get(effective, "hints", "rules") is IEnumerable hintRules && hintRules is not string)
        {
            config.HintRules = [];
            foreach (var item in hintRules.OfType<TomlTable>())
            {
                if (String(item, "pattern") is not { Length: > 0 } pattern) continue;
                config.HintRules.Add(new TerminalHintRule(
                    String(item, "name") ?? "custom",
                    pattern,
                    String(item, "action") ?? "open",
                    String(item, "prefix")));
            }
        }
        config.VerticalTabs = Boolean(effective, config.VerticalTabs, "tab", "vertical");
        config.CloseOnLastTab = Boolean(effective, config.CloseOnLastTab, "tab", "close_on_last");
        config.Scrollback = Get(effective, "terminal", "scrollback_lines") switch
        {
            long value => (int)Math.Clamp(value, int.MinValue, int.MaxValue),
            double value => (int)Math.Clamp(value, int.MinValue, int.MaxValue),
            float value => (int)Math.Clamp(value, int.MinValue, int.MaxValue),
            _ => config.Scrollback
        };
        config.CopyOnSelect = Boolean(effective, config.CopyOnSelect, "terminal", "copy_on_select");
        config.FocusOnHover = Boolean(effective, config.FocusOnHover, "terminal", "focus_terminal_on_hover");
        config.HideMouseWhenTyping = Boolean(effective, Boolean(effective, config.HideMouseWhenTyping, "mouse", "hide_when_typing"), "terminal", "hide_mouse_when_typing");
        config.ShowMinimap = Boolean(effective, config.ShowMinimap, "terminal", "minimap_enabled");
        config.WorkingDirectory = String(effective, "terminal", "working_directory");
        config.DefaultProfile = String(effective, "terminal", "default_profile");
        config.Cursor = String(effective, "cursor", "shape") ?? config.Cursor;
        config.BlinkingCursor = Boolean(effective, config.BlinkingCursor, "cursor", "blink");
        config.Notifications = Boolean(effective, config.Notifications, "notification", "enabled");
        config.TabBarVisible = Boolean(effective, config.TabBarVisible, "kaze", "tab_bar_visible");
        config.Transitions = Boolean(effective, config.Transitions, "kaze", "transitions");
        config.Bell = Boolean(effective, config.Bell, "kaze", "bell");
        config.VisualBell = Boolean(effective, config.VisualBell, "kaze", "visual_bell");
        config.VisualBellDurationMs = (int)Number(effective, config.VisualBellDurationMs, "kaze", "visual_bell_duration_ms");
        if (Get(effective, "kaze", "ui_style") is { } uiStyle)
        {
            if (uiStyle is not string styleName || !TerminalUiStyles.TryParse(styleName, out var style))
                throw new IOException("Invalid kaze.ui_style: expected 'default' or 'winui3'.");
            config.UiStyle = style;
        }
        if (Get(effective, "kaze", "scrollback_mode") is { } scrollbackMode)
        {
            if (scrollbackMode is not string name || !TerminalScrollbackModes.TryParse(name, out var mode))
            {
                throw new IOException("Invalid kaze.scrollback_mode: expected 'ring' or 'page'.");
            }
            config.ScrollbackMode = mode;
        }
        config.RemoteControl = Boolean(effective, config.RemoteControl, "kaze", "remote_control");
        config.RemoteName = String(effective, "kaze", "remote_name");
        config.AutoUpdate = String(effective, "auto_update", "check") is "always" or "once_a_day";
        config.UpdateUrl = String(effective, "kaze", "update_url");
        config.Environment = Strings(effective, "terminal", "env");
        config.Colors = Strings(effective, "kaze", "colors");
        config.KeyBindings = Strings(effective, "kaze", "keybindings");
        var bindings = Table(effective, "keybindings");
        if (bindings is not null)
        {
            foreach (var (action, kaze) in KeyActions)
            {
                var matching = Bindings(bindings).Where(binding => binding.Action == kaze).Select(binding => binding.Key).ToList();
                if (matching.Count > 0)
                {
                    var preferred = matching.FirstOrDefault(key => FromKey(key) == TerminalKeyBindings.Defaults[action]) ?? matching.Last();
                    if (FromKey(preferred) is { } key) config.KeyBindings[action] = key;
                }
                else if (Bindings(bindings).Any(binding => binding.Action == "noop" && FromKey(binding.Key) is { } key &&
                    (key == TerminalKeyBindings.Defaults[action] || KazeDefault(action) is { } native && key == FromKey(native))))
                    config.KeyBindings[action] = "";
            }
        }
        if (Get(effective, "profiles") is IEnumerable profiles && profiles is not string)
        {
            config.Profiles = [];
            foreach (var item in profiles.OfType<TomlTable>())
            {
                if (String(item, "name") is not { } name || String(item, "shell") is not { } shell) continue;
                config.Profiles.Add(new TerminalProfile
                {
                    Name = name, Shell = shell, Arguments = Array(item, "args"), WorkingDirectory = String(item, "working_directory"), Environment = Strings(item, "env")
                });
            }
        }
        else config.Profiles = TerminalConfiguration.DetectedProfiles();
        config.Normalize();
    }

    public static Dictionary<string, object?> Snapshot(TerminalConfiguration config)
    {
        var (theme, mode) = TerminalThemeIds.ToShared(config.Theme, config.ThemeMode);
        return new(StringComparer.Ordinal)
        {
            ["colors.theme"] = theme, ["colors.theme_mode"] = mode, ["colors.minimum_contrast"] = config.MinimumContrast, ["colors.bold_as_bright"] = config.BoldAsBright,
            ["font.family"] = config.FontFamily, ["font.size"] = config.FontSize,
            ["font.bold_family"] = config.BoldFontFamily, ["font.italic_family"] = config.ItalicFontFamily, ["font.bold_italic_family"] = config.BoldItalicFontFamily,
            ["font.fallback"] = config.FallbackFontFamilies.ToArray(), ["font.features"] = config.FontFeatures.ToArray(),
            ["font.ligatures"] = config.FontLigatures, ["font.custom_box_drawing"] = config.CustomBoxDrawing,
            ["font.line_height"] = config.LineHeight, ["font.cell_width"] = config.CellWidthScale, ["font.baseline"] = config.BaselineOffset,
            ["kaze.ui_font_family"] = config.UiFontFamily, ["kaze.ui_font_size"] = config.UiFontSize,
            ["window.width"] = config.Width, ["window.height"] = config.Height, ["window.restore_workspace"] = config.RestoreWorkspace, ["window.key_debug_mode"] = config.KeyDebug,
            ["appearance.background_opacity"] = config.BackgroundOpacity, ["appearance.background_blur"] = config.BackgroundBlur,
            ["appearance.background_image"] = config.BackgroundImage, ["appearance.background_image_opacity"] = config.BackgroundImageOpacity,
            ["appearance.background_image_fit"] = config.BackgroundImageFit, ["appearance.custom_shader"] = config.CustomShader,
            ["tab.vertical"] = config.VerticalTabs, ["tab.close_on_last"] = config.CloseOnLastTab, ["terminal.scrollback_lines"] = config.Scrollback,
            ["terminal.copy_on_select"] = config.CopyOnSelect, ["terminal.focus_terminal_on_hover"] = config.FocusOnHover, ["terminal.hide_mouse_when_typing"] = config.HideMouseWhenTyping, ["terminal.minimap_enabled"] = config.ShowMinimap,
            ["terminal.shell_integration"] = config.ShellIntegration,
            ["selection.semantic_escape_chars"] = config.SemanticEscapeChars,
            ["hints.alphabet"] = config.HintAlphabet,
            ["terminal.working_directory"] = config.WorkingDirectory, ["terminal.default_profile"] = config.DefaultProfile, ["terminal.env"] = Copy(config.Environment),
            ["cursor.shape"] = config.Cursor, ["cursor.blink"] = config.BlinkingCursor, ["notification.enabled"] = config.Notifications,
            ["kaze.tab_bar_visible"] = config.TabBarVisible, ["kaze.transitions"] = config.Transitions, ["kaze.bell"] = config.Bell, ["kaze.visual_bell"] = config.VisualBell, ["kaze.visual_bell_duration_ms"] = config.VisualBellDurationMs, ["kaze.remote_control"] = config.RemoteControl,
            ["kaze.remote_name"] = config.RemoteName, ["kaze.update_url"] = config.UpdateUrl, ["kaze.colors"] = Copy(config.Colors),
            ["kaze.ui_style"] = TerminalUiStyles.Name(config.UiStyle),
            ["kaze.scrollback_mode"] = TerminalScrollbackModes.Name(config.ScrollbackMode),
            ["auto_update.check"] = config.AutoUpdate, ["keybindings"] = Copy(config.KeyBindings),
            ["profiles"] = config.Profiles.Select(profile => new ProfileValue(profile.Name, profile.Shell, profile.Arguments.ToArray(), profile.WorkingDirectory, Copy(profile.Environment))).ToList()
        };
    }

    public static string? Save(string path, TerminalConfiguration config, Dictionary<string, object?>? previous, Dictionary<string, object?>? snapshot = null, bool migrate = true)
    {
        var exists = File.Exists(path);
        var root = exists ? Read(path) : new TomlTable();
        var current = snapshot ?? Snapshot(config);
        var changed = migrate && MigrateAliases(root);
        if (!exists)
        {
            root["version"] = Version;
            root["imports"] = new TomlArray();
            changed = true;
        }
        foreach (var (key, setting) in current)
        {
            var value = setting;
            var themeEdited = previous is not null && !Equal(previous.GetValueOrDefault("colors.theme"), current["colors.theme"]);
            if (previous is not null && Equal(previous.GetValueOrDefault(key), value) &&
                !(key == "colors.theme_mode" && themeEdited && String(root, "colors", "theme_mode") is null)) continue;
            if (key == "keybindings")
            {
                if (UpdateKeyBindings(root, (Dictionary<string, string>)value!, previous?.GetValueOrDefault(key) as Dictionary<string, string>)) changed = true;
                continue;
            }
            if (key == "profiles")
            {
                if (UpdateProfiles(root, (List<ProfileValue>)value!, previous?.GetValueOrDefault(key) as List<ProfileValue>)) changed = true;
                continue;
            }
            if (key == "auto_update.check")
            {
                var existing = String(root, "auto_update", "check");
                if (value is true && existing is "always" or "once_a_day") continue;
                if (value is false && existing is "never") continue;
                value = value is true ? "always" : "never";
            }
            if (key is "terminal.env" or "kaze.colors")
            {
                if (UpdateStrings(root, key, (Dictionary<string, string>)value!, previous?.GetValueOrDefault(key) as Dictionary<string, string>)) changed = true;
                continue;
            }
            if (key is "font.fallback" or "font.features")
            {
                var items = (string[])value!;
                if (items.Length == 0 && !exists) continue;
                if (Set(root, key, items.Length == 0 ? null : TomlValues(items))) changed = true;
                continue;
            }
            if (key == "font.family" && value is null) value = "";
            if (key == "kaze.ui_font_family" && value is null) value = "";
            if (key == "colors.theme_mode" && value is null && exists) continue;
            if (key == "colors.theme_mode" && value is null) value = "dark";
            if (key is "appearance.background_opacity" or "appearance.background_image_opacity" or "font.line_height" or "font.cell_width" or "font.baseline" or "colors.minimum_contrast" && value is float floatVal)
                value = double.Parse(floatVal.ToString("G", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            if (key is "font.size" or "kaze.ui_font_size" or "window.width" or "window.height" && value is not null) value = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            if (Set(root, key, value)) changed = true;
        }
        if (!changed) return null;
        var content = Serialize(root, path);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temporary, content);
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return content;
    }

    internal static TomlTable Read(string path)
    {
        try { return Toml.ToModel(File.ReadAllText(path), path); }
        catch (TomlException exception) { throw new IOException($"Invalid TOML configuration '{path}': {exception.Message}", exception); }
    }

    private static string Serialize(TomlTable root, string path)
    {
        try { return Toml.FromModel(root); }
        catch (TomlException exception) { throw new IOException($"Could not write TOML configuration '{path}': {exception.Message}", exception); }
    }

    private static TomlTable MergeImports(TomlTable root, string path, HashSet<string> visited, HashSet<string> files)
    {
        var merged = Canonical(root);
        Exception? failure = null;
        foreach (var import in Array(root, "imports"))
        {
            if (import.Length == 0) continue;
            var full = ImportPath(path, import);
            files.Add(full);
            if (!visited.Add(full)) continue;
            if (!File.Exists(full)) continue;
            try { Merge(merged, MergeImports(Read(full), full, visited, files)); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { failure ??= exception; }
        }
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return merged;
    }

    private static string ImportPath(string path, string import)
    {
        var expanded = import == "~" ? System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile)
            : import.StartsWith("~/", StringComparison.Ordinal) || import.StartsWith("~\\", StringComparison.Ordinal)
                ? Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), import[2..]) : import;
        return Path.GetFullPath(expanded, Path.GetDirectoryName(path)!);
    }

    private static TomlTable Clone(TomlTable table)
    {
        var clone = new TomlTable(table.Kind == ObjectKind.InlineTable);
        foreach (var (key, value) in table)
        {
            clone[key] = value is TomlTable child ? Clone(child) : value;
            CopyMetadata(table, clone, key);
        }
        return clone;
    }

    private static void Merge(TomlTable target, TomlTable source, bool root = true)
    {
        foreach (var (key, value) in source)
        {
            if (root && key is "imports" or "version") continue;
            if (root && key == "keybindings" && target.TryGetValue(key, out var existing) && existing is TomlTable targetBindings && value is TomlTable sourceBindings)
            {
                var entries = Bindings(targetBindings).ToDictionary(binding => binding.Key, binding => binding.Action, StringComparer.Ordinal);
                foreach (var binding in Bindings(sourceBindings)) entries[binding.Key] = binding.Action;
                foreach (var binding in targetBindings.Keys.ToArray()) targetBindings.Remove(binding);
                foreach (var (binding, action) in entries) targetBindings[binding] = action;
            }
            else if (target.TryGetValue(key, out var previous) && previous is TomlTable table && value is TomlTable overlay) Merge(table, overlay, false);
            else
            {
                target[key] = value;
                CopyMetadata(source, target, key, overwrite: true);
            }
        }
    }

    private static void CopyMetadata(TomlTable source, TomlTable target, string key, string? destination = null, bool overwrite = false)
    {
        if (source.PropertiesMetadata is { } metadata && metadata.TryGetProperty(key, out var property))
        {
            destination ??= key;
            target.PropertiesMetadata ??= new TomlPropertiesMetadata();
            if (overwrite || !target.PropertiesMetadata.ContainsProperty(destination)) target.PropertiesMetadata.SetProperty(destination, property);
        }
    }

    private static TomlTable Canonical(TomlTable root)
    {
        var result = Clone(root);
        if (result.TryGetValue(LegacySection, out var old) && old is TomlTable legacy)
        {
            if (result.TryGetValue("kaze", out var current) && current is TomlTable canonical)
            {
                var merged = Clone(legacy);
                Merge(merged, canonical, false);
                result["kaze"] = merged;
            }
            else if (!result.ContainsKey("kaze")) result["kaze"] = Clone(legacy);
            result.Remove(LegacySection);
        }
        return result;
    }

    private static bool MigrateAliases(TomlTable root)
    {
        if (Table(root, LegacySection) is not { } legacy) return false;
        var changed = false;
        foreach (var key in SectionFields)
        {
            if (!legacy.TryGetValue(key, out var value)) continue;
            var canonical = Table(root, "kaze");
            if (canonical is null)
            {
                canonical = new TomlTable();
                root["kaze"] = canonical;
            }
            if (canonical.TryGetValue(key, out var current) && current is TomlTable table && value is TomlTable overlay)
            {
                var merged = Clone(overlay);
                Merge(merged, table, false);
                canonical[key] = merged;
                CopyMetadata(legacy, canonical, key);
            }
            else if (!canonical.ContainsKey(key))
            {
                canonical[key] = value;
                CopyMetadata(legacy, canonical, key);
            }
            legacy.Remove(key);
            changed = true;
        }
        if (legacy.Count == 0)
        {
            if (root.ContainsKey("kaze")) CopyMetadata(root, root, LegacySection, "kaze");
            root.Remove(LegacySection);
            changed = true;
        }
        return changed;
    }

    private static object? Get(TomlTable root, params string[] path)
    {
        object? value = root;
        foreach (var key in path)
        {
            if (value is not TomlTable table || !table.TryGetValue(key, out value)) return null;
        }
        return value;
    }

    private static TomlTable? Table(TomlTable root, params string[] path) => Get(root, path) as TomlTable;

    private static string? String(TomlTable root, params string[] path) => Get(root, path) as string;

    private static bool Boolean(TomlTable root, bool fallback, params string[] path) => Get(root, path) is bool value ? value : fallback;

    private static float Number(TomlTable root, float fallback, params string[] path) => Get(root, path) switch
    {
        long value => value, double value => (float)value, float value => value, _ => fallback
    };

    private static List<string> Array(TomlTable root, params string[] path) => Get(root, path) is IEnumerable values && values is not string ? values.OfType<string>().ToList() : [];

    private static Dictionary<string, string> Strings(TomlTable root, params string[] path)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Table(root, path) is { } table)
            foreach (var (key, value) in table) if (value is string text) result[key] = text;
        return result;
    }

    private static bool Set(TomlTable root, string path, object? value)
    {
        return Set(root, path.Split('.'), value);
    }

    private static bool Set(TomlTable root, string[] parts, object? value)
    {
        var parent = root;
        foreach (var part in parts[..^1])
        {
            if (parent.TryGetValue(part, out var child) && child is TomlTable table) parent = table;
            else if (value is null) return false;
            else { table = new TomlTable(); parent[part] = table; parent = table; }
        }
        var key = parts[^1];
        if (value is null) return parent.Remove(key);
        if (parent.TryGetValue(key, out var old) && Equal(old, value)) return false;
        parent[key] = value;
        return true;
    }

    private static bool UpdateStrings(TomlTable root, string path, Dictionary<string, string> current, Dictionary<string, string>? previous)
    {
        var changed = false;
        var keys = current.Keys.Concat(previous is null ? System.Array.Empty<string>() : (IEnumerable<string>)previous.Keys).Distinct(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            if (previous is not null && previous.TryGetValue(key, out var old) && current.TryGetValue(key, out var value) && old == value) continue;
            if (previous is not null && !previous.ContainsKey(key) && !current.ContainsKey(key)) continue;
            changed |= Set(root, [.. path.Split('.'), key], current.GetValueOrDefault(key));
        }
        return changed;
    }

    private static bool UpdateProfiles(TomlTable root, List<ProfileValue> current, List<ProfileValue>? previous)
    {
        var old = Get(root, "profiles");
        if (old is TomlTableArray tables)
        {
            var changed = false;
            for (var index = 0; index < Math.Min(tables.Count, current.Count); index++)
            {
                var table = tables[index];
                var profile = current[index];
                changed |= SetProfile(table, profile, previous?.ElementAtOrDefault(index));
            }
            while (tables.Count > current.Count) { tables.RemoveAt(tables.Count - 1); changed = true; }
            foreach (var profile in current.Skip(tables.Count))
            {
                var table = new TomlTable();
                SetProfile(table, profile, null);
                tables.Add(table);
                changed = true;
            }
            return changed;
        }
        if (old is TomlArray inline)
        {
            var changed = false;
            for (var index = 0; index < Math.Min(inline.Count, current.Count); index++)
            {
                if (inline[index] is TomlTable table) changed |= SetProfile(table, current[index], previous?.ElementAtOrDefault(index));
                else { var replacement = new TomlTable(true); SetProfile(replacement, current[index], null); inline[index] = replacement; changed = true; }
            }
            while (inline.Count > current.Count) { inline.RemoveAt(inline.Count - 1); changed = true; }
            foreach (var profile in current.Skip(inline.Count))
            {
                var table = new TomlTable(true);
                SetProfile(table, profile, null);
                inline.Add(table);
                changed = true;
            }
            return changed;
        }
        if (old is null && current.Count == 0) return false;
        var created = new TomlTableArray();
        foreach (var profile in current) { var table = new TomlTable(); SetProfile(table, profile, null); created.Add(table); }
        root["profiles"] = created;
        return true;
    }

    private static bool SetProfile(TomlTable table, ProfileValue profile, ProfileValue? previous)
    {
        var changed = false;
        if (previous is null || previous.Name != profile.Name) changed |= Set(table, "name", profile.Name);
        if (previous is null || previous.Shell != profile.Shell) changed |= Set(table, "shell", profile.Shell);
        var args = Array(table, "args");
        if ((previous is null || !previous.Arguments.AsSpan().SequenceEqual(profile.Arguments)) && (!args.SequenceEqual(profile.Arguments) || !table.ContainsKey("args"))) { table["args"] = TomlValues(profile.Arguments); changed = true; }
        if (previous is null || previous.WorkingDirectory != profile.WorkingDirectory) changed |= Set(table, "working_directory", profile.WorkingDirectory);
        var old = Strings(table, "env");
        if (previous is null || !Equal(previous.Environment, profile.Environment)) changed |= UpdateStrings(table, "env", profile.Environment, previous?.Environment ?? old);
        return changed;
    }

    private static TomlArray TomlValues(IEnumerable<string> values)
    {
        var array = new TomlArray();
        foreach (var value in values) array.Add(value);
        return array;
    }

    private static IEnumerable<(string Key, string Action)> Bindings(TomlTable table)
    {
        var actions = KeyActions.Select(entry => entry.Kaze).Concat(["noop", "quit", "toggle_hidden_panes", "select_tab_1", "select_tab_2", "select_tab_3", "select_tab_4", "select_tab_5", "select_tab_6", "select_tab_7", "select_tab_8", "select_last_tab",
            "new_tab_profile_1", "new_tab_profile_2", "new_tab_profile_3", "new_tab_profile_4", "new_tab_profile_5", "new_tab_profile_6", "new_tab_profile_7", "new_tab_profile_8", "new_tab_profile_9"]).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, value) in table)
        {
            if (value is string action && actions.Contains(action)) yield return (key, action);
            else if (actions.Contains(key))
            {
                if (value is string binding) yield return (binding, key);
                else if (value is IEnumerable list && value is not string)
                    foreach (var item in list)
                        if (item is string text) yield return (text, key);
            }
        }
    }

    private static bool UpdateKeyBindings(TomlTable root, Dictionary<string, string> current, Dictionary<string, string>? previous)
    {
        var changed = false;
        var raw = Table(root, "keybindings");
        var entries = raw is null ? [] : Bindings(raw).ToList();
        foreach (var (action, kaze) in KeyActions)
        {
            if (previous is not null && previous.GetValueOrDefault(action) == current.GetValueOrDefault(action)) continue;
            var old = previous?.GetValueOrDefault(action);
            var value = current.GetValueOrDefault(action);
            var oldKey = old?.Length > 0 ? ToKey(old) : null;
            var key = value?.Length > 0 ? ToKey(value) : null;
            if (oldKey is null && old == "" && value is null) oldKey = KazeDefault(action);
            if (oldKey is null && previous is null && key is not null) oldKey = null;
            if (raw is not null && raw.ContainsKey(kaze))
            {
                NormalizeBinding(raw, kaze);
                entries = Bindings(raw).ToList();
            }
            raw ??= new TomlTable();
            if (oldKey is not null)
            {
                var exact = entries.FirstOrDefault(entry => entry.Action == kaze && EqualKey(entry.Key, oldKey)).Key;
                if (exact is not null && raw.TryGetValue(exact, out var actionValue) && actionValue is string && (string)actionValue == kaze)
                { raw.Remove(exact); changed = true; }
                if (old == "" && value is null && raw.TryGetValue(oldKey, out var disabled) && disabled is "noop")
                { raw.Remove(oldKey); changed = true; }
            }
            if (key is not null)
            {
                if (raw.TryGetValue(key, out var assigned) && assigned is string assignedAction && assignedAction == kaze) continue;
                raw.Remove(key);
                raw[key] = kaze; changed = true;
            }
            else if (value == "")
            {
                foreach (var entry in entries.Where(entry => entry.Action == kaze && raw.TryGetValue(entry.Key, out var assigned) && assigned is string text && text == kaze).ToList())
                { raw.Remove(entry.Key); changed = true; }
                var disabled = KazeDefault(action);
                if (disabled is not null) { raw[disabled] = "noop"; changed = true; }
            }
            if (changed) root["keybindings"] = raw;
        }
        foreach (var (action, value) in current)
        {
            if (KeyActions.Any(entry => entry.Action == action)) continue;
            if (previous?.GetValueOrDefault(action) == value) continue;
            changed |= Set(root, ["kaze", "keybindings", action], value);
        }
        if (previous is not null)
            foreach (var action in previous.Keys.Except(current.Keys))
                if (!KeyActions.Any(entry => entry.Action == action)) changed |= Set(root, ["kaze", "keybindings", action], null);
        return changed;
    }

    private static void NormalizeBinding(TomlTable raw, string action)
    {
        if (!raw.TryGetValue(action, out var value)) return;
        raw.Remove(action);
        if (value is string binding) raw[binding] = action;
        else if (value is IEnumerable bindings && value is not string)
            foreach (var key in bindings.OfType<string>()) raw[key] = action;
    }

    private static string? KazeDefault(string action) => action switch
    {
        TerminalIds.SplitRight => "alt-shift-equal", TerminalIds.SplitDown => "alt-shift-minus",
        TerminalIds.Copy when OperatingSystem.IsMacOS() => "cmd-c",
        TerminalIds.Paste when OperatingSystem.IsMacOS() => "cmd-v",
        TerminalIds.NewTab when OperatingSystem.IsMacOS() => "cmd-t",
        TerminalIds.NewWindow when OperatingSystem.IsMacOS() => "cmd-n",
        TerminalIds.ClosePane when OperatingSystem.IsMacOS() => "cmd-w",
        TerminalIds.Search when OperatingSystem.IsMacOS() => "cmd-f",
        TerminalIds.NextPane when OperatingSystem.IsMacOS() => "cmd-]",
        TerminalIds.PreviousPane when OperatingSystem.IsMacOS() => "cmd-[",
        TerminalIds.Fullscreen when OperatingSystem.IsMacOS() => "cmd-ctrl-f",
        _ => TerminalKeyBindings.Defaults.TryGetValue(action, out var value) ? ToKey(value) : null
    };

    private static string? FromKey(string key)
    {
        var modifiers = new List<string>();
        while (true)
        {
            if (key.StartsWith("ctrl-", StringComparison.Ordinal) || key.StartsWith("control-", StringComparison.Ordinal))
            { modifiers.Add("Ctrl"); key = key[(key.IndexOf('-') + 1)..]; }
            else if (key.StartsWith("shift-", StringComparison.Ordinal)) { modifiers.Add("Shift"); key = key[6..]; }
            else if (key.StartsWith("alt-", StringComparison.Ordinal) || key.StartsWith("opt-", StringComparison.Ordinal) || key.StartsWith("option-", StringComparison.Ordinal))
            { modifiers.Add("Alt"); key = key[(key.IndexOf('-') + 1)..]; }
            else if (key.StartsWith("cmd-", StringComparison.Ordinal) || key.StartsWith("super-", StringComparison.Ordinal) || key.StartsWith("command-", StringComparison.Ordinal) || key.StartsWith("meta-", StringComparison.Ordinal))
            { modifiers.Add("Super"); key = key[(key.IndexOf('-') + 1)..]; }
            else break;
        }
        if (key.Contains('-') && key != "-") return null;
        var name = key;
        name = name switch { "minus" => "-", "plus" => "+", "equal" or "equals" => "=", "comma" => ",", "period" or "dot" => ".", "lbracket" or "leftbracket" => "[", "rbracket" or "rightbracket" => "]", "space" => "Space", _ => name };
        return TerminalKeyBindings.Normalize(string.Join("+", modifiers.Append(name)));
    }

    private static string? ToKey(string? value)
    {
        if (value is null) return null;
        var parts = value.Split('+');
        var name = parts[^1];
        if (name.Length == 0 && parts.Length > 1) name = "+";
        var modifiers = parts.Take(name == "+" ? parts.Length - 2 : parts.Length - 1).Select(part => part.ToLowerInvariant());
        name = name switch { " " => "space", _ => name.ToLowerInvariant() };
        return string.Join("-", modifiers.Append(name));
    }

    private static bool EqualKey(string first, string second) => FromKey(first) is { } a && FromKey(second) is { } b && a == b;

    private static Dictionary<string, string> Copy(Dictionary<string, string> source) => new(source, StringComparer.Ordinal);

    internal static bool Equal(object? left, object? right)
    {
        if (left is Dictionary<string, string> first && right is Dictionary<string, string> second)
            return first.Count == second.Count && first.All(entry => second.TryGetValue(entry.Key, out var value) && value == entry.Value);
        if (left is string[] firstArray && right is string[] secondArray) return firstArray.AsSpan().SequenceEqual(secondArray);
        if (left is ProfileValue firstProfile && right is ProfileValue secondProfile) return firstProfile.Name == secondProfile.Name && firstProfile.Shell == secondProfile.Shell &&
            firstProfile.Arguments.AsSpan().SequenceEqual(secondProfile.Arguments) && firstProfile.WorkingDirectory == secondProfile.WorkingDirectory && Equal(firstProfile.Environment, secondProfile.Environment);
        if (left is List<ProfileValue> before && right is List<ProfileValue> after)
            return before.Count == after.Count && before.Zip(after).All(pair => pair.First.Name == pair.Second.Name && pair.First.Shell == pair.Second.Shell &&
                pair.First.Arguments.AsSpan().SequenceEqual(pair.Second.Arguments) && pair.First.WorkingDirectory == pair.Second.WorkingDirectory && Equal(pair.First.Environment, pair.Second.Environment));
        if (left is long integer && right is int number) return integer == number;
        if (left is double floating && right is float single) return Math.Abs(floating - single) < 0.0001;
        if (left is double raw && right is double edited) return Math.Abs(raw - edited) < 0.0001;
        if (left is long rawInteger && right is double editedNumber) return rawInteger == editedNumber;
        return Equals(left, right);
    }

    internal static Dictionary<string, object?> Merge(Dictionary<string, object?> baseline, Dictionary<string, object?> local, Dictionary<string, object?> disk, HashSet<string> conflicts)
    {
        var result = new Dictionary<string, object?>(local, StringComparer.Ordinal);
        foreach (var key in baseline.Keys.Union(disk.Keys, StringComparer.Ordinal).Union(local.Keys, StringComparer.Ordinal))
        {
            if (key == "colors.theme_mode") continue;
            if (key == "colors.theme")
            {
                var old = (baseline.GetValueOrDefault("colors.theme"), baseline.GetValueOrDefault("colors.theme_mode"));
                var current = (local.GetValueOrDefault("colors.theme"), local.GetValueOrDefault("colors.theme_mode"));
                var incoming = (disk.GetValueOrDefault("colors.theme"), disk.GetValueOrDefault("colors.theme_mode"));
                var localTheme = !Equal(old.Item1, current.Item1) || !Equal(old.Item2, current.Item2);
                var diskTheme = !Equal(old.Item1, incoming.Item1) || !Equal(old.Item2, incoming.Item2);
                if (diskTheme && localTheme && (!Equal(current.Item1, incoming.Item1) || !Equal(current.Item2, incoming.Item2))) conflicts.Add(key);
                if (!localTheme || Equal(current.Item1, incoming.Item1) && Equal(current.Item2, incoming.Item2))
                {
                    result["colors.theme"] = incoming.Item1;
                    result["colors.theme_mode"] = incoming.Item2;
                }
                if (Equal(result["colors.theme"], incoming.Item1) && Equal(result["colors.theme_mode"], incoming.Item2)) conflicts.Remove(key);
                continue;
            }
            var before = baseline.GetValueOrDefault(key);
            var value = local.GetValueOrDefault(key);
            var external = disk.GetValueOrDefault(key);
            if (value is Dictionary<string, string> currentMap && external is Dictionary<string, string> incomingMap)
            {
                var oldMap = before as Dictionary<string, string> ?? new(StringComparer.Ordinal);
                var merged = new Dictionary<string, string>(currentMap, StringComparer.Ordinal);
                foreach (var entry in oldMap.Keys.Union(currentMap.Keys, StringComparer.Ordinal).Union(incomingMap.Keys, StringComparer.Ordinal))
                {
                    var path = key + "\0" + entry;
                    var hasLocal = currentMap.TryGetValue(entry, out var localValue);
                    var hasDisk = incomingMap.TryGetValue(entry, out var diskValue);
                    var hasOld = oldMap.TryGetValue(entry, out var oldValue);
                    var localChanged = hasLocal != hasOld || localValue != oldValue;
                    var diskChanged = hasDisk != hasOld || diskValue != oldValue;
                    if (localChanged && diskChanged && (hasLocal != hasDisk || localValue != diskValue)) conflicts.Add(path);
                    if (!localChanged || hasLocal == hasDisk && localValue == diskValue)
                    {
                        if (hasDisk) merged[entry] = diskValue!;
                        else merged.Remove(entry);
                    }
                    if (merged.TryGetValue(entry, out var mergedValue) == hasDisk && mergedValue == diskValue) conflicts.Remove(path);
                }
                result[key] = merged;
            }
            else if (value is List<ProfileValue> currentProfiles && external is List<ProfileValue> incomingProfiles)
            {
                var oldProfiles = before as List<ProfileValue> ?? [];
                var merged = MergeProfiles(oldProfiles, currentProfiles, incomingProfiles, conflicts);
                result[key] = merged;
            }
            else
            {
                var localChanged = !Equal(before, value);
                var diskChanged = !Equal(before, external);
                if (localChanged && diskChanged && !Equal(value, external)) conflicts.Add(key);
                if (!localChanged || Equal(value, external)) result[key] = external;
                if (Equal(result[key], external)) conflicts.Remove(key);
            }
        }
        return result;
    }

    internal static Dictionary<string, object?> ForSave(Dictionary<string, object?> baseline, Dictionary<string, object?> local, HashSet<string> conflicts)
    {
        var snapshot = new Dictionary<string, object?>(local, StringComparer.Ordinal);
        foreach (var field in conflicts)
        {
            if (field.StartsWith("profiles\0", StringComparison.Ordinal))
            {
                snapshot["profiles"] = MergeProfiles(baseline["profiles"] as List<ProfileValue> ?? [], local["profiles"] as List<ProfileValue> ?? [], baseline["profiles"] as List<ProfileValue> ?? [], new(conflicts, StringComparer.Ordinal), true);
                var profileParts = field.Split('\0');
                if (profileParts.Length == 2 && snapshot["profiles"] is List<ProfileValue> profiles && baseline["profiles"] is List<ProfileValue> old && !old.Any(profile => profile.Name == profileParts[1]))
                    snapshot["profiles"] = profiles.Where(profile => profile.Name != profileParts[1]).ToList();
                continue;
            }
            var parts = field.Split('\0', 2);
            if (parts.Length == 2 && local.GetValueOrDefault(parts[0]) is Dictionary<string, string> current)
            {
                var copy = new Dictionary<string, string>(snapshot.GetValueOrDefault(parts[0]) as Dictionary<string, string> ?? current, StringComparer.Ordinal);
                if (baseline.GetValueOrDefault(parts[0]) is Dictionary<string, string> old && old.TryGetValue(parts[1], out var value)) copy[parts[1]] = value;
                else copy.Remove(parts[1]);
                snapshot[parts[0]] = copy;
            }
            else
            {
                snapshot[field] = baseline.GetValueOrDefault(field);
                if (field == "colors.theme") snapshot["colors.theme_mode"] = baseline.GetValueOrDefault("colors.theme_mode");
            }
        }
        return snapshot;
    }

    internal static void ApplySnapshot(TerminalConfiguration config, Dictionary<string, object?> snapshot)
    {
        var theme = snapshot["colors.theme"] as string ?? TerminalThemeIds.Dark;
        config.ThemeMode = snapshot["colors.theme_mode"] as string;
        config.Theme = TerminalThemeIds.FromShared(theme, config.ThemeMode);
        config.FontFamily = snapshot["font.family"] as string;
        config.BoldFontFamily = snapshot.TryGetValue("font.bold_family", out var bf) ? bf as string : null;
        config.ItalicFontFamily = snapshot.TryGetValue("font.italic_family", out var itf) ? itf as string : null;
        config.BoldItalicFontFamily = snapshot.TryGetValue("font.bold_italic_family", out var bif) ? bif as string : null;
        config.FallbackFontFamilies = snapshot.TryGetValue("font.fallback", out var fb) && fb is string[] fbArr ? [.. fbArr] : [];
        config.FontFeatures = snapshot.TryGetValue("font.features", out var ff) && ff is string[] ffArr ? [.. ffArr] : [];
        config.FontLigatures = !snapshot.TryGetValue("font.ligatures", out var lig) || lig is not false;
        config.CustomBoxDrawing = !snapshot.TryGetValue("font.custom_box_drawing", out var cbd) || cbd is not false;
        config.LineHeight = snapshot.TryGetValue("font.line_height", out var lh) && lh is float lhv ? lhv : 1.45f;
        config.CellWidthScale = snapshot.TryGetValue("font.cell_width", out var cw) && cw is float cwv ? cwv : 1f;
        config.BaselineOffset = snapshot.TryGetValue("font.baseline", out var bl) && bl is float blv ? blv : 0f;
        config.MinimumContrast = snapshot.TryGetValue("colors.minimum_contrast", out var mc) && mc is float mcv ? mcv : TerminalConfiguration.DefaultMinimumContrast;
        config.BoldAsBright = !snapshot.TryGetValue("colors.bold_as_bright", out var boldBright) || boldBright is not false;
        config.FontSize = (float)snapshot["font.size"]!;
        config.UiFontFamily = snapshot.TryGetValue("kaze.ui_font_family", out var uiFamily) ? uiFamily as string : null;
        config.UiFontSize = snapshot.TryGetValue("kaze.ui_font_size", out var uiSize) && uiSize is float size ? size : TerminalConfiguration.DefaultUiFontSize;
        config.Width = (int)snapshot["window.width"]!;
        config.Height = (int)snapshot["window.height"]!;
        config.RestoreWorkspace = (bool)snapshot["window.restore_workspace"]!;
        config.KeyDebug = (bool)snapshot["window.key_debug_mode"]!;
        config.BackgroundOpacity = snapshot.TryGetValue("appearance.background_opacity", out var opacity) && opacity is float value ? value : 1;
        config.BackgroundBlur = snapshot.TryGetValue("appearance.background_blur", out var blur) && blur is true;
        config.BackgroundImage = snapshot.TryGetValue("appearance.background_image", out var bgImg) ? bgImg as string : null;
        config.BackgroundImageOpacity = snapshot.TryGetValue("appearance.background_image_opacity", out var bgImgOp) && bgImgOp is float bgOp ? bgOp : 1f;
        config.BackgroundImageFit = snapshot.TryGetValue("appearance.background_image_fit", out var bgFit) && bgFit is string fitStr ? fitStr : "cover";
        config.CustomShader = snapshot.TryGetValue("appearance.custom_shader", out var shader) ? shader as string : null;
        config.ShellIntegration = !snapshot.TryGetValue("terminal.shell_integration", out var si) || si is not false;
        config.SemanticEscapeChars = snapshot.TryGetValue("selection.semantic_escape_chars", out var sec) && sec is string secStr ? secStr : TerminalConfiguration.DefaultSemanticEscapeChars;
        config.HintAlphabet = snapshot.TryGetValue("hints.alphabet", out var ha) && ha is string haStr ? haStr : TerminalHints.DefaultAlphabet;
        config.VerticalTabs = (bool)snapshot["tab.vertical"]!;
        config.CloseOnLastTab = (bool)snapshot["tab.close_on_last"]!;
        config.Scrollback = (int)snapshot["terminal.scrollback_lines"]!;
        config.CopyOnSelect = (bool)snapshot["terminal.copy_on_select"]!;
        config.FocusOnHover = (bool)snapshot["terminal.focus_terminal_on_hover"]!;
        config.HideMouseWhenTyping = snapshot.TryGetValue("terminal.hide_mouse_when_typing", out var hideMouse) && hideMouse is true;
        config.ShowMinimap = (bool)snapshot["terminal.minimap_enabled"]!;
        config.WorkingDirectory = snapshot["terminal.working_directory"] as string;
        config.DefaultProfile = snapshot["terminal.default_profile"] as string;
        config.Environment = Copy((Dictionary<string, string>)snapshot["terminal.env"]!);
        config.Cursor = (string)snapshot["cursor.shape"]!;
        config.BlinkingCursor = (bool)snapshot["cursor.blink"]!;
        config.Notifications = (bool)snapshot["notification.enabled"]!;
        config.TabBarVisible = (bool)snapshot["kaze.tab_bar_visible"]!;
        config.Transitions = snapshot.TryGetValue("kaze.transitions", out var transitions) && transitions is false ? false : true;
        config.Bell = (bool)snapshot["kaze.bell"]!;
        config.VisualBell = snapshot.TryGetValue("kaze.visual_bell", out var vb) && vb is true;
        config.VisualBellDurationMs = snapshot.TryGetValue("kaze.visual_bell_duration_ms", out var vbd) && vbd is int vbdInt ? vbdInt : 150;
        config.UiStyle = snapshot.TryGetValue("kaze.ui_style", out var uiStyle) && uiStyle is string styleName &&
            TerminalUiStyles.TryParse(styleName, out var style) ? style : TerminalUiStyle.Default;
        config.ScrollbackMode = snapshot.TryGetValue("kaze.scrollback_mode", out var scrollbackMode) && scrollbackMode is string name &&
            TerminalScrollbackModes.TryParse(name, out var mode) ? mode : TerminalScrollbackMode.RingBuffer;
        config.RemoteControl = (bool)snapshot["kaze.remote_control"]!;
        config.RemoteName = snapshot["kaze.remote_name"] as string;
        config.UpdateUrl = snapshot["kaze.update_url"] as string;
        config.Colors = Copy((Dictionary<string, string>)snapshot["kaze.colors"]!);
        config.AutoUpdate = (bool)snapshot["auto_update.check"]!;
        config.KeyBindings = Copy((Dictionary<string, string>)snapshot["keybindings"]!);
        var profiles = (List<ProfileValue>)snapshot["profiles"]!;
        config.Profiles = profiles.Select(profile => config.Profiles.FirstOrDefault(existing => existing.Name == profile.Name) is { } same
            ? same : new TerminalProfile { Name = profile.Name, Shell = profile.Shell }).ToList();
        for (var index = 0; index < profiles.Count; index++)
        {
            var profile = profiles[index];
            var current = config.Profiles[index];
            current.Name = profile.Name; current.Shell = profile.Shell; current.Arguments = profile.Arguments.ToList(); current.WorkingDirectory = profile.WorkingDirectory; current.Environment = Copy(profile.Environment);
        }
    }

    internal static bool SameSnapshot(Dictionary<string, object?> first, Dictionary<string, object?> second) =>
        first.Count == second.Count && first.All(entry => second.TryGetValue(entry.Key, out var value) && Equal(entry.Value, value));

    internal static IEnumerable<string> ChangedProfileFields(List<ProfileValue> before, List<ProfileValue> after)
    {
        var matched = new HashSet<ProfileValue>();
        foreach (var old in before)
        {
            var index = before.IndexOf(old);
            var current = after.FirstOrDefault(profile => profile.Name == old.Name);
            if (current is null && index < after.Count && !before.Any(profile => profile.Name == after[index].Name)) current = after[index];
            if (current is null) { yield return "profiles\0" + old.Name; continue; }
            matched.Add(current);
            foreach (var field in new[] { "name", "shell", "args", "working_directory", "env" })
            {
                var previous = ProfileField(old, field);
                var value = ProfileField(current, field);
                if (Equal(previous, value)) continue;
                if (field == "env" && previous is Dictionary<string, string> oldEnvironment && value is Dictionary<string, string> environment)
                {
                    foreach (var key in oldEnvironment.Keys.Union(environment.Keys, StringComparer.Ordinal).ToArray())
                    {
                        var had = oldEnvironment.TryGetValue(key, out var original);
                        var has = environment.TryGetValue(key, out var edited);
                        if (had != has || original != edited) yield return "profiles\0" + old.Name + "\0env\0" + key;
                    }
                }
                else
                {
                    yield return "profiles\0" + old.Name + "\0" + field;
                    if (field == "name") yield return "profiles\0" + old.Name + "\0name\0" + current.Name;
                }
            }
        }
        foreach (var current in after)
            if (!matched.Contains(current) && !before.Any(profile => profile.Name == current.Name)) yield return "profiles\0" + current.Name;
    }

    internal static void RestoreProfileFields(Dictionary<string, object?> baseline, Dictionary<string, object?> current, IEnumerable<string> fields, Dictionary<string, string> names)
    {
        var original = (List<ProfileValue>)baseline["profiles"]!;
        var profiles = new List<ProfileValue>((List<ProfileValue>)current["profiles"]!);
        foreach (var field in fields.Where(value => value.StartsWith("profiles\0", StringComparison.Ordinal)))
        {
            var parts = field.Split('\0', 4);
            if (parts.Length < 2) continue;
            var old = original.FirstOrDefault(profile => profile.Name == parts[1]);
            var index = old is null ? -1 : original.IndexOf(old);
            var currentIndex = profiles.FindIndex(profile => profile.Name == parts[1]);
            if (currentIndex < 0 && names.TryGetValue(parts[1], out var name)) currentIndex = profiles.FindIndex(profile => profile.Name == name);
            if (old is null)
            {
                if (currentIndex >= 0) profiles.RemoveAt(currentIndex);
                continue;
            }
            if (parts.Length == 2)
            {
                if (currentIndex < 0) profiles.Insert(Math.Min(index, profiles.Count), old);
                else profiles[currentIndex] = old;
                continue;
            }
            if (currentIndex < 0) { profiles.Insert(Math.Min(index, profiles.Count), old); continue; }
            var profile = profiles[currentIndex];
            if (parts.Length == 4 && parts[2] == "env")
            {
                var environment = Copy(profile.Environment);
                if (old.Environment.TryGetValue(parts[3], out var value)) environment[parts[3]] = value;
                else environment.Remove(parts[3]);
                profiles[currentIndex] = profile with { Environment = environment };
            }
            else profiles[currentIndex] = WithProfileField(profile, parts[2], ProfileField(old, parts[2]));
        }
        current["profiles"] = profiles;
    }

    private static List<ProfileValue> MergeProfiles(List<ProfileValue> baseline, List<ProfileValue> local, List<ProfileValue> disk, HashSet<string> conflicts, bool forSave = false)
    {
        var result = new List<ProfileValue>();
        var used = new HashSet<int>();
        for (var index = 0; index < disk.Count; index++)
        {
            var external = disk[index];
            var old = baseline.FirstOrDefault(profile => profile.Name == external.Name);
            if (old is null && index < baseline.Count && !disk.Any(profile => profile.Name == baseline[index].Name) &&
                index < local.Count && (local[index].Name == baseline[index].Name || !baseline.Any(profile => profile.Name == local[index].Name) && !disk.Any(profile => profile.Name == local[index].Name))) old = baseline[index];
            var localIndex = local.FindIndex(profile => profile.Name == external.Name);
            if (localIndex < 0 && old is not null) localIndex = local.FindIndex(profile => profile.Name == old.Name);
            if (localIndex < 0 && index < local.Count && !disk.Any(profile => profile.Name == local[index].Name) && !baseline.Any(profile => profile.Name == local[index].Name) && old is not null) localIndex = index;
            if (localIndex >= 0) used.Add(localIndex);
            var current = localIndex >= 0 ? local[localIndex] : null;
            if (current is null)
            {
                if (old is not null && baseline.Any(profile => profile.Name == old.Name))
                {
                    var path = "profiles\0" + old.Name;
                    if (!Equal(old, external)) conflicts.Add(path);
                    if (forSave && conflicts.Contains(path)) result.Add(external);
                    continue;
                }
                result.Add(external); continue;
            }
            if (old is null) { result.Add(current); continue; }
            var merged = current;
            foreach (var field in new[] { "name", "shell", "args", "working_directory", "env" })
            {
                var path = "profiles\0" + old.Name + "\0" + field;
                var before = ProfileField(old, field);
                var value = ProfileField(current, field);
                var incoming = ProfileField(external, field);
                if (field == "env" && value is Dictionary<string, string> map && incoming is Dictionary<string, string> incomingMap)
                {
                    var oldMap = before as Dictionary<string, string> ?? new(StringComparer.Ordinal);
                    var mergedMap = new Dictionary<string, string>(map, StringComparer.Ordinal);
                    foreach (var key in oldMap.Keys.Union(map.Keys, StringComparer.Ordinal).Union(incomingMap.Keys, StringComparer.Ordinal))
                    {
                        var entry = path + "\0" + key;
                        var localHas = map.TryGetValue(key, out var localValue);
                        var diskHas = incomingMap.TryGetValue(key, out var diskValue);
                        var oldHas = oldMap.TryGetValue(key, out var oldValue);
                        if ((localHas != oldHas || localValue != oldValue) && (diskHas != oldHas || diskValue != oldValue) && (localHas != diskHas || localValue != diskValue)) conflicts.Add(entry);
                        if ((localHas == oldHas && localValue == oldValue) || (localHas == diskHas && localValue == diskValue))
                        { if (diskHas) mergedMap[key] = diskValue!; else mergedMap.Remove(key); }
                        if (mergedMap.TryGetValue(key, out var mergedValue) == diskHas && mergedValue == diskValue) conflicts.Remove(entry);
                        if (forSave && conflicts.Contains(entry)) { if (diskHas) mergedMap[key] = diskValue!; else mergedMap.Remove(key); }
                    }
                    merged = merged with { Environment = forSave && conflicts.Contains(path) ? incomingMap : mergedMap };
                }
                else
                {
                    var localChanged = !Equal(before, value);
                    var diskChanged = !Equal(before, incoming);
                    if (localChanged && diskChanged && !Equal(value, incoming)) conflicts.Add(path);
                    if (!localChanged || Equal(value, incoming)) merged = WithProfileField(merged, field, incoming);
                    if (Equal(ProfileField(merged, field), incoming)) conflicts.Remove(path);
                    if (forSave && conflicts.Contains(path)) merged = WithProfileField(merged, field, incoming);
                }
            }
            result.Add(merged);
        }
        for (var index = 0; index < local.Count; index++)
        {
            if (used.Contains(index)) continue;
            var old = baseline.FirstOrDefault(profile => profile.Name == local[index].Name);
            if (old is null) { result.Add(local[index]); continue; }
            if (disk.Any(profile => profile.Name == old.Name)) continue;
            var path = "profiles\0" + old.Name;
            if (!Equal(old, local[index])) conflicts.Add(path);
            if (conflicts.Contains(path) && !forSave) result.Add(local[index]);
        }
        return result;
    }

    private static object? ProfileField(ProfileValue profile, string field) => field switch
    {
        "name" => profile.Name, "shell" => profile.Shell, "args" => profile.Arguments, "working_directory" => profile.WorkingDirectory, "env" => profile.Environment, _ => null
    };

    private static ProfileValue WithProfileField(ProfileValue profile, string field, object? value) => field switch
    {
        "name" => profile with { Name = (string)value! }, "shell" => profile with { Shell = (string)value! },
        "args" => profile with { Arguments = (string[])value! }, "working_directory" => profile with { WorkingDirectory = value as string },
        "env" => profile with { Environment = (Dictionary<string, string>)value! }, _ => profile
    };

    internal sealed record ProfileValue(string Name, string Shell, string[] Arguments, string? WorkingDirectory, Dictionary<string, string> Environment);
}
