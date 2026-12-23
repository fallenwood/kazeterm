namespace Kaze.Terminal.Tests;

using Kaze.Terminal.VT;

public sealed class TerminalConfigurationReloadTests
{
    [Fact]
    public void LegacySectionLoadsAndCanonicalKeysWinWithinEachFileWhileImportsStillOverride()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-alias-");
        try
        {
            var path = Path.Combine(directory.FullName, "main.toml");
            var import = Path.Combine(directory.FullName, "shared.toml");
            File.WriteAllText(path, """
                imports = ['shared.toml']
                [silky]
                ui_font_size = 20
                bell = false
                [silky.colors]
                old = 'legacy'
                same = 'legacy'
                [kaze]
                ui_font_size = 23
                [kaze.colors]
                new = 'canonical'
                same = 'canonical'
                [kaze.keybindings]
                'Next match' = 'Ctrl+F9'
                """);
            File.WriteAllText(import, """
                [silky]
                ui_font_size = 28
                [silky.keybindings]
                'Rename tab' = 'Ctrl+F8'
                """);
            var imported = File.ReadAllText(import);
            var config = TerminalConfiguration.Load(path);
            Assert.Equal(28, config.UiFontSize);
            Assert.False(config.Bell);
            Assert.Equal("legacy", config.Colors["old"]);
            Assert.Equal("canonical", config.Colors["new"]);
            Assert.Equal("canonical", config.Colors["same"]);
            Assert.Equal("Ctrl+F8", config.KeyBindings[TerminalIds.RenameTab]);
            Assert.Equal("Ctrl+F9", config.KeyBindings[TerminalIds.NextMatch]);
            config.Bell = true;
            config.Save(path);
            Assert.Equal(imported, File.ReadAllText(import));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void ExplicitSaveMigratesKnownLegacyFieldsButWindowSizeDoesNot()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-alias-");
        try
        {
            var path = Path.Combine(directory.FullName, "main.toml");
            File.WriteAllText(path, """
                [silky]
                ui_font_size = 20 # legacy size
                custom = 'keep' # unknown setting
                [silky.colors]
                foreground = 'red' # legacy color
                """);
            var config = TerminalConfiguration.Load(path);
            using var watcher = new TerminalConfigurationWatcher(config, path);
            watcher.SaveWindowSize(1050, 750);
            Assert.Contains("[silky]", File.ReadAllText(path));
            Assert.DoesNotContain("[kaze]", File.ReadAllText(path));
            config.Bell = false;
            watcher.Save();
            var written = File.ReadAllText(path);
            var root = Tomlyn.Toml.ToModel(written);
            var canonical = Assert.IsType<Tomlyn.Model.TomlTable>(root["kaze"]);
            Assert.Equal(20d, Convert.ToDouble(canonical["ui_font_size"]));
            Assert.Equal(false, canonical["bell"]);
            var colors = Assert.IsType<Tomlyn.Model.TomlTable>(canonical["colors"]);
            Assert.Equal("red", colors["foreground"]);
            Assert.Contains("# legacy size", written);
            Assert.Contains("# unknown setting", written);
            Assert.Contains("# legacy color", written);
            var legacy = Assert.IsType<Tomlyn.Model.TomlTable>(root["silky"]);
            Assert.Equal("keep", legacy["custom"]);
            Assert.False(legacy.ContainsKey("ui_font_size"));
            Assert.Equal(20, TerminalConfiguration.Load(path).UiFontSize);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void WorkspaceUsesTheKazeDirectoryAndFallsBackToTheLegacyWorkspace()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-workspace-");
        try
        {
            var current = Path.Combine(directory.FullName, "Kaze", "terminal-workspace.json");
            var legacy = Path.Combine(directory.FullName, "Silky", "terminal-workspace.json");
            Assert.Equal("Kaze", Path.GetFileName(Path.GetDirectoryName(TerminalConfiguration.WorkspacePath)));
            Assert.Equal(current, TerminalConfiguration.ResolveWorkspacePath(current, legacy));
            Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
            File.WriteAllText(legacy, "{\"Active\":0,\"Tabs\":[]}");
            Assert.Equal(legacy, TerminalConfiguration.ResolveWorkspacePath(current, legacy));
            Directory.CreateDirectory(Path.GetDirectoryName(current)!);
            File.WriteAllText(current, "{\"Active\":1,\"Tabs\":[]}");
            Assert.Equal(current, TerminalConfiguration.ResolveWorkspacePath(current, legacy));
            Assert.Equal(1, TerminalWorkspaceState.Load(current)!.Active);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task WatcherReloadsAtomicReplacementAndTracksNewRecursiveImports()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-watch-");
        try
        {
            var path = Path.Combine(directory.FullName, "main.toml");
            var import = Path.Combine(directory.FullName, "nested", "shared.toml");
            var leaf = Path.Combine(directory.FullName, "nested", "leaf.toml");
            File.WriteAllText(path, "[font]\nfamily = 'Initial'\n[tab]\nvertical = false\n");
            var config = TerminalConfiguration.Load(path);
            using var watcher = new TerminalConfigurationWatcher(config, path, 30);
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            watcher.Changed += () => changed.TrySetResult();
            var temporary = Path.Combine(directory.FullName, "replacement.tmp");
            File.WriteAllText(temporary, "imports = ['nested/shared.toml']\n[font]\nfamily = 'External'\n[tab]\nvertical = true\n");
            File.Move(temporary, path, true);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Equal("External", config.FontFamily);
            Assert.True(config.VerticalTabs);
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Directory.CreateDirectory(Path.GetDirectoryName(import)!);
            File.WriteAllText(import, "imports = ['leaf.toml']\n[font]\nsize = 24\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Equal(24, config.FontSize);
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(leaf, "[tab]\nvertical = false\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.False(config.VerticalTabs);
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(leaf, "[terminal]\nscrollback_lines = 333\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Equal(333, config.Scrollback);
            Assert.True(config.VerticalTabs);
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.Delete(import);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Equal(18, config.FontSize);
            Assert.Equal(10000, config.Scrollback);
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(import, "[font]\nsize = 28\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Equal(28, config.FontSize);
            Assert.Equal("External", config.FontFamily);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task InvalidRootOrImportKeepsLastValidValuesAndRecoversWithoutWritingImports()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-watch-");
        try
        {
            var path = Path.Combine(directory.FullName, "main.toml");
            var import = Path.Combine(directory.FullName, "shared.toml");
            File.WriteAllText(import, "[font]\nsize = 23\n");
            File.WriteAllText(path, "imports = ['shared.toml']\n[font]\nfamily = 'Initial'\n");
            var config = TerminalConfiguration.Load(path);
            using var watcher = new TerminalConfigurationWatcher(config, path, 30);
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            watcher.Changed += () => changed.TrySetResult();
            File.WriteAllText(import, "[font\nsize =");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Contains("Invalid TOML", watcher.Error);
            Assert.Equal(23, config.FontSize);
            Assert.Throws<IOException>(watcher.Save);
            Assert.Contains("[font\nsize =", File.ReadAllText(import));
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(import, "[font]\nsize = 29\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Null(watcher.Error);
            Assert.Equal(29, config.FontSize);
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(path, "[font\nfamily =");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Equal("Initial", config.FontFamily);
            Assert.Equal(29, config.FontSize);
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(path, "imports = ['shared.toml']\n[font]\nfamily = 'Fixed'\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Null(watcher.Error);
            Assert.Equal("Fixed", config.FontFamily);
            Assert.Equal("[font]\nsize = 29\n", File.ReadAllText(import));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task OwnSavesDoNotNotifyButExternalChangesDoAndMissingRootIsRecovered()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-watch-");
        try
        {
            var path = Path.Combine(directory.FullName, "main.toml");
            var config = TerminalConfiguration.Load(path);
            using var watcher = new TerminalConfigurationWatcher(config, path, 30);
            var notifications = 0;
            watcher.Changed += () => Interlocked.Increment(ref notifications);
            config.FontFamily = "Local";
            watcher.Save();
            await Task.Delay(250);
            Assert.Equal(0, notifications);
            Assert.False(watcher.Reload());
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            watcher.Changed += () => changed.TrySetResult();
            File.Delete(path);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Contains("missing", watcher.Error);
            Assert.Equal("Local", config.FontFamily);
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(path, "[font]\nfamily = 'Recreated'\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Null(watcher.Error);
            Assert.Equal("Recreated", config.FontFamily);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void ConflictingFieldsStayLocalAndOnDiskWhileIndependentFieldsMerge()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-watch-");
        try
        {
            var path = Path.Combine(directory.FullName, "main.toml");
            File.WriteAllText(path, """
                [font]
                family = "Initial"
                size = 18
                [tab]
                vertical = false
                [terminal.env]
                SAME = "old"
                OTHER = "old"
                [kaze.colors]
                same = "old"
                """);
            var config = TerminalConfiguration.Load(path);
            config.FontFamily = "Local";
            config.Environment["SAME"] = "local";
            config.Colors["same"] = "local";
            config.Bell = false;
            using var watcher = new TerminalConfigurationWatcher(config, path);
            File.WriteAllText(path, """
                [font]
                family = "External"
                size = 27
                [tab]
                vertical = true
                [terminal.env]
                SAME = "external"
                OTHER = "external"
                [kaze.colors]
                same = "external"
                """);
            Assert.True(watcher.Reload());
            Assert.Equal("Local", config.FontFamily);
            Assert.Equal("local", config.Environment["SAME"]);
            Assert.Equal("local", config.Colors["same"]);
            Assert.Equal("external", config.Environment["OTHER"]);
            Assert.Equal(27, config.FontSize);
            Assert.True(config.VerticalTabs);
            Assert.False(config.Bell);
            Assert.Contains("font.family", config.ConfigurationConflicts);
            Assert.Contains("terminal.env\0SAME", config.ConfigurationConflicts);
            watcher.Save();
            var text = File.ReadAllText(path);
            Assert.Contains("family = \"External\"", text);
            Assert.Contains("SAME = \"external\"", text);
            Assert.Contains("same = \"external\"", text);
            Assert.Contains("bell = false", text);
            Assert.Equal("Local", config.FontFamily);
            Assert.Equal("local", config.Environment["SAME"]);
            Assert.Equal("local", config.Colors["same"]);
            config.FontFamily = "External";
            config.Environment["SAME"] = "external";
            config.Colors["same"] = "external";
            watcher.Save();
            Assert.Empty(config.ConfigurationConflicts);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void WindowSizeSavesOnlyItsFieldsAndNeverOverwritesExternalSettingsOrLocalEdits()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-watch-");
        try
        {
            var path = Path.Combine(directory.FullName, "main.toml");
            File.WriteAllText(path, "[font]\nfamily = 'Initial'\n[window]\nwidth = 900\nheight = 650\n");
            var config = TerminalConfiguration.Load(path);
            using var watcher = new TerminalConfigurationWatcher(config, path);
            config.FontFamily = "Unsaved";
            config.VerticalTabs = true;
            File.WriteAllText(path, "[font]\nfamily = 'External'\n[window]\nwidth = 950\nheight = 700\n");
            watcher.SaveWindowSize(1000, 750);
            var text = File.ReadAllText(path);
            Assert.Contains("family = 'External'", text);
            Assert.DoesNotContain("vertical", text);
            Assert.Contains("width = 950", text);
            Assert.Contains("height = 700", text);
            Assert.Equal("Unsaved", config.FontFamily);
            Assert.True(config.VerticalTabs);
            Assert.Equal(950, config.Width);
            watcher.SaveWindowSize(1050, 800);
            Assert.Equal(1050, TerminalConfiguration.Load(path).Width);
            Assert.Equal(800, TerminalConfiguration.Load(path).Height);
            Assert.Equal("External", TerminalConfiguration.Load(path).FontFamily);
            Assert.False(TerminalConfiguration.Load(path).VerticalTabs);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void CycleIsIgnoredAndLocalProfileFieldsDoNotHideExternalProfileFields()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-watch-");
        try
        {
            var path = Path.Combine(directory.FullName, "main.toml");
            var import = Path.Combine(directory.FullName, "shared.toml");
            File.WriteAllText(path, "imports = ['shared.toml']\n[[profiles]]\nname = 'Build'\nshell = 'old'\n");
            File.WriteAllText(import, "imports = ['main.toml']\n[font]\nsize = 21\n");
            var config = TerminalConfiguration.Load(path);
            using var watcher = new TerminalConfigurationWatcher(config, path);
            config.Profiles[0].Shell = "local";
            File.WriteAllText(import, "imports = ['main.toml']\n[font]\nsize = 25\n");
            Assert.True(watcher.Reload());
            Assert.Equal(25, config.FontSize);
            Assert.Equal("local", config.Profiles[0].Shell);
            File.WriteAllText(path, "imports = ['shared.toml']\n[[profiles]]\nname = 'Build'\nshell = 'external'\nargs = ['new']\n");
            Assert.True(watcher.Reload());
            Assert.Equal("local", config.Profiles[0].Shell);
            Assert.Equal(["new"], config.Profiles[0].Arguments);
            watcher.Save();
            Assert.Contains("shell = 'external'", File.ReadAllText(path));
            Assert.Contains("args = ['new']", File.ReadAllText(path));
            Assert.Equal("local", config.Profiles[0].Shell);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task RapidEditsAreDebouncedAndSaveDetectsUnprocessedExternalConflicts()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-watch-");
        try
        {
            var path = Path.Combine(directory.FullName, "main.toml");
            File.WriteAllText(path, "[font]\nfamily = 'Initial'\n[colors]\ntheme = 'one'\ntheme_mode = 'dark'\n");
            var config = TerminalConfiguration.Load(path);
            using var watcher = new TerminalConfigurationWatcher(config, path, 120);
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var notifications = 0;
            watcher.Changed += () => { Interlocked.Increment(ref notifications); changed.TrySetResult(); };
            File.WriteAllText(path, "[font]\nfamily = 'Intermediate'\n");
            await Task.Delay(20);
            File.WriteAllText(path, "[font]\nfamily = 'Final'\n[colors]\ntheme = 'solarized'\ntheme_mode = 'light'\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watcher.Reload());
            Assert.Equal("Final", config.FontFamily);
            Assert.Equal(TerminalThemeIds.SolarizedLight, config.Theme);
            await Task.Delay(200);
            Assert.Equal(1, notifications);
            config.FontFamily = "Local";
            config.SetTheme(TerminalThemeIds.Light);
            File.WriteAllText(path, "[font]\nfamily = 'External'\n[colors]\ntheme = 'midnight'\ntheme_mode = 'dark'\n");
            config.Save(path);
            Assert.Equal("Local", config.FontFamily);
            Assert.Equal(TerminalThemeIds.Light, config.Theme);
            Assert.Contains("font.family", config.ConfigurationConflicts);
            Assert.Contains("colors.theme", config.ConfigurationConflicts);
            var disk = TerminalConfiguration.Load(path);
            Assert.Equal("External", disk.FontFamily);
            Assert.Equal(TerminalThemeIds.Midnight, disk.Theme);
        }
        finally { directory.Delete(true); }
    }
}
