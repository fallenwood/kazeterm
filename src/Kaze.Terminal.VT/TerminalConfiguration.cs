namespace Kaze.Terminal.VT;

public sealed class TerminalConfiguration
{
    public const int MinimumWindowWidth = 400;
    public const int MinimumWindowHeight = 300;
    public const string DefaultFontFamily = "Cascadia Code NF";
    public const float DefaultUiFontSize = 18;
    public const float MinimumUiFontSize = 8;
    public const float MaximumUiFontSize = 32;
    public const float DefaultMinimumContrast = 45f;
    internal const float MaximumMinimumContrast = 106f;

    private Dictionary<string, object?>? kazeSnapshot;
    private bool kaze;
    private readonly HashSet<string> kazeConflicts = new(StringComparer.Ordinal);
    private readonly HashSet<string> kazeExternalWindowFields = new(StringComparer.Ordinal);
    private readonly object kazeLock = new();
    private TerminalScrollbackMode scrollbackMode;
    private TerminalUiStyle uiStyle;
    private float uiFontSize = DefaultUiFontSize;
    private float backgroundOpacity = 1;
    private float lineHeight = 1.45f;
    private float cellWidthScale = 1f;
    private float baselineOffset;
    private float minimumContrast = DefaultMinimumContrast;
    private float backgroundImageOpacity = 1f;

    public string Theme { get; set; } = TerminalThemeIds.Dark;
    public string? ThemeMode { get; internal set; }
    public TerminalUiStyle UiStyle
    {
        get => this.uiStyle;
        set
        {
            if (value is not (TerminalUiStyle.Default or TerminalUiStyle.WinUi3))
                throw new ArgumentOutOfRangeException(nameof(value), value, null);
            this.uiStyle = value;
        }
    }
    public string? FontFamily { get; set; } = DefaultFontFamily;
    public string? BoldFontFamily { get; set; }
    public string? ItalicFontFamily { get; set; }
    public string? BoldItalicFontFamily { get; set; }
    public List<string> FallbackFontFamilies { get; set; } = [];
    public List<TerminalFontCodepointRange> FontCodepointMap { get; set; } = [];
    public List<string> FontFeatures { get; set; } = [];
    public bool FontLigatures { get; set; } = true;
    public bool CustomBoxDrawing { get; set; } = true;
    public float LineHeight
    {
        get => this.lineHeight;
        set => this.lineHeight = float.IsFinite(value) ? Math.Clamp(value, 0.8f, 3f) : 1.45f;
    }
    public float CellWidthScale
    {
        get => this.cellWidthScale;
        set => this.cellWidthScale = float.IsFinite(value) ? Math.Clamp(value, 0.5f, 2f) : 1f;
    }
    public float BaselineOffset
    {
        get => this.baselineOffset;
        set => this.baselineOffset = float.IsFinite(value) ? Math.Clamp(value, -20f, 20f) : 0f;
    }
    public float MinimumContrast
    {
        get => this.minimumContrast;
        set => this.minimumContrast = NormalizeMinimumContrast(value);
    }
    public bool BoldAsBright { get; set; } = true;

    internal static float NormalizeMinimumContrast(float value)
    {
        if (!float.IsFinite(value))
        {
            return DefaultMinimumContrast;
        }
        return Math.Clamp(value, 0f, MaximumMinimumContrast);
    }

