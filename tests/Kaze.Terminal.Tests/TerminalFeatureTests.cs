namespace Kaze.Terminal.Tests;

using System.Formats.Tar;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using Kaze.Terminal.VT;

public sealed class TerminalFeatureTests
{
    [Fact]
    public void SearchIncludesHistoryAndHonorsOptions()
    {
        var buffer = new TerminalBuffer(12, 2);
        buffer.Write("History\r\nTarget 42\r\nlast");
        buffer.Scroll(1);
        var search = new TerminalSearch { Query = "history" };
        search.Find(buffer);
        Assert.Equal(new TerminalMatch(-1, 0, 7), Assert.Single(search.Matches));
        search.Query = "target";
        search.MatchCase = true;
        search.Find(buffer);
        Assert.Empty(search.Matches);
        search.Query = @"Target \d+";
        search.RegexMode = true;
        search.Find(buffer);
        Assert.Equal(new TerminalMatch(0, 0, 9), Assert.Single(search.Matches));
        search.Query = "t";
        search.MatchCase = false;
        search.RegexMode = false;
        search.Find(buffer);
        Assert.True(search.Matches.Count >= 2);
        Assert.Equal(search.Matches[0], search.Next());
        Assert.Equal(search.Matches[1], search.Next());
    }

    [Fact]
    public void LayoutSplitsFocusesSwapsAndPreservesSessions()
    {
        using var layout = new TerminalLayout();
        var tab = layout.Add(shell: "missing-shell");
        var first = tab.Active!;
        var second = layout.Split(tab, true, shell: "missing-shell");
        var third = layout.Split(tab, false, shell: "missing-shell");
        Assert.Equal(3, tab.Panes().Count());
        layout.Focus(tab, first);
        layout.NextPane(tab);
        Assert.Same(second, tab.Active);
        layout.Swap(tab);
        Assert.Same(second, tab.Active);
        layout.ClosePane(tab, first);
        Assert.Equal(2, tab.Panes().Count());
        layout.ClosePane(tab, second);
        Assert.Same(third, tab.Active);
        Assert.Single(tab.Panes());
    }

