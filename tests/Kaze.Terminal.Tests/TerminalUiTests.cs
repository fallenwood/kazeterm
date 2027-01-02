namespace Kaze.Terminal.Tests;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using Silk.NET.Input;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Fact]
    public async Task StandaloneReloadMarshalsToPrimaryAndUpdatesAllWindowsWithoutSavingLocalEdits()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-ui-watch-");
        try
        {
            var path = Path.Combine(directory.FullName, "main.toml");
            File.WriteAllText(path, "[font]\nfamily = 'Initial'\n[tab]\nvertical = false\n");
            var options = new LaunchOptions { Config = path, Restore = false };
            using var first = HeadlessWindow.Application(options);
            using var second = HeadlessWindow.Application(options, first.manager, first.config);
            Assert.Same(first.config, second.config);
            Assert.Same(first.manager.ConfigurationWatcher, second.manager.ConfigurationWatcher);
            var pane = first.layout.Add(shell: "missing-shell").Active!;
            var view = first.sessions.View(pane);
            Assert.Equal(TerminalScrollbackMode.RingBuffer, pane.Session!.Buffer.ScrollbackMode);
            first.ui.Settings.Setting(TerminalIds.VerticalTabs);
            Assert.True(second.State.settingsDirty);
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            first.manager.ConfigurationWatcher!.Changed += () => changed.TrySetResult();
            File.WriteAllText(path, "[font]\nfamily = 'External'\nsize = 26\n[tab]\nvertical = true\n[cursor]\nshape = 'beam'\n[kaze]\nscrollback_mode = 'page'\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Initial", second.config.FontFamily);
            first.ProcessActions();
            Assert.Equal("External", second.config.FontFamily);
            Assert.True(second.config.VerticalTabs);
            Assert.Equal(TerminalScrollbackMode.PageBuffer, second.config.ScrollbackMode);
            Assert.Equal(TerminalScrollbackMode.PageBuffer, pane.Session.Buffer.ScrollbackMode);
            Assert.Equal("beam", view.CursorShape);
            Assert.True(second.State.settingsDirty);
            Assert.Null(second.State.error);
            Assert.Contains("family = 'External'", File.ReadAllText(path));
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(path, "[font\nfamily =");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            first.ProcessActions();
            Assert.Contains("Invalid TOML", first.State.error);
            Assert.Contains("Invalid TOML", second.State.error);
            Assert.Equal("External", second.config.FontFamily);
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(path, "[font]\nfamily = 'Recovered'\n[tab]\nvertical = true\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            first.ProcessActions();
            Assert.Equal("Recovered", second.config.FontFamily);
            Assert.Null(first.State.error);
            Assert.Null(second.State.error);
            second.ui.Settings.Setting(TerminalIds.PagePrefix + (int)TerminalSettingsPage.Font);
            second.ui.Font.FocusFont(false);
            second.ui.Font.SelectFont("Local");
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(path, "[font]\nfamily = 'Final'\n[tab]\nvertical = true\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            first.ProcessActions();
            Assert.Equal("Local", second.config.FontFamily);
            Assert.Contains("font.family", first.State.error);
            Assert.Contains("font.family", second.State.error);
            first.ui.Settings.SaveSettings();
            Assert.Contains("family = 'Final'", File.ReadAllText(path));
            Assert.True(second.State.settingsDirty);
            second.ui.Font.FocusFont(false);
            second.ui.Font.SelectFont("Final");
            second.ui.Settings.SaveSettings();
            Assert.Empty(second.config.ConfigurationConflicts);
            second.ui.Font.FocusFont(false);
            second.State.settingValue = "Draft";
            changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            File.WriteAllText(path, "[font]\nfamily = 'DraftExternal'\n[tab]\nvertical = true\n");
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            first.ProcessActions();
            Assert.Equal("Draft", second.State.settingValue);
            Assert.Equal("DraftExternal", second.config.FontFamily);
            Assert.Contains("font.family", second.State.error);
            second.ui.Settings.SaveSettings();
            Assert.Contains("family = 'DraftExternal'", File.ReadAllText(path));
            Assert.Equal("Draft", second.config.FontFamily);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void ShellKeepsChromeAndOverlaysInWindowCoordinatesAndPanesBelowTheTitle()
    {
        var order = new List<string>();
        var bounds = new Dictionary<string, UiRect>();
        var settings = false;
        var search = true;
        var menu = true;
        var overlay = true;
        var error = true;
        var debug = true;
        Action<UiRenderContext> Record(string name) => context => { order.Add(name); bounds[name] = context.Bounds; };
        using var root = TerminalUi.Mount(new TerminalUiSections(
            Record("chrome"), Record("panes"), Record("settings"), Record("search"), Record("menu"), Record("overlay"), Record("error"), Record("debug"),
            () => settings, () => search, () => menu, () => overlay, () => error, () => debug));
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var window = new UiRect(0, 0, 800, 600);

        root.Render(canvas, window);

        Assert.Equal(["chrome", "panes", "search", "menu", "overlay", "error", "debug"], order);
        Assert.Equal(window, bounds["chrome"]);
        Assert.Equal(new UiRect(0, TerminalChrome.TitleHeight, 800, 600 - TerminalChrome.TitleHeight), bounds["panes"]);
        foreach (var name in new[] { "search", "menu", "overlay", "error", "debug" }) Assert.Equal(window, bounds[name]);

        order.Clear();
        settings = true;
        root.Render(canvas, window);

        Assert.Equal(["chrome", "settings", "menu", "overlay", "error", "debug"], order);
        Assert.Equal(bounds["panes"], bounds["settings"]);

        order.Clear();
        search = menu = overlay = error = debug = false;
        settings = false;
        root.Render(canvas, window);

        Assert.Equal(["chrome", "panes"], order);
    }

    [Fact]
    public void SettingsNavigationRegistersEveryPageAndUpdatesSelectionAndHoverWithoutRemounting()
    {
        var selected = 0;
        var hover = new SKPoint(30, TerminalChrome.SettingsNavigationTop + 39);
        var registrations = new List<(string Label, UiRect Rect)>();
        var groups = new[] { new TerminalUiSettingsGroup("One", ["General", "Tabs"]), new TerminalUiSettingsGroup("Two", ["Font"]) };
        using var font = new SKFont(SKTypeface.Default, 18);
        using var small = new SKFont(SKTypeface.Default, 13);
        using var bitmap = new SKBitmap(240, 300);
        using var canvas = new SKCanvas(bitmap);
        using var root = UiRoot.Mount(() => TerminalUi.SettingsNavigation(groups, () => selected, () => hover,
            () => TerminalChrome.Palette(), () => font, () => small, (label, rect) => registrations.Add((label, rect))));
        var bounds = new UiRect(0, 0, 240, 300);

        root.Render(canvas, bounds);

        Assert.Equal(["page:0", "page:1", "page:2"], registrations.Select(value => value.Label));
        Assert.Equal(new UiRect(10, TerminalChrome.SettingsNavigationTop + 8, 220, 22), registrations[0].Rect);
        Assert.Equal(new UiRect(10, TerminalChrome.SettingsNavigationTop + 32, 220, 22), registrations[1].Rect);
        Assert.Equal(new UiRect(10, TerminalChrome.SettingsNavigationTop + 78, 220, 22), registrations[2].Rect);
        var active = TerminalChrome.Palette().Active;
        var hovered = TerminalChrome.Palette().Hover;
        Assert.Equal(active, bitmap.GetPixel(15, (int)(TerminalChrome.SettingsNavigationTop + 13)));
        Assert.Equal(hovered, bitmap.GetPixel(15, (int)(TerminalChrome.SettingsNavigationTop + 39)));

        canvas.Clear(SKColors.Transparent);
        registrations.Clear();
        selected = 2;
        hover = new SKPoint(-1, -1);
        root.Render(canvas, bounds);

        Assert.Equal(3, registrations.Count);
        Assert.Equal(0, bitmap.GetPixel(15, (int)(TerminalChrome.SettingsNavigationTop + 13)).Alpha);
        Assert.Equal(0, bitmap.GetPixel(15, (int)(TerminalChrome.SettingsNavigationTop + 39)).Alpha);
        Assert.Equal(active, bitmap.GetPixel(15, (int)(TerminalChrome.SettingsNavigationTop + 83)));
    }

    [Fact]
    public void SettingsNavigationSeparatesGroupsWithoutHidingPagesAtNormalHeights()
    {
        using var application = MouseApplication();
        application.State.settingsVisible = true;
        foreach (var (width, height, gap) in new[] { (1000, 620, 24), (816, 639, 24), (1000, 800, 40) })
        {
            using var bitmap = new SKBitmap(width, height);
            using var canvas = new SKCanvas(bitmap);
            application.ui.Render(canvas, new UiRect(0, 0, width, height));
            Assert.Equal(0, application.State.settingsNavigationMax);
            var panes = application.State.settingsRects.Single(value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Panes).Rect;
            var terminal = application.State.settingsRects.Single(value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Terminal).Rect;
            var keys = application.State.settingsRects.Single(value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Keybindings).Rect;
            var appearance = application.State.settingsRects.Single(value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Appearance).Rect;
            var updates = application.State.settingsRects.Single(value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Updates).Rect;
            var environment = application.State.settingsRects.Single(value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Environment).Rect;
            Assert.Equal(gap, terminal.Top - panes.Bottom);
            Assert.Equal(gap, appearance.Top - keys.Bottom);
            Assert.Equal(gap, environment.Top - updates.Bottom);
            Assert.True(terminal.Top - panes.Top > terminal.Height);
            Assert.Contains(application.State.settingsRects, value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Imports);
        }
    }

    [Fact]
    public void StandaloneApplicationWiresTheRealComponentsAndSettingsHits()
    {
        using var application = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration());
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);

        application.ui.Render(canvas, bounds);

        Assert.IsType<TerminalChromeComponent>(application.ui.Chrome);
        Assert.IsType<TerminalPanesComponent>(application.ui.Panes);
        Assert.IsType<TerminalSettingsComponent>(application.ui.Settings);
        Assert.IsType<TerminalFontComponent>(application.ui.Font);
        Assert.Contains(application.State.settingsRects, item => item.Label == "New tab");
        Assert.Empty(application.State.paneRects);

        Assert.True(application.inputController.Keyboard.ExecuteAction("Settings"));
        application.ui.Render(canvas, bounds);
        var fontPage = TerminalIds.PagePrefix + (int)TerminalSettingsPage.Font;
        Assert.Contains(application.State.settingsRects, item => item.Label == fontPage);
        Assert.Contains(application.State.settingsRects, item => item.Label == "Back");

        application.ui.Settings.Setting(fontPage);
        application.ui.Render(canvas, bounds);
        Assert.Contains(application.State.settingsRects, item => item.Label == "Font family");
        Assert.True(application.State.fontFieldHit.Width > 0);
        application.ui.Font.FocusFont(false);
        application.State.fontOptions = ["System", "Consolas", "Cascadia Code"];
        application.ui.Font.RefreshFonts("Con");
        Assert.Equal(["Consolas"], application.State.fontSuggestions);
        application.ui.Render(canvas, bounds);
        Assert.Contains(application.State.fontOptionRects, item => item.Label == "Consolas");
        application.ui.Font.SelectFont("Consolas");
        Assert.Equal("Consolas", application.config.FontFamily);
        Assert.Null(application.State.settingField);
        Assert.False(application.State.fontDropdownOpen);

        application.ui.Settings.ToggleSettings();
        application.ui.Search.ToggleSearch();
        application.ui.Render(canvas, bounds);
        Assert.True(application.State.searchCard.Width > 0);
        Assert.Contains(application.State.searchRects, item => item.Label == "Close");
    }

    [Fact]
    public void SettingsPagesKeepStableNavigationAndRouteSearchAndImports()
    {
        using var application = MouseApplication();
        var settings = application.ui.Settings;
        var pages = new (TerminalSettingsPage Page, string Label)[]
        {
            (TerminalSettingsPage.General, TerminalIds.General),
            (TerminalSettingsPage.Tabs, TerminalIds.Tabs),
            (TerminalSettingsPage.Panes, TerminalIds.Panes),
            (TerminalSettingsPage.Terminal, TerminalIds.Terminal),
            (TerminalSettingsPage.Profiles, TerminalIds.Profiles),
            (TerminalSettingsPage.Font, TerminalIds.Font),
            (TerminalSettingsPage.Cursor, TerminalIds.Cursor),
            (TerminalSettingsPage.Keybindings, TerminalIds.Keybindings),
            (TerminalSettingsPage.Appearance, TerminalIds.Appearance),
            (TerminalSettingsPage.Notifications, TerminalIds.Notifications),
            (TerminalSettingsPage.Animation, TerminalIds.Animation),
            (TerminalSettingsPage.Updates, TerminalIds.Updates),
            (TerminalSettingsPage.Environment, TerminalIds.Environment),
            (TerminalSettingsPage.Imports, TerminalIds.Imports)
        };
        Assert.Equal(pages.Select(value => value.Label), TerminalSettingsComponent.SettingsGroups.SelectMany(group => group.Pages));

        for (var index = 0; index < pages.Length; index++)
        {
            var (page, _) = pages[index];
            Assert.Equal(index, (int)page);
            settings.Setting(TerminalIds.PagePrefix + index);
            Assert.Equal(page, application.State.settingsPage);
            Assert.NotEmpty(settings.SettingsRows());
        }

        application.State.settingsSearch = true;
        application.State.settingsQuery = TerminalIds.FontSize;
        application.State.settingsScroll = 2;
        settings.Setting(TerminalIds.FontSize);
        Assert.Equal(TerminalSettingsPage.Font, application.State.settingsPage);
        Assert.False(application.State.settingsSearch);
        Assert.Equal("", application.State.settingsQuery);
        Assert.Equal(0, application.State.settingsScroll);

        settings.Setting(TerminalIds.PagePrefix + (int)TerminalSettingsPage.Profiles);
        var profileCount = application.config.Profiles.Count;
        settings.Setting(TerminalIds.NewProfile);
        Assert.Equal(profileCount + 1, application.config.Profiles.Count);

        application.ui.Menu.ExecuteMenu(TerminalIds.ImportAlacrittyConfig);
        Assert.True(application.State.settingsVisible);
        Assert.Equal(TerminalSettingsPage.Imports, application.State.settingsPage);
        Assert.Contains(settings.SettingsRows(), value => value.Label == TerminalIds.ImportAlacritty);
    }

    [Fact]
    public void SettingsFitDefaultWindowAndRevealNavigationInSmallWindows()
    {
        using var application = MouseApplication();
        application.State.settingsVisible = true;
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        application.ui.Render(canvas, new UiRect(0, 0, 1000, 620));

        Assert.Equal(0, application.State.settingsNavigationMax);
        var footer = application.State.settingsRects.Single(value => value.Label == TerminalIds.OpenConfigFile).Rect;
        var last = application.State.settingsRects.Single(value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Imports).Rect;
        Assert.True(last.Bottom < footer.Top);
        var search = application.State.settingsRects.Single(value => value.Label == TerminalIds.SettingsSearch).Rect;
        Assert.True(search.Left > 0);
        Assert.True(search.Right < application.State.settingsSidebarWidth);
        Assert.Equal(28, TerminalChrome.SettingsNavigationTop - search.Bottom);
        Assert.Equal(12, footer.Top - 2 - application.State.settingsNavigationRect.Bottom);
        Assert.NotEqual(application.State.Palette.Chrome, bitmap.GetPixel(20, (int)footer.Top - 2));

        using var smallBitmap = new SKBitmap(400, 400);
        using var smallCanvas = new SKCanvas(smallBitmap);
        var bounds = new UiRect(0, 0, 400, 400);
        application.ui.Render(smallCanvas, bounds);
        Assert.Equal(150, application.State.settingsSidebarWidth);
        Assert.True(application.State.settingsNavigationMax > 0);
        Assert.DoesNotContain(application.State.settingsRects, value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Imports);

        application.ui.Settings.Setting(TerminalIds.PagePrefix + (int)TerminalSettingsPage.Imports);
        application.ui.Render(smallCanvas, bounds);
        Assert.True(application.State.settingsNavigationScroll > 0);
        Assert.Contains(application.State.settingsRects, value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Imports);
        Assert.Equal(TerminalChrome.SettingsSearchTop, application.State.settingsRects.Single(value => value.Label == TerminalIds.SettingsSearch).Rect.Top);

        application.ui.Settings.Setting(TerminalIds.PagePrefix + (int)TerminalSettingsPage.Font);
        application.ui.Render(smallCanvas, bounds);
        Assert.True(application.State.fontFieldHit.Width > 170);
        Assert.True(application.State.fontFieldHit.Right < bounds.Width);
        var save = application.State.settingsRects.Single(value => value.Label == TerminalIds.Save).Rect;
        var close = application.State.settingsRects.Single(value => value.Label == TerminalIds.Close).Rect;
        Assert.True(save.Right < close.Left);
        Assert.True(close.Right < bounds.Width);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(TerminalConfiguration.DefaultFontFamily)]
    public void SettingsUseSeparateCardsAndReadableCompactNavigation(string? font)
    {
        using var application = MouseApplication();
        application.config.UiFontFamily = font;
        application.ui.Settings.ToggleSettings();
        application.ui.Settings.SelectPage(TerminalSettingsPage.Updates);
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        application.ui.Render(canvas, bounds);
        var palette = application.State.Palette;
        var first = application.State.settingsRects.Single(value => value.Label == TerminalIds.AutoUpdate).Rect;
        var last = application.State.settingsRects.Single(value => value.Label == TerminalIds.InstallUpdate).Rect;
        var field = application.State.settingsRects.Single(value => value.Label == TerminalIds.UpdateUrl).Rect;
        Assert.Equal(palette.Chrome, bitmap.GetPixel((int)first.Left + 4, (int)first.Top + 8));
        Assert.Equal(palette.Background, bitmap.GetPixel((int)field.Right - 232, (int)field.MidY));
        Assert.Equal(palette.Background, bitmap.GetPixel((int)last.Left + 4, (int)last.Bottom + 10));
        Assert.Equal(TerminalChrome.ButtonColors(palette).Background, bitmap.GetPixel((int)last.Right - 16, (int)last.MidY));

        application.State.settingsSidebarPreferredWidth = 120;
        using var compactBitmap = new SKBitmap(400, 620);
        using var compactCanvas = new SKCanvas(compactBitmap);
        application.ui.Render(compactCanvas, new UiRect(0, 0, 400, 620));
        var keybindings = application.State.settingsRects.Single(value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Keybindings).Rect;
        var notifications = application.State.settingsRects.Single(value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.Notifications).Rect;
        var open = application.State.settingsRects.Single(value => value.Label == TerminalIds.OpenConfigFile).Rect;
        AssertNavigationText(TerminalStrings.Keybindings, keybindings.Right - 24);
        AssertNavigationText(TerminalStrings.Notifications, notifications.Right - 24);
        using var openFont = TerminalUiComponent.FitFont(application.State.smallFont, TerminalStrings.OpenConfigFile, open.Width - 8);
        Assert.True((openFont ?? application.State.smallFont).MeasureText(TerminalStrings.OpenConfigFile) <= open.Width - 8);
        var openForeground = TerminalChrome.ControlForeground(palette, palette.Chrome, 4.5);
        Assert.True(HasMenuColor(compactBitmap, new SKRect(open.Left + 4, open.Top + 6, open.Right - 4, open.Bottom - 6), openForeground));
        Assert.False(HasMenuColor(compactBitmap, new SKRect(open.Right - 3, open.Top + 6, 117, open.Bottom - 6), openForeground));
        var compactSearch = application.State.settingsRects.Single(value => value.Label == TerminalIds.SettingsSearch).Rect;
        Assert.True(compactSearch.Top < keybindings.Top);
        Assert.True(compactSearch.Right < application.State.settingsSidebarWidth);
        var compactToggle = application.State.settingsRects.Single(value => value.Label == TerminalIds.AutoUpdate).Rect;
        Assert.Equal(palette.Muted, compactBitmap.GetPixel((int)compactToggle.Right - 40, (int)compactToggle.Top + 16));

        void AssertNavigationText(string text, float available)
        {
            var rendered = TerminalChrome.Ellipsis(application.State.smallFont, text, available);
            if (application.State.smallFont.MeasureText(text) <= available)
            {
                Assert.Equal(text, rendered);
            }
            else
            {
                Assert.EndsWith("…", rendered);
            }
            Assert.True(application.State.smallFont.MeasureText(rendered) <= available);
        }
    }

    [Fact]
    public void SettingsUseAccessibleTextAndFocusAcrossThemes()
    {
        foreach (var theme in TerminalThemes.All)
        {
            var palette = theme.Palette;
            var text = TerminalChrome.ControlForeground(palette, palette.Chrome, 4.5);
            var focus = TerminalChrome.SettingsFieldBorder(palette, focused: true);
            Assert.True(TerminalChrome.Contrast(text, palette.Chrome) >= 4.5, theme.Id);
            Assert.True(TerminalChrome.Contrast(focus, palette.Chrome) >= 3, theme.Id);
        }
    }

    [Fact]
    public void SettingsCardsKeepDescriptionsAboveFieldsAndActionsFixed()
    {
        using var application = MouseApplication();
        application.ui.Settings.ToggleSettings();
        using var wide = new SKBitmap(1000, 620);
        using var wideCanvas = new SKCanvas(wide);
        var wideBounds = new UiRect(0, 0, 1000, 620);
        application.ui.Render(wideCanvas, wideBounds);
        var palette = application.State.Palette;
        var first = application.State.settingsRects.Single(value => value.Label == TerminalIds.RestoreWorkspace).Rect;
        var second = application.State.settingsRects.Single(value => value.Label == TerminalIds.CloseLastTab).Rect;
        var working = application.State.settingsRects.Single(value => value.Label == TerminalIds.WorkingDirectory).Rect;
        var search = application.State.settingsRects.Single(value => value.Label == TerminalIds.SettingsSearch).Rect;
        var navigation = application.State.settingsRects.Single(value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.General).Rect;
        Assert.Equal(62, first.Height);
        Assert.Equal(6, second.Top - first.Bottom);
        Assert.Equal(palette.Background, wide.GetPixel((int)first.Left + 4, (int)first.Bottom + 3));
        Assert.Equal(palette.Chrome, wide.GetPixel((int)first.Left + 4, (int)first.Top + 8));
        Assert.Contains(Enumerable.Range(30, 12).SelectMany(y => Enumerable.Range(12, 180).Select(x => wide.GetPixel((int)first.Left + x, (int)first.Top + y))), value => value != palette.Chrome);
        Assert.True(search.Right < navigation.Right);
        Assert.True(search.Bottom < navigation.Top);
        Assert.Equal(TerminalChrome.SettingsSearchTop, search.Top);
        Assert.False(string.IsNullOrWhiteSpace(TerminalStrings.SettingsDescription(TerminalIds.WorkingDirectory)));
        Assert.Null(TerminalStrings.SettingsDescription(TerminalIds.Theme));
        Assert.Equal(palette.Background, wide.GetPixel((int)working.Right - 20, (int)working.MidY));
        var wideSave = application.State.settingsRects.Single(value => value.Label == TerminalIds.Save).Rect;
        var wideClose = application.State.settingsRects.Single(value => value.Label == TerminalIds.Close).Rect;
        Assert.Equal(wideBounds.Height - 8, wideClose.Bottom);
        Assert.Equal(wideSave.Top, wideClose.Top);
        Assert.Equal(palette.Chrome, wide.GetPixel((int)first.Left + 4, (int)wideClose.Bottom + 4));
        Assert.True(working.Bottom < wideSave.Top);

        using var narrow = new SKBitmap(400, 620);
        using var narrowCanvas = new SKCanvas(narrow);
        var narrowBounds = new UiRect(0, 0, 400, 620);
        application.ui.Render(narrowCanvas, narrowBounds);
        working = application.State.settingsRects.Single(value => value.Label == TerminalIds.WorkingDirectory).Rect;
        var narrowSearch = application.State.settingsRects.Single(value => value.Label == TerminalIds.SettingsSearch).Rect;
        Assert.Equal(94, working.Height);
        Assert.Equal(search.Top, narrowSearch.Top);
        Assert.Equal(14, narrowSearch.Left);
        Assert.True(narrowSearch.Right < application.State.settingsSidebarWidth);
        Assert.Equal(34, working.Bottom - 4 - (working.Top + 56));
        Assert.Equal(palette.Background, narrow.GetPixel((int)working.Right - 20, (int)working.Top + 60));
        Assert.Contains(Enumerable.Range(28, 22).SelectMany(y => Enumerable.Range(12, 150).Select(x => narrow.GetPixel((int)working.Left + x, (int)working.Top + y))), value => value != palette.Chrome);
        var narrowSave = application.State.settingsRects.Single(value => value.Label == TerminalIds.Save).Rect;
        var narrowClose = application.State.settingsRects.Single(value => value.Label == TerminalIds.Close).Rect;
        Assert.Equal(narrowBounds.Height - 8, narrowClose.Bottom);
        application.ui.Settings.SelectPage(TerminalSettingsPage.Keybindings);
        application.State.settingsScroll = 2;
        application.ui.Render(narrowCanvas, narrowBounds);
        Assert.Equal(narrowSave, application.State.settingsRects.Single(value => value.Label == TerminalIds.Save).Rect);
        Assert.Equal(narrowClose, application.State.settingsRects.Single(value => value.Label == TerminalIds.Close).Rect);
        Assert.Equal(narrowSearch, application.State.settingsRects.Single(value => value.Label == TerminalIds.SettingsSearch).Rect);
    }

    [Fact]
    public void SettingsSearchDeduplicatesResultsAndKeyboardSelectionDoesNotToggleOptions()
    {
        using var application = MouseApplication();
        application.State.settingsVisible = true;
        application.State.settingsSearch = true;
        application.State.settingsQuery = "cursor";
        var cursor = Assert.Single(application.ui.Settings.SearchResults(), value => value.Label == TerminalIds.BlinkingCursor);
        Assert.Equal(TerminalSettingsPage.Cursor, cursor.Page);

        application.State.settingsQuery = "animation";
        var animation = application.ui.Settings.SearchResults();
        Assert.All(animation, value => Assert.Equal(TerminalSettingsPage.Animation, value.Page));
        Assert.Contains(animation, value => value.Label == TerminalIds.Transitions);
        application.State.settingsQuery = "import";
        Assert.Equal(TerminalSettingsPage.Imports, Assert.Single(application.ui.Settings.SearchResults(), value => value.Label == TerminalIds.ImportAlacritty).Page);

        application.State.settingsQuery = "bell";
        application.ui.Settings.OpenSearchResult();
        Assert.Equal(TerminalSettingsPage.Terminal, application.State.settingsPage);
        Assert.True(application.config.Bell);
        Assert.Equal(TerminalIds.Bell, application.State.settingsHighlight);

        application.State.settingsSearch = true;
        application.State.settingsQuery = "font";
        var results = application.ui.Settings.SearchResults();
        Assert.True(results.Length > 1);
        application.ui.Settings.SearchIndex(1);
        Assert.Equal(1, application.State.settingsSearchIndex);
        application.ui.Settings.OpenSearchResult();
        Assert.Equal(results[1].Page, application.State.settingsPage);
        Assert.Equal(results[1].Label, application.State.settingsHighlight);
        Assert.False(application.State.settingsSearch);

        application.State.settingsSearch = true;
        application.State.settingsQuery = "unmatched query";
        Assert.Empty(application.ui.Settings.SearchResults());
        application.ui.Settings.OpenSearchResult();
        Assert.True(application.State.settingsSearch);
    }

    [Fact]
    public void ScrollbackModeSettingAppliesToExistingAndNewPanes()
    {
        using var application = MouseApplication();
        application.options.Shell = "missing-shell";
        application.config.Profiles.Add(new TerminalProfile { Name = "test", Shell = "missing-shell" });
        application.config.DefaultProfile = "test";
        var tab = application.layout.Add(shell: "missing-shell");
        var first = tab.Active!.Session!.Buffer;
        var second = application.layout.Split(tab, true, shell: "missing-shell").Session!.Buffer;
        for (var index = 0; index < 30; index++) first.Write("A\r\n");
        first.ScrollTo(3);
        application.ui.Settings.SelectPage(TerminalSettingsPage.Terminal);
        Assert.Contains(application.ui.Settings.SettingsRows(), value => value.Label == TerminalIds.ScrollbackMode && value.Value == "ring");
        application.ui.Settings.Setting(TerminalIds.ScrollbackMode);
        Assert.Equal(TerminalScrollbackMode.PageBuffer, application.config.ScrollbackMode);
        Assert.Equal(TerminalScrollbackMode.PageBuffer, first.ScrollbackMode);
        Assert.Equal(TerminalScrollbackMode.PageBuffer, second.ScrollbackMode);
        Assert.Equal(7, first.ScrollbackCount);
        Assert.Equal(3, first.ScrollOffset);
        Assert.Contains(application.ui.Settings.SettingsRows(), value => value.Label == TerminalIds.ScrollbackMode && value.Value == "page");

        application.sessions.NewTab();
        var third = application.layout.Active!.Active!.Session!.Buffer;
        Assert.Equal(TerminalScrollbackMode.PageBuffer, third.ScrollbackMode);
        application.sessions.Split(false);
        var fourth = application.layout.Active!.Active!.Session!.Buffer;
        Assert.Equal(TerminalScrollbackMode.PageBuffer, fourth.ScrollbackMode);
        application.ui.Settings.Setting(TerminalIds.ScrollbackMode);
        Assert.Equal(TerminalScrollbackMode.RingBuffer, first.ScrollbackMode);
        Assert.Equal(TerminalScrollbackMode.RingBuffer, second.ScrollbackMode);
        Assert.Equal(TerminalScrollbackMode.RingBuffer, third.ScrollbackMode);
        Assert.Equal(TerminalScrollbackMode.RingBuffer, fourth.ScrollbackMode);
        Assert.Equal(3, first.ScrollOffset);
    }

    [Fact]
    public void SettingsCommitFieldsOnBlurSaveAndAllowReplacingEnvironment()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-settings-{Guid.NewGuid():N}.toml");
        try
        {
            using var application = MouseApplication(path);
            var settings = application.ui.Settings;
            settings.Setting(TerminalIds.WorkingDirectory);
            application.State.settingValue = "custom-directory";
            settings.Setting(TerminalIds.RestoreWorkspace);
            Assert.Equal("custom-directory", application.config.WorkingDirectory);
            Assert.False(application.config.RestoreWorkspace);
            Assert.True(application.State.settingsDirty);

            settings.Setting(TerminalIds.PagePrefix + (int)TerminalSettingsPage.Environment);
            settings.Setting(TerminalIds.EnvironmentVariables);
            application.State.settingValue = "A=1;B=x=y";
            Assert.True(settings.FinishField());
            Assert.Equal("x=y", application.config.Environment["B"]);
            settings.Setting(TerminalIds.EnvironmentVariables);
            application.State.settingValue = "A=2";
            Assert.True(settings.FinishField());
            Assert.Equal("2", application.config.Environment["A"]);
            Assert.DoesNotContain("B", application.config.Environment.Keys);
            settings.Setting(TerminalIds.EnvironmentVariables);
            application.State.settingValue = "invalid";
            Assert.False(settings.FinishField());
            Assert.Equal(TerminalStrings.InvalidEnvironmentEntry, application.State.error);
            Assert.Equal("2", application.config.Environment["A"]);
            application.State.settingValue = "A=3";
            settings.SaveSettings();
            Assert.True(application.State.settingsSaved);
            Assert.False(application.State.settingsDirty);
            Assert.Null(application.State.error);
            var loaded = TerminalConfiguration.Load(path);
            Assert.Equal("3", loaded.Environment["A"]);
            Assert.Equal("custom-directory", loaded.WorkingDirectory);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SettingsProfileSelectionExposesShellAndUpdatesDefaultOnRename()
    {
        using var application = MouseApplication();
        application.config.Profiles = [new TerminalProfile { Name = "first", Shell = "shell-one" }, new TerminalProfile { Name = "second", Shell = "shell-two" }];
        var settings = application.ui.Settings;
        settings.Setting(TerminalIds.PagePrefix + (int)TerminalSettingsPage.Profiles);
        settings.Setting(TerminalIds.DefaultProfile);
        Assert.Equal("first", application.config.DefaultProfile);
        settings.Setting("first");
        Assert.Same(application.config.Profiles[0], application.State.editProfile);
        Assert.Contains(settings.SettingsRows(), value => value.Label == TerminalIds.ProfileShell && value.Value == "shell-one");
        settings.Setting(TerminalIds.ProfileName);
        application.State.settingValue = "renamed";
        Assert.True(settings.FinishField());
        Assert.Equal("renamed", application.config.DefaultProfile);
        settings.Setting(TerminalIds.ProfileShell);
        application.State.settingValue = "new-shell";
        Assert.True(settings.FinishField());
        Assert.Equal("new-shell", application.config.Profiles[0].Shell);
        settings.Setting(TerminalIds.DefaultProfile);
        Assert.Equal("second", application.config.DefaultProfile);
        settings.Setting(TerminalIds.DefaultProfile);
        Assert.Null(application.config.DefaultProfile);
    }

    [Fact]
    public void SettingsMouseRoutesClearSearchAndScrollsNavigationSeparately()
    {
        using var application = MouseApplication();
        application.State.settingsVisible = true;
        application.State.settingsPage = TerminalSettingsPage.Keybindings;
        using var bitmap = new SKBitmap(400, 400);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 400, 400);
        application.ui.Render(canvas, bounds);
        application.State.settingsSearch = true;
        application.State.settingsQuery = "font";
        application.ui.Render(canvas, bounds);
        var clear = application.State.settingsRects.Single(value => value.Label == TerminalIds.ClearSearch).Rect;
        application.inputController.Mouse.MouseDown(MouseAt(clear.MidX, clear.MidY), MouseButton.Left);
        Assert.Equal("", application.State.settingsQuery);
        Assert.True(application.State.settingsSearch);

        application.ui.Settings.Setting(TerminalIds.PagePrefix + (int)TerminalSettingsPage.Keybindings);
        application.ui.Render(canvas, bounds);
        application.State.settingsScroll = 3;
        var navigation = application.State.settingsNavigationScroll;
        application.inputController.Mouse.MouseScroll(MouseAt(250, 200), new ScrollWheel(0, -1));
        Assert.Equal(6, application.State.settingsScroll);
        Assert.Equal(navigation, application.State.settingsNavigationScroll);
        application.inputController.Mouse.MouseScroll(MouseAt(20, 150), new ScrollWheel(0, -1));
        Assert.True(application.State.settingsNavigationScroll > navigation);
        Assert.Equal(6, application.State.settingsScroll);
    }

    [Fact]
    public void CustomTitleBarKeepsWindowControlsAndDragsFromEmptySpace()
    {
        using var application = MouseApplication();
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        application.ui.Render(canvas, bounds);
        Assert.Equal(new SKRect(0, 0, 800, TerminalChrome.TitleHeight), application.State.titleDrag);
        foreach (var label in new[] { TerminalIds.Minimize, TerminalIds.Maximize, TerminalIds.CloseWindow })
            Assert.Contains(application.State.settingsRects, value => value.Label == label);
        var empty = new SKPoint(500, 15);
        application.inputController.Mouse.MouseDown(MouseAt(empty.X, empty.Y), MouseButton.Left);
        Assert.True(application.State.windowDragging);
        application.inputController.Mouse.MouseUp(MouseAt(empty.X, empty.Y), MouseButton.Left);
        Assert.False(application.State.windowDragging);
    }

    [Fact]
    public void SettingsTitleDragsWithoutCommittingFieldsOrStealingWindowControls()
    {
        using var application = MouseApplication();
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        application.ui.Render(canvas, bounds);
        application.State.newHit = MouseRect(200, 10);
        application.State.dropdownHit = MouseRect(200, 10);
        application.State.sidebarDivider = MouseRect(200, 10);
        application.ui.Settings.ToggleSettings();
        application.ui.Render(canvas, bounds);
        Assert.Equal(new SKRect(42, 0, 690, TerminalChrome.TitleHeight), application.State.titleDrag);
        Assert.Equal(new SKRect(), application.State.newHit);
        Assert.Equal(new SKRect(), application.State.dropdownHit);
        Assert.Equal(new SKRect(), application.State.sidebarDivider);

        application.ui.Settings.Setting(TerminalIds.WorkingDirectory);
        application.State.settingValue = "pending";
        application.inputController.Mouse.MouseDown(MouseAt(500, 15), MouseButton.Left);
        Assert.Equal(TerminalIds.WorkingDirectory, application.State.settingField);
        Assert.Null(application.config.WorkingDirectory);
        Assert.True(application.State.windowDragging || application.WindowHandle != 0);
        application.inputController.Mouse.MouseUp(MouseAt(500, 15), MouseButton.Left);
        Assert.False(application.State.windowDragging);

        var minimize = application.State.settingsRects.Single(value => value.Label == TerminalIds.Minimize).Rect;
        application.inputController.Mouse.MouseDown(MouseAt(minimize.MidX, minimize.MidY), MouseButton.Left);
        Assert.Null(application.State.settingField);
        Assert.Equal("pending", application.config.WorkingDirectory);
    }

    [Fact]
    public void AppearanceRendersAndSelectsDistinctThemePreviewsAndKeepsColorOverrides()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-themes-{Guid.NewGuid():N}.toml");
        try
        {
            using var application = MouseApplication(path);
            application.ui.Settings.ToggleSettings();
            application.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
            using var bitmap = new SKBitmap(1000, 620);
            using var canvas = new SKCanvas(bitmap);
            var bounds = new UiRect(0, 0, 1000, 620);
            application.ui.Render(canvas, bounds);

            var cards = application.State.settingsRects.Where(value => value.Label.StartsWith(TerminalIds.ThemePrefix, StringComparison.Ordinal)).ToArray();
            Assert.Equal(TerminalThemes.All.Select(theme => TerminalIds.ThemePrefix + theme.Id), cards.Select(value => value.Label));
            Assert.Equal(3, application.State.settingsThemeColumns);
            Assert.Equal(3, cards.Select(value => value.Rect.Left).Distinct().Count());
            Assert.Equal((TerminalThemes.All.Count + 2) / 3, cards.Select(value => value.Rect.Top).Distinct().Count());
            foreach (var theme in TerminalThemes.All)
            {
                var card = cards.Single(value => value.Label == TerminalIds.ThemePrefix + theme.Id).Rect;
                Assert.Equal(theme.Palette.Background, bitmap.GetPixel((int)card.Right - 15, (int)card.Top + 40));
            }
            Assert.DoesNotContain(application.State.settingsRects, value => value.Label == TerminalIds.Theme);

            var dark = application.State.Palette;
            var high = cards.Single(value => value.Label == TerminalIds.ThemePrefix + TerminalThemeIds.HighContrast).Rect;
            application.inputController.Mouse.MouseDown(MouseAt(high.MidX, high.MidY), MouseButton.Left);
            Assert.Equal(TerminalThemeIds.HighContrast, application.config.Theme);
            Assert.True(application.State.settingsDirty);
            Assert.Equal(TerminalThemes.Find(TerminalThemeIds.HighContrast).Palette, application.State.Palette);
            Assert.NotEqual(dark.Background, application.State.Palette.Background);
            application.ui.Render(canvas, bounds);
            Assert.Equal(application.State.Palette.Accent, bitmap.GetPixel((int)high.Right - 12, (int)high.Bottom - 17));

            application.config.Colors["primary.background"] = "#123456";
            application.config.Colors["primary.foreground"] = "#abcdef";
            application.config.Colors["cursor.cursor"] = "#fedcba";
            application.config.Colors["normal.red"] = "#010203";
            Assert.Equal(new SKColor(0x12, 0x34, 0x56), application.State.Palette.Background);
            Assert.Equal(new SKColor(0xab, 0xcd, 0xef), application.State.Palette.Foreground);
            Assert.Equal(new SKColor(0xfe, 0xdc, 0xba), application.State.Palette.Accent);
            Assert.Equal(new SKColor(1, 2, 3), application.State.AnsiColors()[1]);
            application.ui.Render(canvas, bounds);
            Assert.Equal(TerminalThemes.Find(TerminalThemeIds.HighContrast).Palette.Background, bitmap.GetPixel((int)high.Right - 15, (int)high.Top + 40));
            application.ui.Settings.SaveSettings();
            Assert.Equal(TerminalThemeIds.HighContrast, TerminalConfiguration.Load(path).Theme);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AppearanceSearchAndNarrowScrollingReachEveryTheme()
    {
        using var application = MouseApplication();
        application.ui.Settings.ToggleSettings();
        application.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
        application.State.settingsQuery = "midnight";
        Assert.Equal(TerminalIds.Theme, Assert.Single(application.ui.Settings.SearchResults()).Label);
        application.ui.Settings.OpenSearchResult();
        Assert.Equal(TerminalSettingsPage.Appearance, application.State.settingsPage);
        Assert.Equal(TerminalIds.ThemePrefix + TerminalThemeIds.Midnight, application.State.settingsHighlight);

        using var bitmap = new SKBitmap(400, 400);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 400, 400);
        application.ui.Render(canvas, bounds);
        Assert.Equal(1, application.State.settingsThemeColumns);
        Assert.Contains(application.State.settingsRects, value => value.Label == TerminalIds.ThemePrefix + TerminalThemeIds.Midnight);
        application.State.settingsScroll = 0;
        application.ui.Render(canvas, bounds);
        Assert.Contains(application.State.settingsRects, value => value.Label == TerminalIds.ThemePrefix + TerminalThemeIds.Dark);
        for (var index = 1; index <= TerminalThemes.All.Count - application.State.settingsVisibleRows; index++)
        {
            application.inputController.Mouse.MouseScroll(MouseAt(250, 200), new ScrollWheel(0, -1));
            application.ui.Render(canvas, bounds);
            Assert.Equal(index, application.State.settingsScroll);
            Assert.Contains(application.State.settingsRects, value => value.Label == TerminalIds.ThemePrefix + TerminalThemes.All[index].Id);
        }
        application.inputController.Mouse.MouseScroll(MouseAt(250, 200), new ScrollWheel(0, -1));
        application.ui.Render(canvas, bounds);
        Assert.Equal(TerminalThemes.All.Count - application.State.settingsVisibleRows, application.State.settingsScroll);
        Assert.Contains(application.State.settingsRects, value => value.Label == TerminalIds.ThemePrefix + TerminalThemes.All[^1].Id);
        application.ui.Settings.Setting(TerminalIds.ThemePrefix + TerminalThemeIds.SolarizedLight);
        Assert.Equal(TerminalThemes.Find(TerminalThemeIds.SolarizedLight).Palette, application.State.Palette);
        Assert.NotEqual(TerminalThemes.Find(TerminalThemeIds.Solarized).Palette.Background, application.State.Palette.Background);
    }

    [Fact]
    public void ThemeIdsKeepLegacyValuesAndNormalizeEditorNames()
    {
        var configuration = new TerminalConfiguration();
        foreach (var theme in TerminalThemes.All)
        {
            configuration.Theme = theme.Id;
            configuration.Normalize();
            Assert.Equal(theme.Id, configuration.Theme);
            configuration.Theme = theme.Name;
            configuration.Normalize();
            Assert.Equal(theme.Id, configuration.Theme);
        }
        configuration.Theme = "not-a-theme";
        configuration.Normalize();
        Assert.Equal(TerminalThemeIds.Dark, configuration.Theme);
        Assert.NotEqual(TerminalThemes.Find(TerminalThemeIds.Dark).Ansi[1], TerminalThemes.Find(TerminalThemeIds.Light).Ansi[1]);
    }

    [Fact]
    public void SharedCustomThemeRemainsSelectableWithoutReplacingBuiltInThemes()
    {
        var themes = TerminalThemes.Available("custom", "dark");
        Assert.Equal(TerminalThemes.All.Count + 1, themes.Count);
        Assert.Equal("custom", themes[^1].Id);
        Assert.Equal("custom", TerminalThemes.Find("custom").Name);
        Assert.Equal(TerminalThemes.Find(TerminalThemeIds.Dark).Palette, TerminalThemes.Find("custom", "dark").Palette);
        Assert.Equal(TerminalThemes.Find(TerminalThemeIds.Light).Palette, TerminalThemes.Find("custom", "light").Palette);
        Assert.Same(TerminalThemes.All, TerminalThemes.Available(TerminalThemeIds.Dark));
    }

    [Fact]
    public void OneAndKanagawaThemesHaveDistinctUiAndTerminalColors()
    {
        foreach (var (darkId, lightId, darkBackground, lightBackground) in new[]
        {
            (TerminalThemeIds.OneDark, TerminalThemeIds.OneLight, 0x282C34u, 0xFAFAFAu),
            (TerminalThemeIds.Kanagawa, TerminalThemeIds.KanagawaLight, 0x1F1F28u, 0xF2ECBCu)
        })
        {
            var dark = TerminalThemes.Find(darkId);
            var light = TerminalThemes.Find(lightId);
            Assert.Same(dark, TerminalThemes.Find(darkId, "dark"));
            Assert.Same(light, TerminalThemes.Find(darkId, "light"));
            Assert.Same(TerminalThemes.All, TerminalThemes.Available(darkId, "light"));
            Assert.Equal(darkId, dark.Id);
            Assert.Equal(lightId, light.Id);
            Assert.Equal(new SKColor((byte)(darkBackground >> 16), (byte)(darkBackground >> 8), (byte)darkBackground), dark.Palette.Background);
            Assert.Equal(new SKColor((byte)(lightBackground >> 16), (byte)(lightBackground >> 8), (byte)lightBackground), light.Palette.Background);
            Assert.NotEqual(dark.Palette.Foreground, light.Palette.Foreground);
            Assert.NotEqual(dark.Palette.Chrome, light.Palette.Chrome);
            Assert.NotEqual(dark.Palette.Selection, light.Palette.Selection);
            Assert.NotEqual(dark.Keyword, light.Keyword);
            Assert.NotEqual(dark.String, light.String);
            Assert.Equal(16, dark.Ansi.Count);
            Assert.Equal(16, light.Ansi.Count);
            Assert.NotEqual(dark.Ansi[1], light.Ansi[1]);
            Assert.NotEqual(dark.Ansi[8], light.Ansi[8]);
        }
        Assert.Equal("One Dark", TerminalThemes.Find(TerminalThemeIds.OneDark).Name);
        Assert.Equal("One Light", TerminalThemes.Find(TerminalThemeIds.OneLight).Name);
        Assert.Equal("Kanagawa Dark", TerminalThemes.Find(TerminalThemeIds.Kanagawa).Name);
        Assert.Equal("Kanagawa Light", TerminalThemes.Find(TerminalThemeIds.KanagawaLight).Name);
        Assert.Same(TerminalThemes.Find(TerminalThemeIds.OneLight), TerminalThemes.Find("One Dark Light"));
        Assert.Same(TerminalThemes.Find(TerminalThemeIds.KanagawaLight), TerminalThemes.Find("Kanagawa Light"));
        Assert.Same(TerminalThemes.Find(TerminalThemeIds.Light), TerminalThemes.Find("one", "light"));
        Assert.Same(TerminalThemes.All, TerminalThemes.Available("one", "light"));
    }

    [Fact]
    public void AppearanceSelectsAndSavesOneAndKanagawaVariants()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-theme-variants-{Guid.NewGuid():N}.toml");
        try
        {
            using var application = MouseApplication(path);
            application.ui.Settings.ToggleSettings();
            application.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
            foreach (var theme in TerminalThemes.All.Where(theme => theme.Id is TerminalThemeIds.OneDark or TerminalThemeIds.OneLight or TerminalThemeIds.Kanagawa or TerminalThemeIds.KanagawaLight))
            {
                application.State.settingsQuery = theme.Name;
                Assert.Equal(TerminalIds.Theme, Assert.Single(application.ui.Settings.SearchResults()).Label);
                application.ui.Settings.OpenSearchResult();
                Assert.Equal(TerminalIds.ThemePrefix + theme.Id, application.State.settingsHighlight);
                application.ui.Settings.Setting(TerminalIds.ThemePrefix + theme.Id);
                Assert.Equal(theme.Id, application.config.Theme);
                Assert.Equal(theme.Palette, application.State.Palette);
                Assert.Equal(theme.Ansi, application.State.AnsiColors());
                application.ui.Settings.SaveSettings();
                Assert.Equal(theme.Id, TerminalConfiguration.Load(path).Theme);
            }
        }
        finally { File.Delete(path); }
    }
}