    public float FontSize { get; set; } = 18;
    public string? UiFontFamily { get; set; }
    public float UiFontSize
    {
        get => this.uiFontSize;
        set => this.uiFontSize = float.IsFinite(value) ? Math.Clamp(value, MinimumUiFontSize, MaximumUiFontSize) : DefaultUiFontSize;
    }
    public int Scrollback { get; set; } = 10000;
    public TerminalScrollbackMode ScrollbackMode
    {
        get => this.scrollbackMode;
        set
        {
            if (value is not (TerminalScrollbackMode.RingBuffer or TerminalScrollbackMode.PageBuffer))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, null);
            }
            this.scrollbackMode = value;
        }
    }
    public int Width { get; set; } = 1000;
    public int Height { get; set; } = 620;
    public bool VerticalTabs { get; set; }
    public bool TabBarVisible { get; set; } = true;
    public bool RestoreWorkspace { get; set; } = true;
    public bool CloseOnLastTab { get; set; } = true;
    public bool CopyOnSelect { get; set; }
    public bool ShowMinimap { get; set; }
    public bool FocusOnHover { get; set; }
    public bool HideMouseWhenTyping { get; set; }
    public bool Notifications { get; set; }
    public bool Bell { get; set; } = true;
    public bool VisualBell { get; set; }
    public int VisualBellDurationMs { get; set; } = 150;
    public bool KeyDebug { get; set; }
    public bool BlinkingCursor { get; set; } = true;
    public bool Transitions { get; set; } = true;
    public float BackgroundOpacity
    {
        get => this.backgroundOpacity;
        set => this.backgroundOpacity = float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 1;
    }
    public bool BackgroundBlur { get; set; }
    public string? BackgroundImage { get; set; }
    public float BackgroundImageOpacity
    {
        get => this.backgroundImageOpacity;
        set => this.backgroundImageOpacity = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
    }
    public string BackgroundImageFit { get; set; } = "cover";
    public string? CustomShader { get; set; }
    public bool ShellIntegration { get; set; } = true;
    public string Cursor { get; set; } = "block";
    public const string DefaultSemanticEscapeChars = ",│`|:\"' ()[]{}<>\t";

    public string? WorkingDirectory { get; set; }
    public string? DefaultProfile { get; set; }
    public string SemanticEscapeChars { get; set; } = DefaultSemanticEscapeChars;
    public string HintAlphabet { get; set; } = TerminalHints.DefaultAlphabet;
    public List<TerminalHintRule> HintRules { get; set; } = [];
    public List<TerminalProfile> Profiles { get; set; } = [];
    public Dictionary<string, string> Environment { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> KeyBindings { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Colors { get; set; } = new(StringComparer.Ordinal);
    public bool RemoteControl { get; set; }
    public string? RemoteName { get; set; }
    public bool AutoUpdate { get; set; }
    public string? UpdateUrl { get; set; }
    public IReadOnlyList<string> ConfigurationConflicts { get { lock (this.kazeLock) return this.kazeConflicts.Order(StringComparer.Ordinal).ToArray(); } }

    public static string ConfigurationPath => OperatingSystem.IsWindows()
        ? Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "kazeterm", "kazeterm.toml")
        : Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), ".config", "kazeterm", "kazeterm.toml");
    public static string WorkspacePath => Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "Kaze", "terminal-workspace.json");
    internal static string LegacyWorkspacePath => Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "Silky", "terminal-workspace.json");
    internal static string ResolveWorkspacePath(string current, string legacy) => File.Exists(current) || !File.Exists(legacy) ? current : legacy;

    public void Normalize()
    {
        this.FontSize = Math.Clamp(this.FontSize, 8, 40);
        this.UiFontFamily = string.IsNullOrWhiteSpace(this.UiFontFamily) ? null : this.UiFontFamily.Trim();
        this.Scrollback = TerminalScrollbackModes.NormalizeLimit(this.Scrollback);
        this.Width = Math.Clamp(this.Width, MinimumWindowWidth, 10000);
        this.Height = Math.Clamp(this.Height, MinimumWindowHeight, 10000);
        this.Theme = this.kaze ? TerminalThemeIds.NormalizeShared(this.Theme) : TerminalThemeIds.Normalize(this.Theme);
        this.Cursor = this.Cursor is "beam" or "underline" ? this.Cursor : "block";
        this.BoldFontFamily = string.IsNullOrWhiteSpace(this.BoldFontFamily) ? null : this.BoldFontFamily.Trim();
        this.ItalicFontFamily = string.IsNullOrWhiteSpace(this.ItalicFontFamily) ? null : this.ItalicFontFamily.Trim();
        this.BoldItalicFontFamily = string.IsNullOrWhiteSpace(this.BoldItalicFontFamily) ? null : this.BoldItalicFontFamily.Trim();
        this.FallbackFontFamilies ??= [];
        this.FontCodepointMap ??= [];
        this.FontFeatures ??= [];
        this.VisualBellDurationMs = Math.Clamp(this.VisualBellDurationMs, 30, 1000);
        this.BackgroundImage = string.IsNullOrWhiteSpace(this.BackgroundImage) ? null : this.BackgroundImage.Trim();
        this.BackgroundImageFit = this.BackgroundImageFit is "contain" or "stretch" or "center" ? this.BackgroundImageFit : "cover";
        this.CustomShader = string.IsNullOrWhiteSpace(this.CustomShader) ? null : this.CustomShader.Trim();
        this.SemanticEscapeChars ??= DefaultSemanticEscapeChars;
        this.HintAlphabet = string.IsNullOrWhiteSpace(this.HintAlphabet) ? TerminalHints.DefaultAlphabet : this.HintAlphabet.Trim();
        this.HintRules ??= [];
        this.Profiles ??= [];
        this.Environment ??= new(StringComparer.Ordinal);
        this.KeyBindings ??= new(StringComparer.Ordinal);
        this.Colors ??= new(StringComparer.Ordinal);
        foreach (var profile in this.Profiles) profile.Environment ??= new(StringComparer.Ordinal);
    }

    public TerminalProfile? Profile(string? name = null) => this.Profiles.FirstOrDefault(profile => name is null ? profile.Name == this.DefaultProfile : profile.Name == name) ?? (name is null ? this.Profiles.FirstOrDefault() : null);

    internal void UseKazeConfiguration() => this.kaze = true;

    public void SetTheme(string value)
    {
        this.Theme = TerminalThemeIds.NormalizeShared(value);
        this.ThemeMode = this.Theme is TerminalThemeIds.Light or TerminalThemeIds.SolarizedLight or TerminalThemeIds.OneLight or TerminalThemeIds.KanagawaLight ? "light" : "dark";
    }

    public static TerminalConfiguration Load(string? path = null)
    {
        path ??= ConfigurationPath;
        ValidatePath(path);
        if (File.Exists(path))
        {
            var shared = TerminalKazeConfiguration.Load(path);
            shared.kazeSnapshot = TerminalKazeConfiguration.Snapshot(shared);
            return shared;
        }
        var config = new TerminalConfiguration();
        config.Profiles = DetectedProfiles();
        config.UseKazeConfiguration();
        config.kazeSnapshot = TerminalKazeConfiguration.Snapshot(config);
        return config;
    }

    public void Save(string? path = null) => this.SaveTracked(path ?? ConfigurationPath);

    internal string? SaveTracked(string path)
    {
        ValidatePath(path);
        lock (this.kazeLock)
        {
            this.UseKazeConfiguration();
            this.Normalize();
            var disk = File.Exists(path) ? TerminalKazeConfiguration.Snapshot(TerminalKazeConfiguration.Load(path)) : null;
            if (this.kazeSnapshot is null && disk is not null) this.kazeSnapshot = disk;
            if (disk is not null) this.Merge(disk);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var current = TerminalKazeConfiguration.Snapshot(this);
            var projected = this.kazeSnapshot is null ? current : TerminalKazeConfiguration.ForSave(this.kazeSnapshot, current, this.kazeConflicts);
            var content = TerminalKazeConfiguration.Save(path, this, disk is null ? null : this.kazeSnapshot, projected);
            var saved = TerminalKazeConfiguration.Snapshot(this);
            if (disk is not null || content is not null)
                saved = File.Exists(path) ? TerminalKazeConfiguration.Snapshot(TerminalKazeConfiguration.Load(path)) : saved;
            this.kazeSnapshot = saved;
            this.PruneConflicts();
            return content;
        }
    }

    public void SaveWindowSize(string? path, int width, int height) => this.SaveWindowSizeTracked(path ?? ConfigurationPath, width, height);

    internal string? SaveWindowSizeTracked(string path, int width, int height)
    {
        lock (this.kazeLock)
        {
            var snapshot = TerminalKazeConfiguration.Snapshot(this);
            this.kazeSnapshot ??= snapshot;
            var disk = File.Exists(path) ? TerminalKazeConfiguration.Snapshot(TerminalKazeConfiguration.Load(path)) : null;
            var externalWidth = disk is not null && !TerminalKazeConfiguration.Equal(disk.GetValueOrDefault("window.width"), this.kazeSnapshot.GetValueOrDefault("window.width"));
            var externalHeight = disk is not null && !TerminalKazeConfiguration.Equal(disk.GetValueOrDefault("window.height"), this.kazeSnapshot.GetValueOrDefault("window.height"));
            if (disk is not null) this.Merge(disk);
            var current = new Dictionary<string, object?>(this.kazeSnapshot, StringComparer.Ordinal);
            if (!externalWidth && !this.kazeExternalWindowFields.Contains("window.width"))
                current["window.width"] = Math.Clamp(width, MinimumWindowWidth, 10000);
            if (!externalHeight && !this.kazeExternalWindowFields.Contains("window.height"))
                current["window.height"] = Math.Clamp(height, MinimumWindowHeight, 10000);
            this.kazeExternalWindowFields.Clear();
            var content = TerminalKazeConfiguration.Save(path, this, this.kazeSnapshot, current, migrate: false);
            if (content is not null) this.kazeSnapshot = TerminalKazeConfiguration.Snapshot(TerminalKazeConfiguration.Load(path));
            this.Width = (int)current["window.width"]!;
            this.Height = (int)current["window.height"]!;
            if (disk is not null && content is null) this.kazeSnapshot = disk;
            this.PruneConflicts();
            return content;
        }
    }

    internal bool Reload(string path)
    {
        ValidatePath(path);
        lock (this.kazeLock)
        {
            var disk = TerminalKazeConfiguration.Snapshot(TerminalKazeConfiguration.Load(path));
            if (this.kazeSnapshot is null) this.kazeSnapshot = TerminalKazeConfiguration.Snapshot(this);
            return this.Merge(disk);
        }
    }

    internal void InitializeTracking(string path)
    {
        lock (this.kazeLock)
        {
            if (this.kazeSnapshot is not null) return;
            try { if (File.Exists(path)) this.kazeSnapshot = TerminalKazeConfiguration.Snapshot(TerminalKazeConfiguration.Load(path)); }
            finally { this.kazeSnapshot ??= TerminalKazeConfiguration.Snapshot(this); }
        }
    }

    internal void MarkConflict(string field)
    {
        lock (this.kazeLock) this.kazeConflicts.Add(field);
    }

    private bool Merge(Dictionary<string, object?> disk)
    {
        var current = TerminalKazeConfiguration.Snapshot(this);
        var conflicts = new HashSet<string>(this.kazeConflicts, StringComparer.Ordinal);
        var merged = TerminalKazeConfiguration.Merge(this.kazeSnapshot!, current, disk, conflicts);
        var changed = !TerminalKazeConfiguration.SameSnapshot(current, merged);
        var conflictsChanged = !this.kazeConflicts.SetEquals(conflicts);
        foreach (var field in new[] { "window.width", "window.height" })
            if (!TerminalKazeConfiguration.Equal(this.kazeSnapshot!.GetValueOrDefault(field), disk.GetValueOrDefault(field))) this.kazeExternalWindowFields.Add(field);
        if (changed) TerminalKazeConfiguration.ApplySnapshot(this, merged);
        this.kazeConflicts.Clear();
        this.kazeConflicts.UnionWith(conflicts);
        this.kazeSnapshot = disk;
        return changed || conflictsChanged;
    }

    private void PruneConflicts()
    {
        var current = TerminalKazeConfiguration.Snapshot(this);
        var merged = TerminalKazeConfiguration.Merge(this.kazeSnapshot!, current, this.kazeSnapshot!, this.kazeConflicts);
        if (!TerminalKazeConfiguration.SameSnapshot(current, merged)) TerminalKazeConfiguration.ApplySnapshot(this, merged);
    }

    private static void ValidatePath(string path)
    {
        if (string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(TerminalStrings.ConfigurationRequiresToml, nameof(path));
    }

    public static List<TerminalProfile> DetectedProfiles()
    {
        var values = new List<TerminalProfile>();
        foreach (var shell in OperatingSystem.IsWindows() ? new[] { "pwsh.exe", "powershell.exe", "cmd.exe" } : new[] { System.Environment.GetEnvironmentVariable("SHELL") ?? "/bin/sh", "/bin/bash", "/bin/zsh", "/bin/sh" })
        {
            if (shell is null) continue;
            var found = Path.IsPathRooted(shell) ? (File.Exists(shell) ? shell : null) : (System.Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Select(path => Path.Combine(path, shell)).FirstOrDefault(File.Exists);
            if (found is null || values.Any(value => value.Shell == found)) continue;
            var name = Path.GetFileNameWithoutExtension(found);
            values.Add(new TerminalProfile { Name = name, Shell = found, Arguments = name.Equals("pwsh", StringComparison.OrdinalIgnoreCase) ? ["-NoLogo"] : [] });
        }
        if (OperatingSystem.IsWindows())
        {
            var candidates = new[] { ("Git Bash", @"C:\Program Files\Git\bin\bash.exe"), ("WSL", @"C:\Windows\System32\wsl.exe"), ("Nushell", "nu.exe") };
            foreach (var (name, shell) in candidates)
            {
                var found = TerminalProfileDiscovery.Find(shell);
                if (found is not null) values.Add(new TerminalProfile { Name = name, Shell = found });
            }
            foreach (var version in new[] { "18", "2022", "2019" })
            foreach (var edition in new[] { "Enterprise", "Professional", "Community", "BuildTools" })
            {
                var root = version == "18" || version == "2022" ? @"C:\Program Files\Microsoft Visual Studio" : @"C:\Program Files (x86)\Microsoft Visual Studio";
                var script = Path.Combine(root, version, edition, "VC", "Auxiliary", "Build", "vcvars64.bat");
                if (File.Exists(script)) values.Add(new TerminalProfile { Name = "Visual Studio " + version + " " + edition, Shell = System.Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe", Arguments = ["/k", script] });
            }
        }
        return values;
    }
}

public sealed class TerminalProfile
{
    public string Name { get; set; } = TerminalStrings.Shell;
    public string Shell { get; set; } = string.Empty;
    public List<string> Arguments { get; set; } = [];
    public string? WorkingDirectory { get; set; }
    public Dictionary<string, string> Environment { get; set; } = new(StringComparer.Ordinal);
}

public sealed class TerminalWorkspaceState
{
    public int Active { get; set; }
    public List<TerminalTabState> Tabs { get; set; } = [];

    public static TerminalWorkspaceState Capture(TerminalLayout layout)
    {
        var value = new TerminalWorkspaceState { Active = layout.ActiveIndex };
        foreach (var tab in layout.Tabs)
        {
            var state = new TerminalTabState { Title = tab.Title, Group = tab.Group, Pinned = tab.Pinned };
            var panes = tab.Panes().ToList();
            state.Active = tab.Active is null ? 0 : panes.IndexOf(tab.Active);
            if (tab.Root is not null) state.Root = CapturePane(tab.Root);
            value.Tabs.Add(state);
        }
        return value;
    }

    public static TerminalWorkspaceState? Load(string? path = null)
    {
        path ??= TerminalConfiguration.ResolveWorkspacePath(TerminalConfiguration.WorkspacePath, TerminalConfiguration.LegacyWorkspacePath);
        return File.Exists(path) ? System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(path), TerminalJsonContext.Default.TerminalWorkspaceState) : null;
    }

    public void Save(string? path = null)
    {
        path ??= TerminalConfiguration.WorkspacePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(this, TerminalJsonContext.Default.TerminalWorkspaceState));
    }

    private static TerminalPaneState CapturePane(TerminalPane pane) => new()
    {
        Shell = pane.Session?.Shell, Arguments = pane.Session?.Arguments.ToList() ?? [], Directory = pane.Session?.WorkingDirectory,
        Vertical = pane.Vertical, Ratio = pane.Ratio, First = pane.First is null ? null : CapturePane(pane.First), Second = pane.Second is null ? null : CapturePane(pane.Second)
    };
}

public sealed class TerminalTabState
{
    public string? Title { get; set; }
    public string? Group { get; set; }
    public bool Pinned { get; set; }
    public int Active { get; set; }
    public TerminalPaneState? Root { get; set; }
}

public sealed class TerminalPaneState
{
    public string? Shell { get; set; }
    public List<string> Arguments { get; set; } = [];
    public string? Directory { get; set; }
    public bool Vertical { get; set; }
    public float Ratio { get; set; } = 0.5f;
    public TerminalPaneState? First { get; set; }
    public TerminalPaneState? Second { get; set; }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(TerminalWorkspaceState))]
[System.Text.Json.Serialization.JsonSerializable(typeof(TerminalRemoteRequest))]
[System.Text.Json.Serialization.JsonSerializable(typeof(TerminalUpdateManifest))]
internal partial class TerminalJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