    [Fact]
    public void ConfigurationAndWorkspaceSurviveRoundTrip()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-terminal-");
        try
        {
            var config = new TerminalConfiguration { Theme = "light", FontSize = 19, Profiles = [new TerminalProfile { Name = "Test", Shell = "shell" }] };
            var path = Path.Combine(directory.FullName, "config.toml");
            config.Save(path);
            var loaded = TerminalConfiguration.Load(path);
            Assert.Equal("light", loaded.Theme);
            Assert.Equal(19, loaded.FontSize);
            Assert.Equal("Test", loaded.Profile()?.Name);
            using var layout = new TerminalLayout();
            var tab = layout.Add(shell: "missing-shell", title: "Name", group: "Group", pinned: true);
            layout.Split(tab, true, shell: "missing-shell");
            var state = TerminalWorkspaceState.Capture(layout);
            var workspace = Path.Combine(directory.FullName, "workspace.json");
            state.Save(workspace);
            var restored = TerminalWorkspaceState.Load(workspace);
            Assert.NotNull(restored);
            Assert.Equal("Group", restored.Tabs[0].Group);
            Assert.True(restored.Tabs[0].Pinned);
            Assert.NotNull(restored.Tabs[0].Root?.Second);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void LegacyJsonSettingsAreNotReadOrWritten()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-config-");
        try
        {
            var path = Path.Combine(directory.FullName, "terminal.json");
            const string legacy = """{"Theme":"light","FontSize":24}""";
            File.WriteAllText(path, legacy);
            var error = Assert.Throws<ArgumentException>(() => TerminalConfiguration.Load(path));
            Assert.Contains(TerminalStrings.ConfigurationRequiresToml, error.Message);
            Assert.Throws<ArgumentException>(() => new TerminalConfiguration().Save(path));
            Assert.Equal(legacy, File.ReadAllText(path));
            var missing = Path.Combine(directory.FullName, "missing.JSON");
            Assert.Throws<ArgumentException>(() => TerminalConfiguration.Load(missing));
            Assert.Throws<ArgumentException>(() => new TerminalConfiguration().Save(missing));
            Assert.False(File.Exists(missing));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void KazeConfigurationUsesTheSharedPathAndReadsNativeSettings()
    {
        var expected = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "kazeterm", "kazeterm.toml")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "kazeterm", "kazeterm.toml");
        Assert.Equal(expected, TerminalConfiguration.ConfigurationPath);
        var directory = Directory.CreateTempSubdirectory("kaze-config-");
        try
        {
            var path = Path.Combine(directory.FullName, "kazeterm.toml");
            const string text = """
                # shared
                version = "20261031.2"
                imports = []
                [font]
                family = "Consolas"
                size = 19.5 # size
                [window]
                width = 900.0
                height = 650.0
                restore_workspace = false
                key_debug_mode = true
                [tab]
                vertical = true
                close_on_last = false
                [terminal]
                scrollback_lines = 2100
                copy_on_select = true
                focus_terminal_on_hover = true
                minimap_enabled = true
                working_directory = "work"
                default_profile = "Build"
                [terminal.env]
                EXAMPLE = "value"
                [cursor]
                shape = "beam"
                blink = false
                [notification]
                enabled = true
                [auto_update]
                check = "once_a_day"
                [colors]
                theme = "kanagawa"
                theme_mode = "dark"
                [keybindings]
                ctrl-shift-f8 = "new_tab"
                alt-shift-equal = "split_vertical"
                alt-shift-minus = "split_horizontal"
                ctrl-- = "zoom_out"
                alt-f4 = "quit"
                [[profiles]]
                name = "Build"
                shell = "pwsh"
                args = ["-NoLogo", "-File"]
                working_directory = "build"
                custom = "keep"
                [profiles.env]
                LOCAL = "yes"
                """;
            File.WriteAllText(path, text);
            var config = TerminalConfiguration.Load(path);
            Assert.Equal("kanagawa", config.Theme);
            Assert.Equal("dark", config.ThemeMode);
            Assert.Equal("Consolas", config.FontFamily);
            Assert.Equal(19.5f, config.FontSize);
            Assert.Equal(900, config.Width);
            Assert.Equal(650, config.Height);
            Assert.False(config.RestoreWorkspace);
            Assert.True(config.KeyDebug);
            Assert.True(config.VerticalTabs);
            Assert.False(config.CloseOnLastTab);
            Assert.Equal(2100, config.Scrollback);
            Assert.True(config.CopyOnSelect);
            Assert.True(config.FocusOnHover);
            Assert.True(config.ShowMinimap);
            Assert.Equal("work", config.WorkingDirectory);
            Assert.Equal("Build", config.DefaultProfile);
            Assert.Equal("beam", config.Cursor);
            Assert.False(config.BlinkingCursor);
            Assert.True(config.Notifications);
            Assert.True(config.AutoUpdate);
            Assert.Equal("value", config.Environment["EXAMPLE"]);
            Assert.Equal("Ctrl+Shift+F8", config.KeyBindings[TerminalIds.NewTab]);
            Assert.Equal("Shift+Alt+=", config.KeyBindings[TerminalIds.SplitRight]);
            Assert.Equal("Shift+Alt+-", config.KeyBindings[TerminalIds.SplitDown]);
            Assert.Equal("Ctrl+-", config.KeyBindings[TerminalIds.DecreaseFont]);
            var profile = Assert.Single(config.Profiles);
            Assert.Equal(new[] { "-NoLogo", "-File" }, profile.Arguments);
            Assert.Equal("build", profile.WorkingDirectory);
            Assert.Equal("yes", profile.Environment["LOCAL"]);
            config.Save(path);
            Assert.Equal(text, File.ReadAllText(path));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void ScrollbackModePersistsAndInvalidConfigurationIsReported()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-scrollback-");
        try
        {
            var path = Path.Combine(directory.FullName, "kazeterm.toml");
            var config = TerminalConfiguration.Load(path);
            Assert.Equal(TerminalScrollbackMode.RingBuffer, config.ScrollbackMode);
            config.ScrollbackMode = TerminalScrollbackMode.PageBuffer;
            config.Save(path);
            var root = Tomlyn.Toml.ToModel(File.ReadAllText(path));
            var kaze = Assert.IsType<Tomlyn.Model.TomlTable>(root["kaze"]);
            Assert.Equal("page", kaze["scrollback_mode"]);
            Assert.Equal(TerminalScrollbackMode.PageBuffer, TerminalConfiguration.Load(path).ScrollbackMode);

            config.ScrollbackMode = TerminalScrollbackMode.RingBuffer;
            config.Save(path);
            Assert.Equal(TerminalScrollbackMode.RingBuffer, TerminalConfiguration.Load(path).ScrollbackMode);
            Assert.Throws<ArgumentOutOfRangeException>(() => config.ScrollbackMode = (TerminalScrollbackMode)99);

            using var watcher = new TerminalConfigurationWatcher(config, path);
            File.WriteAllText(path, "[kaze]\nscrollback_mode = 'page-buffer'\n");
            Assert.Equal(TerminalScrollbackMode.PageBuffer, TerminalConfiguration.Load(path).ScrollbackMode);
            Assert.True(watcher.Reload());
            Assert.Equal(TerminalScrollbackMode.PageBuffer, config.ScrollbackMode);
            File.WriteAllText(path, "[kaze]\nscrollback_mode = 'invalid'\n");
            var error = Assert.Throws<IOException>(() => TerminalConfiguration.Load(path));
            Assert.Contains("kaze.scrollback_mode", error.Message);
            Assert.True(watcher.Reload());
            Assert.Contains("kaze.scrollback_mode", watcher.Error);
            Assert.Equal(TerminalScrollbackMode.PageBuffer, config.ScrollbackMode);
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-12345678)]
    public void NonpositiveScrollbackPersistsForPageAndRingModes(int limit)
    {
        var directory = Directory.CreateTempSubdirectory("kaze-unlimited-scrollback-");
        try
        {
            var path = Path.Combine(directory.FullName, "kazeterm.toml");
            File.WriteAllText(path, $"[terminal]\nscrollback_lines = {limit}\n[kaze]\nscrollback_mode = 'page'\n");
            var config = TerminalConfiguration.Load(path);
            Assert.Equal(limit, config.Scrollback);
            Assert.Equal(TerminalScrollbackMode.PageBuffer, config.ScrollbackMode);
            config.Save(path);
            config = TerminalConfiguration.Load(path);
            Assert.Equal(limit, config.Scrollback);
            Assert.Equal(TerminalScrollbackMode.PageBuffer, config.ScrollbackMode);

            config.ScrollbackMode = TerminalScrollbackMode.RingBuffer;
            config.Save(path);
            config = TerminalConfiguration.Load(path);
            Assert.Equal(limit, config.Scrollback);
            Assert.Equal(TerminalScrollbackMode.RingBuffer, config.ScrollbackMode);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void KazeConfigurationPreservesUnknownSettingsCommentsAndOnlyWritesEdits()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-config-");
        try
        {
            var path = Path.Combine(directory.FullName, "kazeterm.toml");
            File.WriteAllText(path, """
                # header
                version = "custom-version"
                imports = ["missing.toml"] # import
                [font]
                size = 18 # size comment
                ui_size = 20
                [terminal]
                kernel = "vte"
                [terminal.env]
                OLD = "old" # env comment
                [colors]
                theme = "kanagawa"
                theme_mode = "dark"
                minimum_contrast = 41
                [keybindings]
                alt-f4 = "quit" # quit comment
                ctrl-f8 = "new_tab"
                ctrl-f9 = "new_tab"
                [[profiles]]
                name = "Build"
                shell = "pwsh"
                custom = "keep"
                [profiles.env]
                OLD = "old"
                """);
            var config = TerminalConfiguration.Load(path);
            Assert.Equal(4.1f, config.MinimumContrast);
            config.FontSize = 23;
            config.Environment.Remove("OLD");
            config.Environment["WITH.DOT"] = "x=y";
            config.KeyBindings[TerminalIds.NewTab] = "Ctrl+F10";
            config.Profiles[0].Environment.Remove("OLD");
            config.Profiles[0].Environment["NEW"] = "new";
            config.Save(path);
            var written = File.ReadAllText(path);
            Assert.Contains("# header", written);
            Assert.Contains("# size comment", written);
            Assert.Contains("# import", written);
            Assert.Contains("# quit comment", written);
            Assert.Contains("\"custom-version\"", written);
            Assert.Contains("\"missing.toml\"", written);
            Assert.Contains("ui_size = 20", written);
            Assert.Contains("kernel = \"vte\"", written);
            Assert.Contains("minimum_contrast = 41", written);
            Assert.Contains("custom = \"keep\"", written);
            Assert.Contains("alt-f4 = \"quit\"", written);
            Assert.DoesNotContain("OLD", written);
            var root = Tomlyn.Toml.ToModel(written);
            Assert.Equal(23d, root["font"] is Tomlyn.Model.TomlTable font ? font["size"] : null);
            var loaded = TerminalConfiguration.Load(path);
            Assert.Equal("kanagawa", loaded.Theme);
            Assert.Equal("x=y", loaded.Environment["WITH.DOT"]);
            Assert.Equal("new", loaded.Profiles[0].Environment["NEW"]);
            Assert.Equal("Ctrl+F10", loaded.KeyBindings[TerminalIds.NewTab]);
            Assert.Contains("ctrl-f8 = \"new_tab\"", written);
            Assert.DoesNotContain("ctrl-f9", written);
            config.KeyBindings[TerminalIds.NewTab] = "";
            config.Save(path);
            Assert.DoesNotContain("ctrl-f10", File.ReadAllText(path));
            Assert.DoesNotContain("ctrl-f8", File.ReadAllText(path));
            Assert.Contains("ctrl-shift-t = \"noop\"", File.ReadAllText(path));
            config.KeyBindings.Clear();
            config.Save(path);
            Assert.DoesNotContain("ctrl-shift-t", File.ReadAllText(path));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void KazeConfigurationHandlesImportsLegacyBindingsAndThemeModes()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-config-");
        try
        {
            var path = Path.Combine(directory.FullName, "kazeterm.toml");
            var import = Path.Combine(directory.FullName, "shared.toml");
            File.WriteAllText(import, """
                [font]
                size = 20
                [colors]
                theme = "solarized"
                theme_mode = "light"
                [keybindings]
                copy = ["ctrl-f8", "ctrl-f9"]
                noop = "ctrl-shift-t"
                quit = "alt-f4"
                """);
            var imported = File.ReadAllText(import);
            File.WriteAllText(path, """
                imports = ["shared.toml"]
                [font]
                size = 18
                [terminal]
                scrollback_lines = 1000
                [keybindings]
                ctrl-f10 = "paste"
                """);
            var config = TerminalConfiguration.Load(path);
            Assert.Equal(20, config.FontSize);
            Assert.Equal(TerminalThemeIds.SolarizedLight, config.Theme);
            Assert.Equal("Ctrl+F9", config.KeyBindings[TerminalIds.Copy]);
            Assert.Equal("", config.KeyBindings[TerminalIds.NewTab]);
            config.Scrollback = 2000;
            config.Save(path);
            Assert.Equal(imported, File.ReadAllText(import));
            var root = Tomlyn.Toml.ToModel(File.ReadAllText(path));
            Assert.Equal(18L, root["font"] is Tomlyn.Model.TomlTable font ? font["size"] : null);
            Assert.Equal("solarized-light", config.Theme);
            config.SetTheme(TerminalThemeIds.Light);
            config.Save(path);
            var written = File.ReadAllText(path);
            Assert.Contains("theme = \"one\"", written);
            Assert.Contains("theme_mode = \"light\"", written);
            Assert.Contains("ctrl-f10 = \"paste\"", written);
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData("one-dark", "dark", TerminalThemeIds.OneDark, "dark")]
    [InlineData("one-dark", "light", TerminalThemeIds.OneLight, "light")]
    [InlineData("one-dark", "system", TerminalThemeIds.OneDark, "system")]
    [InlineData("one-light", null, TerminalThemeIds.OneLight, "light")]
    [InlineData("one-dark-light", null, TerminalThemeIds.OneLight, "light")]
    [InlineData("kanagawa", "dark", TerminalThemeIds.Kanagawa, "dark")]
    [InlineData("kanagawa", "light", TerminalThemeIds.KanagawaLight, "light")]
    [InlineData("kanagawa", "system", TerminalThemeIds.Kanagawa, "system")]
    [InlineData("kanagawa-light", null, TerminalThemeIds.KanagawaLight, "light")]
    [InlineData("one", "dark", TerminalThemeIds.Dark, "dark")]
    [InlineData("one", "light", TerminalThemeIds.Light, "light")]
    public void KazeThemeFamiliesPreserveModesAndRoundTrip(string theme, string? mode, string expected, string savedMode)
    {
        var directory = Directory.CreateTempSubdirectory("kaze-theme-");
        try
        {
            var path = Path.Combine(directory.FullName, "kazeterm.toml");
            var modeLine = mode is null ? "" : $"\ntheme_mode = '{mode}'";
            var text = $"# keep\n[colors]\ntheme = '{theme}'{modeLine}\n";
            File.WriteAllText(path, text);
            var config = TerminalConfiguration.Load(path);
            Assert.Equal(expected, config.Theme);
            Assert.Equal(mode, config.ThemeMode);
            config.Save(path);
            Assert.Equal(text, File.ReadAllText(path));

            if (theme is "one-light" or "one-dark-light" or "kanagawa-light")
            {
                config.SetTheme(TerminalThemeIds.Dark);
                config.Save(path);
            }
            config.SetTheme(expected);
            config.Save(path);
            var root = Tomlyn.Toml.ToModel(File.ReadAllText(path));
            var colors = Assert.IsType<Tomlyn.Model.TomlTable>(root["colors"]);
            var family = expected switch
            {
                TerminalThemeIds.OneDark or TerminalThemeIds.OneLight => "one-dark",
                TerminalThemeIds.Kanagawa or TerminalThemeIds.KanagawaLight => "kanagawa",
                _ => "one"
            };
            Assert.Equal(family, colors["theme"]);
            Assert.Equal(savedMode == "system" ? "dark" : savedMode, colors["theme_mode"]);
            Assert.Equal(expected, TerminalConfiguration.Load(path).Theme);
            Assert.Contains("# keep", File.ReadAllText(path));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void KazeThemeFamilyModeReloadsAndSavesAfterSwitchingVariants()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-theme-");
        try
        {
            var path = Path.Combine(directory.FullName, "kazeterm.toml");
            var import = Path.Combine(directory.FullName, "theme.toml");
            File.WriteAllText(path, "imports = ['theme.toml']\n");
            File.WriteAllText(import, "[colors]\ntheme = 'one-dark'\ntheme_mode = 'dark'\n");
            var config = TerminalConfiguration.Load(path);
            using var watcher = new TerminalConfigurationWatcher(config, path);
            File.WriteAllText(import, "[colors]\ntheme = 'one-dark'\ntheme_mode = 'light'\n");
            Assert.True(watcher.Reload());
            Assert.Equal(TerminalThemeIds.OneLight, config.Theme);
            Assert.Equal("light", config.ThemeMode);
            config.SetTheme(TerminalThemeIds.Kanagawa);
            watcher.Save();
            var colors = Assert.IsType<Tomlyn.Model.TomlTable>(Tomlyn.Toml.ToModel(File.ReadAllText(path))["colors"]);
            Assert.Equal("kanagawa", colors["theme"]);
            Assert.Equal("dark", colors["theme_mode"]);
            Assert.Equal("[colors]\ntheme = 'one-dark'\ntheme_mode = 'light'\n", File.ReadAllText(import));
            File.WriteAllText(import, "[colors]\ntheme = 'kanagawa'\ntheme_mode = 'light'\n");
            Assert.True(watcher.Reload());
            Assert.Equal(TerminalThemeIds.KanagawaLight, TerminalConfiguration.Load(path).Theme);
            config.SetTheme(TerminalThemeIds.KanagawaLight);
            watcher.Save();
            Assert.Equal(TerminalThemeIds.KanagawaLight, config.Theme);
            Assert.Equal("light", config.ThemeMode);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void KazeConfigurationCreatesTomlAndPreservesConcurrentExternalEdits()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-config-");
        try
        {
            var path = Path.Combine(directory.FullName, "new.toml");
            var config = new TerminalConfiguration { FontSize = 22, Theme = "custom-theme", Profiles = [new TerminalProfile { Name = "Shell", Shell = "pwsh", Arguments = ["-NoLogo"] }] };
            config.Save(path);
            var model = Tomlyn.Toml.ToModel(File.ReadAllText(path));
            Assert.Equal("20261031.2", model["version"]);
            Assert.Equal("custom-theme", model["colors"] is Tomlyn.Model.TomlTable colors ? colors["theme"] : null);
            var loaded = TerminalConfiguration.Load(path);
            Assert.Equal("custom-theme", loaded.Theme);
            Assert.Equal("pwsh", loaded.Profiles[0].Shell);
            Assert.Equal(new[] { "-NoLogo" }, loaded.Profiles[0].Arguments);
            File.AppendAllText(path, "\n[external]\nkeep = 42\n");
            loaded.FontSize = 25;
            loaded.Save(path);
            Assert.Contains("keep = 42", File.ReadAllText(path));
            Assert.Equal(25, TerminalConfiguration.Load(path).FontSize);
            Assert.Equal("custom-theme", TerminalConfiguration.Load(path).Theme);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void ProtocolsTrackStatusDirectoryAndClipboard()
    {
        var buffer = new TerminalBuffer();
        string? response = null;
        buffer.Response += value => response = value;
        buffer.Write("\u001b]7501;state=working:id=task:progress=42:app=cargo\u001b\\");
        Assert.Equal(42, buffer.Protocols.Statuses["task"].Progress);
        buffer.Write("\u001b]7501;?\u001b\\");
        Assert.Contains("working", response);
        buffer.Write("\u001b]52;c;" + Convert.ToBase64String(Encoding.UTF8.GetBytes("clipboard")) + "\u001b\\");
        Assert.Equal("clipboard", buffer.Protocols.Clipboard);
        buffer.Write("\u001b]7;file:///tmp/project\u001b\\");
        Assert.Equal("/tmp/project", buffer.Protocols.WorkingDirectory?.Replace('\\', '/'));
        buffer.Write("\u001b]7501;state=clear:id=task\u001b\\");
        Assert.Empty(buffer.Protocols.Statuses);
        buffer.Write("\u001b[?1006h");
        Assert.True(buffer.SgrMouse);
        Assert.False(buffer.ApplicationMouse);
        buffer.Write("\u001b[?1000h");
        Assert.True(buffer.ApplicationMouse);
        buffer.Write("\u001b]8;;https://example.com\u001b\\x");
        Assert.Equal("https://example.com", buffer.GetCell(0, 0).Hyperlink);
    }

    [Fact]
    public async Task ProfileEnvironmentReachesTheShell()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return;
        var shell = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
        var args = OperatingSystem.IsWindows() ? new[] { "/d", "/c", "echo %KAZE_FEATURE_TEST%" } : new[] { "-c", "echo $KAZE_FEATURE_TEST" };
        using var session = new TerminalSession(environment: new Dictionary<string, string> { ["KAZE_FEATURE_TEST"] = "ENV_OK" });
        var text = new StringBuilder();
        session.Output += data => text.Append(Encoding.UTF8.GetString(data));
        var exited = new TaskCompletionSource();
        session.Exited += _ => exited.TrySetResult();
        session.Start(shell, args);
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("ENV_OK", text.ToString());
    }

    [Fact]
    public void KittyGraphicsDecodeChunkPlaceDeleteAndQuery()
    {
        var buffer = new TerminalBuffer();
        var response = new List<string>();
        buffer.Response += response.Add;
        var data = Convert.ToBase64String([255, 0, 0, 128]);
        buffer.Write("\u001b_Ga=T,i=7,p=2,s=1,v=1,c=2,r=3,C=1,m=1;" + data[..4] + "\u001b\\");
        Assert.Null(buffer.Graphics.Image(7));
        buffer.Write("\u001b_Gm=0;" + data[4..] + "\u001b\\");
        Assert.Equal(new byte[] { 255, 0, 0, 128 }, buffer.Graphics.Image(7)!.Pixels);
        var placement = Assert.Single(buffer.Graphics.Placements);
        Assert.Equal((7, 2, 2, 3), (placement.Id, placement.Placement, placement.Columns, placement.Rows));
        Assert.Equal(0, buffer.CursorY);
        buffer.Write("\u001b_Ga=q,i=8,s=1,v=1;" + data + "\u001b\\");
        Assert.Null(buffer.Graphics.Image(8));
        Assert.Contains(response, value => value.Contains("i=8") && value.Contains("OK"));
        buffer.Write("\u001b_Ga=d,d=i,i=7,p=2\u001b\\");
        Assert.Empty(buffer.Graphics.Placements);
        Assert.NotNull(buffer.Graphics.Image(7));
    }

    [Theory]
    [InlineData("", 20, 10)]
    [InlineData(",C=0", 20, 10)]
    [InlineData(",C=1", 0, 0)]
    public void KittyPlacementMovesRightAndDownUnlessCursorMovementIsDisabled(string policy, int columns, int rows)
    {
        var buffer = new TerminalBuffer(80, 24);
        buffer.Write("\u001b[3;5H");
        var data = Convert.ToBase64String([255, 0, 0, 255]);
        buffer.Write("\u001b_Ga=T,f=32,s=1,v=1,c=20,r=10,i=42,q=2" + policy + ";" + data + "\u001b\\");

        var placement = Assert.Single(buffer.Graphics.Placements);
        Assert.Equal((4, 2), (placement.Column, placement.Row));
        Assert.Equal((4 + columns, 2 + rows), (buffer.CursorX, buffer.CursorY));
    }

    [Fact]
    public void KittyPlacementReservesInferredCellsAndScrollsWithTheCursor()
    {
        var buffer = new TerminalBuffer(40, 8);
        buffer.Graphics.SetCellSize(10, 20);
        var data = Convert.ToBase64String(new byte[12 * 15 * 4]);
        buffer.Write("\u001b_Ga=T,f=32,s=12,v=15,i=42,q=2;" + data + "\u001b\\");
        Assert.Equal((2, 1), (buffer.CursorX, buffer.CursorY));
        buffer.Write("\u001b_Ga=T,f=32,s=12,v=15,c=3,i=43,q=2;" + data + "\u001b\\");
        Assert.Equal((5, 3), (buffer.CursorX, buffer.CursorY));
        buffer.Write("\u001b_Ga=T,f=32,s=12,v=15,r=2,i=44,q=2;" + data + "\u001b\\");
        Assert.Equal((9, 5), (buffer.CursorX, buffer.CursorY));

        buffer.Write("\u001b[8;3H");
        buffer.Write("\u001b_Ga=T,f=32,s=1,v=1,c=3,r=4,i=45,q=2;" + Convert.ToBase64String([255, 0, 0, 255]) + "\u001b\\");
        Assert.Equal((5, 7), (buffer.CursorX, buffer.CursorY));
        Assert.Equal(3, buffer.Graphics.Placements.Single(value => value.Id == 45).Row);
        Assert.Equal(4, buffer.ScrollbackCount);
    }

    [Fact]
    public void KittyRepeatedAnonymousImagesKeepTheirPlacements()
    {
        var buffer = new TerminalBuffer(80, 24);
        var data = Convert.ToBase64String([255, 0, 0, 255]);
        var command = "\u001b_Ga=T,f=32,s=1,v=1,c=8,r=3,q=2;" + data + "\u001b\\";
        buffer.Write(command + "\r\n" + command);

        var placements = buffer.Graphics.Placements;
        Assert.Equal(2, placements.Count);
        Assert.NotEqual(placements[0].Id, placements[1].Id);
        Assert.Equal(new[] { 0, 4 }, placements.Select(value => value.Row));
        Assert.All(placements, value => Assert.NotNull(buffer.Graphics.Image(value.Id)));
    }

    [Fact]
    public void KittyPlacementReusesNamedImagesButRetransmissionReplacesTheirPlacements()
    {
        var buffer = new TerminalBuffer(80, 24);
        var data = Convert.ToBase64String([255, 0, 0, 255]);
        var command = "\u001b_Ga=T,f=32,s=1,v=1,c=8,r=3,i=42,q=2;" + data + "\u001b\\";
        buffer.Write(command + "\r\n");
        buffer.Write("\u001b_Ga=p,i=42,c=8,r=3,q=2\u001b\\");
        Assert.Equal(new[] { 0, 4 }, buffer.Graphics.Placements.Select(value => value.Row));
        Assert.All(buffer.Graphics.Placements, value => Assert.Equal(42, value.Id));

        buffer.Write("\r\n" + command);
        Assert.Equal(8, Assert.Single(buffer.Graphics.Placements).Row);
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void KittyPlacementsRespectHistoryEvictionClearingAndResizing(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(10, 2, 3, mode);
        var data = Convert.ToBase64String([255, 0, 0, 255]);
        buffer.Graphics.Command($"a=T,i=1,s=1,v=1,C=1;{data}", 0, 0);
        for (var index = 0; index < 4; index++) buffer.Write("\r\n");
        Assert.Equal(-3, Assert.Single(buffer.Graphics.Placements).Row);
        buffer.Write("\u001b[2J");
        Assert.Equal(-3, Assert.Single(buffer.Graphics.Placements).Row);
        buffer.Write("\r\n");
        Assert.Empty(buffer.Graphics.Placements);
        Assert.NotNull(buffer.Graphics.Image(1));

        buffer.Write("\u001b[H");
        buffer.Graphics.Command("a=p,i=1,C=1", 0, 0);
        for (var index = 0; index < 4; index++) buffer.Write("\r\n");
        Assert.Equal(-3, Assert.Single(buffer.Graphics.Placements).Row);
        buffer.SetScrollbackLimit(1);
        Assert.Empty(buffer.Graphics.Placements);
        buffer.Write("\u001b[H");
        buffer.Graphics.Command("a=p,i=1,C=1", 0, 0);
        buffer.Write("\r\n\r\n");
        Assert.Equal(-1, Assert.Single(buffer.Graphics.Placements).Row);
        buffer.Write("\u001b[3J");
        Assert.Empty(buffer.Graphics.Placements);
        Assert.NotNull(buffer.Graphics.Image(1));
        buffer.Write("\u001b[H");
        buffer.Graphics.Command("a=p,i=1,C=1", 0, 0);
        buffer.Write("\r\n");
        buffer.Write("\u001bc");
        Assert.Empty(buffer.Graphics.Placements);
        Assert.Null(buffer.Graphics.Image(1));
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer, false)]
    [InlineData(TerminalScrollbackMode.PageBuffer, true)]
    public void KittyPlacementsHonorDisabledAndUnlimitedHistory(TerminalScrollbackMode mode, bool unlimited)
    {
        var buffer = new TerminalBuffer(10, 2, -1, mode);
        buffer.Graphics.Command($"a=T,i=1,s=1,v=1,C=1;{Convert.ToBase64String([255, 0, 0, 255])}", 0, 0);
        for (var index = 0; index < 8; index++) buffer.Write("\r\n");
        if (unlimited) Assert.Equal(-7, Assert.Single(buffer.Graphics.Placements).Row);
        else Assert.Empty(buffer.Graphics.Placements);
        buffer.SetScrollbackLimit(2);
        buffer.Graphics.Command("a=p,i=1,C=1", 0, 0);
        for (var index = 0; index < 8; index++) buffer.Write("\r\n");
        Assert.Empty(buffer.Graphics.Placements);
    }

    [Fact]
    public void KittyAnonymousImagesAreReleasedWithTheirLastPlacementButNamedImagesCanBeReused()
    {
        var buffer = new TerminalBuffer(10, 2, 1);
        var data = Convert.ToBase64String([255, 0, 0, 255]);
        buffer.Graphics.Command($"a=t,s=1,v=1;{data}", 0, 0);
        Assert.Null(buffer.Graphics.Image(-1));
        buffer.Graphics.Command($"a=T,s=1,v=1,C=1;{data}", 0, 0);
        var id = Assert.Single(buffer.Graphics.Placements).Id;
        Assert.Equal(-2, id);
        buffer.Graphics.Command($"a=T,i=7,s=1,v=1,C=1;{data}", 0, 0);
        buffer.Write("\r\n\r\n");
        Assert.NotNull(buffer.Graphics.Image(id));
        Assert.NotNull(buffer.Graphics.Image(7));
        buffer.Write("\r\n");
        Assert.Null(buffer.Graphics.Image(id));
        Assert.NotNull(buffer.Graphics.Image(7));
        buffer.Graphics.Command("a=p,i=7,C=1", 0, 0);
        Assert.Equal(7, Assert.Single(buffer.Graphics.Placements).Id);
        buffer.Graphics.Dispose();
        Assert.Empty(buffer.Graphics.Placements);
        Assert.Null(buffer.Graphics.Image(7));
        buffer.Graphics.Command($"a=T,i=7,s=1,v=1,C=1;{data}", 0, 0);
        Assert.Null(buffer.Graphics.Image(7));
    }

    [Fact]
    public void KittyRejectsInvalidChunksAndKeepsNamedImages()
    {
        var graphics = new TerminalGraphics();
        graphics.Command("i=12,s=1,v=1;" + Convert.ToBase64String([1, 2, 3, 255]), 0, 0);
        graphics.Command("i=12,s=2,v=1;" + Convert.ToBase64String([1, 2, 3, 255]), 0, 0);
        Assert.Equal(1, graphics.Image(12)!.Width);
        graphics.Command("i=4,m=1;AAAA", 0, 0);
        graphics.Command("i=7,m=0;AAAA", 0, 0);
        Assert.Null(graphics.Image(4));
    }

    [Fact]
    public void KittyPngDecodesFilterAndRgb()
    {
        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string type, byte[] bytes)
        {
            var length = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            png.Write(length);
            png.Write(Encoding.ASCII.GetBytes(type)); png.Write(bytes);
            png.Write(new byte[4]);
        }
        Chunk("IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0]);
        using var compressed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.SmallestSize, true)) zlib.Write([0, 12, 34, 56]);
        Chunk("IDAT", compressed.ToArray()); Chunk("IEND", []);
        var graphics = new TerminalGraphics();
        graphics.Command("i=5,f=100;" + Convert.ToBase64String(png.ToArray()), 0, 0);
        Assert.Equal(new byte[] { 12, 34, 56, 255 }, graphics.Image(5)!.Pixels);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task KittyPowerShellConsoleOutputReachesTheTerminalAndPlacesTheImage(bool direct, bool interactive)
    {
        if (!OperatingSystem.IsWindows()) return;
        var shell = TerminalSession.DefaultShell();
        if (!Path.GetFileNameWithoutExtension(shell).Equals("pwsh", StringComparison.OrdinalIgnoreCase)) return;
        var text = "$e + '_Ga=T,f=32,s=2,v=2,c=20,r=10,i=42,q=2;' + '/wAA/wD/AP8AAP////8A/w==' + $e + '\\'";
        var write = direct
            ? "$out=[Console]::OpenStandardOutput(); $data=[Text.Encoding]::UTF8.GetBytes(" + text + "); $out.Write($data,0,$data.Length); $out.Flush()"
            : "[Console]::Write(" + text + ")";
        var command = "$e=[char]27; [Console]::Write('BEGIN'); " + write + "; [Console]::Write('END')";
        using var session = new TerminalSession();
        var output = new List<byte>();
        var prompt = new StringBuilder();
        var commandSent = false;
        var promptRow = -1;
        var imageRow = -1;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var returned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Output += data =>
        {
            lock (output)
            {
                output.AddRange(data);
                var raw = Encoding.UTF8.GetString(output.ToArray());
                if (interactive && !commandSent && raw.Contains("PS ", StringComparison.Ordinal)) ready.TrySetResult();
                if (commandSent)
                {
                    prompt.Append(Encoding.UTF8.GetString(data));
                    if (prompt.ToString().Contains("\r\nPS ", StringComparison.Ordinal))
                    {
                        promptRow = session.Buffer.CursorY;
                        imageRow = session.Buffer.Graphics.Placements.Single(value => value.Id == 42).Row;
                        returned.TrySetResult();
                    }
                }
            }
        };
        session.Exited += _ => exited.TrySetResult();
        session.Start(shell, interactive ? ["-NoLogo", "-NoProfile"] : ["-NoLogo", "-NoProfile", "-Command", command]);
        if (interactive)
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
            lock (output) commandSent = true;
            session.Write(command + "\r");
            await returned.Task.WaitAsync(TimeSpan.FromSeconds(10));
            session.Write("exit\r");
        }
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(10));
        string raw;
        lock (output) raw = Encoding.UTF8.GetString(output.ToArray());

        Assert.Contains("BEGIN", raw);
        Assert.Contains("END", raw);
        Assert.True(raw.Contains("\u001b_Ga=T", StringComparison.Ordinal), $"raw: {raw.Replace("\u001b", "<ESC>").Replace("\r", "<CR>").Replace("\n", "<LF>")} hex:{Convert.ToHexString(Encoding.UTF8.GetBytes(raw))}");
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 0, 255 }, session.Buffer.Graphics.Image(42)!.Pixels);
        Assert.Single(session.Buffer.Graphics.Placements);
        if (interactive) Assert.True(promptRow > imageRow + 10, $"Prompt row {promptRow} overlaps image at row {imageRow}");
    }

    [Fact]
    public async Task KittyPowerShellRepeatingTheAnonymousSampleKeepsBothImages()
    {
        if (!OperatingSystem.IsWindows()) return;
        var shell = TerminalSession.DefaultShell();
        if (!Path.GetFileNameWithoutExtension(shell).Equals("pwsh", StringComparison.OrdinalIgnoreCase)) return;
        using var session = new TerminalSession();
        session.Buffer.Resize(160, 48);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var returned = new[] { new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var output = new List<byte>();
        var commands = 0;
        var prompt = new StringBuilder();
        session.Output += data =>
        {
            lock (output)
            {
                output.AddRange(data);
                var raw = Encoding.UTF8.GetString(output.ToArray());
                if (commands == 0 && raw.Contains("PS ", StringComparison.Ordinal)) ready.TrySetResult();
                if (commands > 0)
                {
                    prompt.Append(Encoding.UTF8.GetString(data));
                    if (prompt.ToString().Contains("\r\nPS ", StringComparison.Ordinal)) returned[commands - 1].TrySetResult();
                }
            }
        };
        session.Exited += _ => exited.TrySetResult();
        session.Start(shell, ["-NoLogo", "-NoProfile"]);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var command = "[Console]::Write([char]27 + '_Ga=T,f=32,s=2,v=2,c=20,r=10,q=2;/wAA/wD/AP8AAP////8A/w==' + [char]27 + '\\')";
        lock (output) commands = 1;
        session.Write(command + "\r");
        await returned[0].Task.WaitAsync(TimeSpan.FromSeconds(10));
        lock (output) { commands = 2; prompt.Clear(); }
        session.Write(command + "\r");
        await returned[1].Task.WaitAsync(TimeSpan.FromSeconds(10));
        var placements = session.Buffer.Graphics.Placements;
        session.Write("exit\r");
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(2, placements.Count);
        Assert.NotEqual(placements[0].Id, placements[1].Id);
        Assert.True(placements[1].Row - placements[0].Row >= 11);
        Assert.Equal(0, placements[0].Column);
        Assert.Equal(0, placements[1].Column);
        Assert.All(placements, value => Assert.NotNull(session.Buffer.Graphics.Image(value.Id)));
    }

    [Fact]
    public void KittyAnimationFramesComposeEditAndDelete()
    {
        using var graphics = new TerminalGraphics(false);
        graphics.Command("i=10,s=2,v=1,f=24;" + Convert.ToBase64String([255, 0, 0, 0, 0, 255]), 0, 0);
        var green = Convert.ToBase64String([0, 255, 0, 128]);
        graphics.Command("a=f,i=10,s=1,v=1,x=1,c=1,z=25;" + green, 0, 0);
        Assert.Equal(2, graphics.FrameCount(10));
        graphics.Command("a=a,i=10,c=2", 0, 0);
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 128, 127, 255 }, graphics.Image(10)!.Pixels);
        graphics.Command("a=f,i=10,s=1,v=1,x=1,r=2,C=1;" + green, 0, 0);
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 255, 0, 128 }, graphics.Image(10)!.Pixels);
        graphics.Command("a=f,i=10,s=1,v=1,c=2,C=1;" + Convert.ToBase64String([10, 20, 30, 255]), 0, 0);
        graphics.Command("a=c,i=10,r=2,c=3,x=0,y=0,X=1,Y=0,w=1,h=1,C=1", 0, 0);
        graphics.Command("a=a,i=10,c=3", 0, 0);
        Assert.Equal(new byte[] { 0, 255, 0, 128, 0, 255, 0, 128 }, graphics.Image(10)!.Pixels);
        graphics.Command("a=d,d=f,i=10", 0, 0);
        Assert.Equal(1, graphics.FrameCount(10));
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 }, graphics.Image(10)!.Pixels);
    }

    [Fact]
    public void KittyAnimationChunksFeatureQueryAndPlayback()
    {
        using var graphics = new TerminalGraphics(false);
        var replies = new List<string>();
        graphics.Response += replies.Add;
        graphics.Command("i=20,s=1,v=1;" + Convert.ToBase64String([255, 0, 0, 255]), 0, 0);
        var green = Convert.ToBase64String([0, 255, 0, 255]);
        graphics.Command("a=f,i=20,s=1,v=1,z=10,m=1;" + green[..4], 0, 0);
        graphics.Command("a=q,i=99,e=f", 0, 0);
        Assert.Contains(replies, value => value.Contains("i=99,e=f;OK"));
        graphics.Command("a=q,i=99,e=f,r=1,X=1,t=s,C=1", 0, 0);
        Assert.Contains(replies, value => value.Contains("e=f") && value.Contains("r=1") && value.Contains("X=1") && value.Contains("t=s") && value.Contains("C=1"));
        graphics.Command("a=q,i=99,e=a,s=3,v=1,c=2", 0, 0);
        Assert.Contains(replies, value => value.Contains("e=a") && value.Contains("s=3") && value.Contains("c=2") && !value.Contains("v="));
        graphics.Command("a=q,e=f", 0, 0);
        Assert.Equal(1, graphics.FrameCount(20));
        graphics.Command("a=f,m=0;" + green[4..], 0, 0);
        Assert.Equal(2, graphics.FrameCount(20));
        graphics.Command("a=f,i=20,s=1,v=1,z=15;" + Convert.ToBase64String([0, 0, 255, 255]), 0, 0);
        graphics.Command("a=a,i=20,s=3,v=2", 0, 0);
        graphics.Advance(0);
        Assert.Equal(2, graphics.Frame(20));
        graphics.Advance(10);
        Assert.Equal(3, graphics.Frame(20));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, graphics.Image(20)!.Pixels);
        graphics.Advance(25);
        Assert.Equal(2, graphics.Frame(20));
        graphics.Advance(30);
        Assert.Equal(2, graphics.Frame(20));
        graphics.Advance(40);
        Assert.Equal(3, graphics.Frame(20));
        graphics.Advance(55);
        Assert.Equal(3, graphics.Frame(20));
        graphics.Command("a=a,i=20,s=1,c=2", 0, 0);
        graphics.Advance(100);
        Assert.Equal(2, graphics.Frame(20));
    }

    [Fact]
    public void KittyAnimationRejectsMissingFrameAndPreservesExistingData()
    {
        using var graphics = new TerminalGraphics(false);
        var replies = new List<string>();
        graphics.Response += replies.Add;
        graphics.Command("i=30,s=1,v=1;" + Convert.ToBase64String([1, 2, 3, 255]), 0, 0);
        graphics.Command("a=f,i=30,r=2,s=1,v=1;" + Convert.ToBase64String([4, 5, 6, 255]), 0, 0);
        Assert.Equal(1, graphics.FrameCount(30));
        Assert.Contains(replies, value => value.Contains("ENOENT"));
        graphics.Command("a=c,i=30,r=1,c=3", 0, 0);
        Assert.Equal(new byte[] { 1, 2, 3, 255 }, graphics.Image(30)!.Pixels);
    }

    [Fact]
    public void KittyGaplessFramesLoadingAndCompositionErrors()
    {
        using var graphics = new TerminalGraphics(false);
        var replies = new List<string>();
        graphics.Response += replies.Add;
        var red = Convert.ToBase64String([255, 0, 0, 255]);
        var green = Convert.ToBase64String([0, 255, 0, 255]);
        var blue = Convert.ToBase64String([0, 0, 255, 255]);
        graphics.Command("i=31,s=2,v=1;" + Convert.ToBase64String([255, 0, 0, 255, 255, 0, 0, 255]), 0, 0);
        graphics.Command("a=f,i=31,s=1,v=1,z=-1;" + green, 0, 0);
        graphics.Command("a=f,i=31,s=1,v=1,x=1,z=10;" + blue, 0, 0);
        graphics.Command("a=a,i=31,s=2,c=2", 0, 0);
        graphics.Advance(0);
        Assert.Equal(3, graphics.Frame(31));
        graphics.Advance(100);
        Assert.Equal(3, graphics.Frame(31));
        graphics.Command("a=f,i=31,s=1,v=1,z=20;" + red, 0, 0);
        graphics.Advance(Environment.TickCount64 + 1000);
        Assert.Equal(4, graphics.Frame(31));
        graphics.Command("a=c,i=31,r=2,c=2,X=0,x=0,w=1,h=1", 0, 0);
        Assert.Contains(replies, value => value.Contains("EINVAL") && value.Contains("overlap"));
        graphics.Command("a=c,i=31,r=2,c=3,X=2,w=1,h=1", 0, 0);
        Assert.Contains(replies, value => value.Contains("EINVAL") && value.Contains("exceeds"));
        graphics.Command("a=c,i=31,r=2,c=2,X=0,x=1,w=1,h=1,C=1", 0, 0);
        Assert.DoesNotContain(replies, value => value.Contains("ENOENT"));
        graphics.Command("a=f,i=31,s=1,v=1,x=2;" + green, 0, 0);
        Assert.Equal(4, graphics.FrameCount(31));
    }

    [Fact]
    public async Task KittyTimerNotifiesBufferAndSessionWhenFramesChange()
    {
        using var session = new TerminalSession();
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Changed += () => { if (session.Buffer.Graphics.Frame(32) == 2) changed.TrySetResult(); };
        var data = Convert.ToBase64String([255, 0, 0, 255]);
        session.Buffer.Write("\u001b_Gi=32,s=1,v=1;" + data + "\u001b\\");
        session.Buffer.Write("\u001b_Ga=f,i=32,s=1,v=1,z=40;" + Convert.ToBase64String([0, 255, 0, 255]) + "\u001b\\");
        session.Buffer.Write("\u001b_Ga=a,i=32,s=3\u001b\\");
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, session.Buffer.Graphics.Image(32)!.Pixels);
    }

    [Fact]
    public void KittySharedMemoryReadsOffsetAndOnlyClosesItsOwnHandle()
    {
        var name = "kaze-kitty-" + Guid.NewGuid().ToString("N");
        var data = new byte[] { 99, 255, 0, 0, 255, 88 };
        if (OperatingSystem.IsWindows())
        {
            using var memory = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(name, data.Length);
            using (var writer = memory.CreateViewStream()) writer.Write(data);
            using var graphics = new TerminalGraphics(false);
            var replies = new List<string>();
            graphics.Response += replies.Add;
            graphics.Command("i=40,s=1,v=1,t=s,S=4,O=1;" + Convert.ToBase64String(Encoding.UTF8.GetBytes(name)), 0, 0);
            Assert.True(graphics.Image(40) is not null, string.Join(" ", replies));
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, graphics.Image(40)!.Pixels);
            using var stillOpen = System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(name);
        }
        else if (OperatingSystem.IsLinux() && Directory.Exists("/dev/shm"))
        {
            var path = "/dev/shm/" + name;
            try
            {
                File.WriteAllBytes(path, data);
                using var graphics = new TerminalGraphics(false);
                var replies = new List<string>();
                graphics.Response += replies.Add;
                var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes("/" + name));
                graphics.Command("i=40,s=1,v=1,t=s,S=4,O=1;" + encoded, 0, 0);
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, graphics.Image(40)!.Pixels);
                Assert.False(File.Exists(path));
                File.WriteAllBytes(path, data);
                graphics.Command("i=43,s=1,v=1,t=s,S=4,O=1;" + Convert.ToBase64String(Encoding.UTF8.GetBytes(name)), 0, 0);
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, graphics.Image(43)!.Pixels);
                Assert.False(File.Exists(path));
                File.WriteAllBytes(path, data);
                graphics.Command("i=41,s=1,v=1,t=s,O=2;" + encoded, 0, 0);
                Assert.Equal(new byte[] { 0, 0, 255, 88 }, graphics.Image(41)!.Pixels);
                Assert.False(File.Exists(path));
                graphics.Command("i=42,s=1,v=1,t=s;" + encoded, 0, 0);
                Assert.Null(graphics.Image(42));
                Assert.Contains(replies, value => value.Contains("i=42") && value.Contains("ENOENT"));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }
    }

    [Fact]
    public void KittySharedMemoryReadsWholeCompressedDataAndRejectsInvalidRanges()
    {
        if (!OperatingSystem.IsWindows()) return;
        var name = "kaze-kitty-" + Guid.NewGuid().ToString("N");
        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string type, byte[] bytes)
        {
            var length = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            png.Write(length); png.Write(Encoding.ASCII.GetBytes(type)); png.Write(bytes); png.Write(new byte[4]);
        }
        Chunk("IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 2, 0, 0, 0]);
        using var compressed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.SmallestSize, true)) zlib.Write([0, 12, 34, 56]);
        Chunk("IDAT", compressed.ToArray()); Chunk("IEND", []);
        var full = png.ToArray();
        using var memory = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(name, full.Length);
        using (var writer = memory.CreateViewStream()) writer.Write(full);
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(name));
        using var graphics = new TerminalGraphics(false);
        var replies = new List<string>();
        graphics.Response += replies.Add;
        graphics.Command("i=50,f=100,t=s;" + encoded, 0, 0);
        Assert.Equal(new byte[] { 12, 34, 56, 255 }, graphics.Image(50)!.Pixels);
        graphics.Command("i=51,s=1,v=1,t=s,S=4,O=1;" + encoded, 0, 0);
        Assert.Equal(new byte[] { 80, 78, 71, 13 }, graphics.Image(51)!.Pixels);
        graphics.Command("i=52,s=1,v=1,t=s,S=8,O=" + (full.Length - 2) + ";" + encoded, 0, 0);
        Assert.Null(graphics.Image(52));
        Assert.Contains(replies, value => value.Contains("i=52") && value.Contains("EINVAL"));
        graphics.Command("i=53,s=1,v=1,t=s,S=4,m=1;" + encoded, 0, 0);
        Assert.Contains(replies, value => value.Contains("i=53") && value.Contains("EINVAL"));
        graphics.Command("i=54,s=1,v=1,t=s;" + Convert.ToBase64String(Encoding.UTF8.GetBytes("kaze-missing-" + Guid.NewGuid().ToString("N"))), 0, 0);
        Assert.Contains(replies, value => value.Contains("i=54") && value.Contains("ENOENT"));
        using var zipped = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(zipped, System.IO.Compression.CompressionLevel.SmallestSize, true)) zlib.Write(full);
        var compressedName = name + "-z";
        using var compressedMemory = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(compressedName, zipped.Length);
        using (var writer = compressedMemory.CreateViewStream()) writer.Write(zipped.ToArray());
        graphics.Command("i=55,f=100,t=s,o=z,S=" + full.Length + ";" + Convert.ToBase64String(Encoding.UTF8.GetBytes(compressedName)), 0, 0);
        Assert.Equal(new byte[] { 12, 34, 56, 255 }, graphics.Image(55)!.Pixels);
    }

    [Fact]
    public void TabTransferKeepsPanesAndRebindsListeners()
    {
        using var source = new TerminalLayout();
        using var target = new TerminalLayout();
        var tab = source.Add(shell: "missing-shell");
        var pane = tab.Active!;
        var sourceChanges = 0; var targetChanges = 0;
        source.Changed += () => sourceChanges++;
        target.Changed += () => targetChanges++;
        Assert.True(source.DetachTab(tab));
        target.AttachTab(tab);
        Assert.Same(tab, target.Active);
        Assert.Same(pane, target.Active!.Active);
        var before = sourceChanges;
        pane.Session!.Buffer.Write("x");
        Assert.Equal(before, sourceChanges);
        Assert.True(targetChanges > 0);
        source.Dispose();
        Assert.Same(pane, target.Active!.Active);
    }

    [Fact]
    public void KeyBindingsNormalizeResolveAndDetectConflicts()
    {
        var keys = new Dictionary<string, string>();
        Assert.Equal("New tab", TerminalKeyBindings.Resolve(keys, "Ctrl+Shift+T"));
        Assert.True(TerminalKeyBindings.TrySet(keys, "New tab", "Control+F8", out _));
        Assert.Equal("New tab", TerminalKeyBindings.Resolve(keys, "Ctrl+F8"));
        Assert.Null(TerminalKeyBindings.Resolve(keys, "Ctrl+Shift+T"));
        Assert.False(TerminalKeyBindings.TrySet(keys, "Split right", "Ctrl+F8", out var error));
        Assert.Contains("New tab", error);
        Assert.True(TerminalKeyBindings.TrySet(keys, "New tab", "", out _));
        Assert.Null(TerminalKeyBindings.Resolve(keys, "Ctrl+F8"));
    }

    [Fact]
    public void AlacrittyImportAndSshDiscoveryUseUserSettings()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-import-");
        try
        {
            var path = Path.Combine(directory.FullName, "alacritty.toml");
            File.WriteAllText(path, "[font]\nsize=18\n[font.normal]\nfamily='Consolas'\n[terminal]\nshell={ program='pwsh', args=['-NoLogo'] }\n[env]\nKAZE_TEST='yes'\n");
            var config = new TerminalConfiguration { Theme = "light" };
            TerminalAlacrittyImport.Import(path, config);
            Assert.Equal("light", config.Theme);
            Assert.Equal(18, config.FontSize);
            Assert.Equal("Consolas", config.FontFamily);
            Assert.Equal("yes", config.Environment["KAZE_TEST"]);
            var profile = Assert.Single(config.Profiles);
            Assert.Equal("pwsh", profile.Shell);
            var ssh = Path.Combine(directory.FullName, "ssh");
            File.WriteAllText(ssh, "Host build *.example !bad\n HostName example.com\n User builder\n Port 2200\nHost second\n");
            var profiles = TerminalProfileDiscovery.Ssh(ssh, "ssh").ToArray();
            Assert.Equal(2, profiles.Length);
            Assert.Equal(new[] { "-p", "2200", "builder@build" }, profiles[0].Arguments);
            Assert.Equal(["second"], profiles[1].Arguments);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void SshDiscoveryReadsIncludesWithoutDuplicatingAliasesOrReadingKnownHosts()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-ssh-");
        try
        {
            var config = Path.Combine(directory.FullName, "config");
            var included = Directory.CreateDirectory(Path.Combine(directory.FullName, "conf.d")).FullName;
            File.WriteAllText(config, "Include conf.d/*.conf\nHost production\n HostName example.test\n User deploy\n Port 2222\nHost alias other\n HostName=shared.test\nMatch all\n HostName ignored.test\n");
            File.WriteAllText(Path.Combine(included, "work.conf"), "Host work\n HostName=work.test\nHost *.test !ignored\n");
            File.WriteAllText(Path.Combine(directory.FullName, "known_hosts"), "backup.test ssh-ed25519 AAAA\n");

            var profiles = TerminalProfileDiscovery.Ssh(config, "ssh").ToArray();

            Assert.Equal(["SSH work", "SSH production", "SSH alias", "SSH other"], profiles.Select(profile => profile.Name));
            Assert.Equal(["-p", "2222", "deploy@production"], profiles[1].Arguments);
            Assert.Equal(["alias"], profiles[2].Arguments);
            Assert.All(profiles, profile => Assert.Equal("ssh", profile.Shell));

            File.Delete(config);
            profiles = TerminalProfileDiscovery.Ssh(config, "ssh").ToArray();
            Assert.Empty(profiles);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task RemoteControlUsesLocalPipeAndReturnsResponse()
    {
        Assert.Equal("kaze-terminal", Kaze.Terminal.VT.TerminalRemoteControl.DefaultName);
        var name = "kaze-test-" + Guid.NewGuid().ToString("N");
        using var remote = new TerminalRemoteControl(name, request => Task.FromResult(request.Command + ":" + request.Text));
        remote.Start();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try { Assert.Equal("send:value", await TerminalRemoteControl.Send(name, new TerminalRemoteRequest { Command = "send", Text = "value" })); return; }
            catch (Exception exception) when (exception is TimeoutException or System.Net.Sockets.SocketException) { await Task.Delay(25); }
        }
        Assert.Fail("Remote pipe was not ready");
    }

    [Fact]
    public async Task RemoteEventsRemoveDisconnectedSubscribersWithoutAnotherPublication()
    {
        var name = "kaze-test-" + Guid.NewGuid().ToString("N");
        using var remote = new TerminalRemoteControl(name, _ => Task.FromResult("ok"));
        remote.Start();
        using var disconnect = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var streaming = Task.Run(async () =>
        {
            for (var attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    await TerminalRemoteControl.StreamEvents(name, value => ready.TrySetResult(), disconnect.Token);
                    return;
                }
                catch (Exception exception) when (exception is TimeoutException or System.Net.Sockets.SocketException) { await Task.Delay(25); }
            }
            Assert.Fail("Remote pipe was not ready");
        });
        for (var attempt = 0; attempt < 100 && Subscribers(remote) == 0; attempt++) await Task.Delay(10);
        Assert.Equal(1, Subscribers(remote));
        remote.Publish("ready");
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        disconnect.Cancel();
        try { await streaming.WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (OperationCanceledException) { }
        for (var attempt = 0; attempt < 100 && Subscribers(remote) != 0; attempt++) await Task.Delay(10);
        Assert.Equal(0, Subscribers(remote));

        static int Subscribers(TerminalRemoteControl remote)
            => ((Delegate?)typeof(TerminalRemoteControl).GetField("Event", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(remote))?.GetInvocationList().Length ?? 0;
    }

    [Fact]
    public void RemoteSocketPathFitsUnixLimitsForLongTemporaryDirectoriesAndNames()
    {
        var name = new string('n', 64);
        var temporary = "/tmp/" + new string('t', 75);
        var path = TerminalRemoteControl.SocketPath(name, temporary, "vbox");
        Assert.Equal(Path.Combine("/tmp", "kaze-terminal-vbox", name + ".sock"), path);
        Assert.True(Encoding.UTF8.GetByteCount(path) <= 103);
        var shortTemporary = "/tmp/kaze";
        Assert.Equal(Path.Combine(shortTemporary, "kaze-terminal-vbox", name + ".sock"), TerminalRemoteControl.SocketPath(name, shortTemporary, "vbox"));
        var longUser = new string('u', 100);
        var userPath = TerminalRemoteControl.SocketPath(name, "/tmp", longUser);
        Assert.True(Encoding.UTF8.GetByteCount(userPath) <= 103);
        Assert.Equal(userPath, TerminalRemoteControl.SocketPath(name, "/tmp", longUser));
        Assert.NotEqual(userPath, TerminalRemoteControl.SocketPath(name, "/tmp", longUser + "2"));
    }

    [Fact]
    public async Task UpdateManifestRequiresHttpsAndDigestAndDownloadsOnlyVerifiedBytes()
    {
        var bytes = new byte[] { 1, 2, 3 };
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        using var client = new HttpClient(new TestUpdateHandler(digest, bytes));
        var update = new TerminalUpdate("https://example.com/manifest.json", client);
        Assert.Contains("2.0", await update.Check(new Version(1, 0)));
        var path = await update.Download();
        try { Assert.Equal(bytes, File.ReadAllBytes(path)); }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
        using var invalidClient = new HttpClient(new TestUpdateHandler(new string('0', 64), bytes));
        var invalid = new TerminalUpdate("https://example.com/manifest.json", invalidClient);
        await invalid.Check(new Version(1, 0));
        await Assert.ThrowsAsync<InvalidDataException>(() => invalid.Download());
    }

    [Theory]
    [InlineData("tar.gz")]
    [InlineData("zip")]
    public async Task UpdateExtractsReleaseArchives(string format)
    {
        var bytes = CreateUpdateArchive(format, "kazeterm.exe");
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        using var client = new HttpClient(new TestUpdateHandler(digest, bytes));
        var update = new TerminalUpdate("https://example.com/manifest.json", client);
        await update.Check(new Version(1, 0));
        var path = await update.Download();
        try
        {
            Assert.True(Directory.Exists(path));
            Assert.Equal("executable", File.ReadAllText(Path.Combine(path, "kazeterm.exe")));
            Assert.Equal("native", File.ReadAllText(Path.Combine(path, "runtimes", "win-x64", "native", "conpty.dll")));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Theory]
    [InlineData("zip", "../escape.txt", false, "Unsafe update archive")]
    [InlineData("tar.gz", "../escape.txt", false, "Unsafe update archive")]
    [InlineData("zip", "kazeterm.exe", true, "Update archive contains a symbolic link")]
    [InlineData("tar.gz", "kazeterm.exe", true, "Update archive contains a symbolic link")]
    public async Task UpdateRejectsUnsafeArchiveEntries(string format, string name, bool link, string message)
    {
        var bytes = CreateUpdateArchive(format, name, link);
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        using var client = new HttpClient(new TestUpdateHandler(digest, bytes));
        var update = new TerminalUpdate("https://example.com/manifest.json", client);
        await update.Check(new Version(1, 0));
        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => update.Download());
        Assert.Equal(message, exception.Message);
    }

    private static byte[] CreateUpdateArchive(string format, string name, bool link = false)
    {
        using var output = new MemoryStream();
        if (format == "zip")
        {
            using var archive = new ZipArchive(output, ZipArchiveMode.Create, true);
            var entry = archive.CreateEntry(name);
            if (link) entry.ExternalAttributes = unchecked((int)(0xA1FF << 16));
            else
            {
                using var stream = entry.Open();
                stream.Write(Encoding.UTF8.GetBytes("executable"));
            }
            var native = archive.CreateEntry("runtimes/win-x64/native/conpty.dll");
            using var nativeStream = native.Open();
            nativeStream.Write(Encoding.UTF8.GetBytes("native"));
        }
        else
        {
            using var gzip = new GZipStream(output, CompressionLevel.Optimal, true);
            using var archive = new TarWriter(gzip, TarEntryFormat.Pax, true);
            archive.WriteEntry(new PaxTarEntry(TarEntryType.Directory, "./"));
            var entry = new PaxTarEntry(link ? TarEntryType.SymbolicLink : TarEntryType.RegularFile, name);
            if (link) entry.LinkName = "../escape.txt";
            else entry.DataStream = new MemoryStream(Encoding.UTF8.GetBytes("executable"));
            archive.WriteEntry(entry);
            entry.DataStream?.Dispose();
            var native = new PaxTarEntry(TarEntryType.RegularFile, "./runtimes/win-x64/native/conpty.dll") { DataStream = new MemoryStream(Encoding.UTF8.GetBytes("native")) };
            archive.WriteEntry(native);
            native.DataStream.Dispose();
        }
        return output.ToArray();
    }

    private sealed class TestUpdateHandler(string digest, byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = request.RequestUri!.AbsolutePath == "/manifest.json" ? "{\"version\":\"2.0\",\"url\":\"https://example.com/download\",\"sha256\":\"" + digest + "\"}" : null;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = content is null ? new ByteArrayContent(bytes) : new StringContent(content) });
        }
    }
}
