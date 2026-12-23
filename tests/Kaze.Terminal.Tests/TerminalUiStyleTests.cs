namespace Kaze.Terminal.Tests;

using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Fact]
    public void UiStyleDefaultsToTheOriginalLookAndWinUi3KeepsThemeAndCustomColors()
    {
        using var app = MouseApplication();
        Assert.Equal(TerminalUiStyle.Default, app.config.UiStyle);
        Assert.Equal(TerminalThemes.Find(TerminalThemeIds.Dark).Palette, app.State.Palette);
        var original = app.State.Palette;
        app.config.UiStyle = TerminalUiStyle.WinUi3;
        var styled = app.State.Palette;
        Assert.Equal(TerminalUiStyle.WinUi3, styled.Style);
        Assert.Equal(original.Background, styled.Background);
        Assert.Equal(original.Foreground, styled.Foreground);
        Assert.Equal(original.Accent, styled.Accent);
        Assert.NotEqual(original.Chrome, styled.Chrome);
        Assert.NotEqual(original.Hover, styled.Hover);
        Assert.NotEqual(original.Active, styled.Active);
        Assert.True(TerminalChrome.Contrast(styled.Foreground, styled.Chrome) >= 4.5);
        Assert.True(TerminalChrome.Contrast(styled.Foreground, styled.Hover) >= 4.5);
        Assert.True(TerminalChrome.Contrast(styled.Foreground, styled.Active) >= 4.5);

        app.config.SetTheme(TerminalThemeIds.Light);
        styled = app.State.Palette;
        Assert.Equal(TerminalThemes.Find(TerminalThemeIds.Light).Palette.Background, styled.Background);
        Assert.NotEqual(original.Chrome, styled.Chrome);
        app.config.Colors["primary.background"] = "#123456";
        app.config.Colors["primary.foreground"] = "#abcdef";
        app.config.Colors["cursor.cursor"] = "#fedcba";
        Assert.Equal(new SKColor(0x12, 0x34, 0x56), app.State.Palette.Background);
        Assert.Equal(new SKColor(0xab, 0xcd, 0xef), app.State.Palette.Foreground);
        Assert.Equal(new SKColor(0xfe, 0xdc, 0xba), app.State.Palette.Accent);
        app.config.SetTheme(TerminalThemeIds.HighContrast);
        var contrast = app.State.Palette;
        Assert.Equal(TerminalThemes.Find(TerminalThemeIds.HighContrast).Palette.Chrome, contrast.Chrome);
        Assert.Equal(TerminalThemes.Find(TerminalThemeIds.HighContrast).Palette.Border, contrast.Border);
        Assert.Equal(TerminalUiStyle.WinUi3, contrast.Style);
        app.config.UiStyle = TerminalUiStyle.Default;
        Assert.Equal(TerminalUiStyle.Default, app.State.Palette.Style);
        app.config.SetTheme(TerminalThemeIds.Dark);
        app.config.Colors.Clear();
        Assert.Equal(original, app.State.Palette);
    }

    [Fact]
    public void UiStyleIsSelectableWithMouseAndKeyboardAndSearchFindsIt()
    {
        using var app = MouseApplication();
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var field = app.State.settingsFieldRects[TerminalIds.UiStyle];
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.UiStyle && value.Rect == field);
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.ThemePrefix + TerminalThemeIds.Dark);
        Assert.DoesNotContain(app.State.settingsRects, value => value.Label == TerminalIds.Theme);
        app.inputController.Mouse.MouseDown(MouseAt(field.MidX, field.MidY), MouseButton.Left);
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalIds.UiStyle, app.State.settingsDropdown);
        Assert.Equal(["default", "winui3"], app.State.settingsDropdownRects.Select(value => value.Value));
        var winui = app.State.settingsDropdownRects.Single(value => value.Value == "winui3").Rect;
        app.inputController.Mouse.MouseDown(MouseAt(winui.MidX, winui.MidY), MouseButton.Left);
        Assert.Equal(TerminalUiStyle.WinUi3, app.config.UiStyle);
        Assert.True(app.State.settingsDirty);
        Assert.Null(app.State.settingsDropdown);
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalUiStyle.WinUi3, app.State.Palette.Style);
        app.inputController.Mouse.MouseDown(MouseAt(field.MidX, field.MidY), MouseButton.Left);
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.Home, 0);
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.Enter, 0);
        Assert.Equal(TerminalUiStyle.Default, app.config.UiStyle);

        app.State.settingsQuery = "WinUI 3";
        Assert.Equal(TerminalIds.UiStyle, Assert.Single(app.ui.Settings.SearchResults()).Label);
        app.ui.Settings.OpenSearchResult();
        Assert.Equal(TerminalSettingsPage.Appearance, app.State.settingsPage);
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalIds.UiStyle, app.State.settingsDropdown);
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.End, 0);
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.Enter, 0);
        Assert.Equal(TerminalUiStyle.WinUi3, app.config.UiStyle);
        app.ui.Settings.Setting(TerminalIds.Close);
        Assert.Equal(TerminalUiStyle.Default, app.config.UiStyle);
    }

    [Fact]
    public void UiStyleSavesReloadsAndTracksConflictsIndependentlyOfThemes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-style-{Guid.NewGuid():N}.toml");
        try
        {
            File.WriteAllText(path, "[colors]\ntheme = 'one'\ntheme_mode = 'dark'\n[kaze]\nui_style = 'winui3'\n");
            var config = TerminalConfiguration.Load(path);
            using var watcher = new TerminalConfigurationWatcher(config, path);
            Assert.Equal(TerminalUiStyle.WinUi3, config.UiStyle);
            config.SetTheme(TerminalThemeIds.Light);
            watcher.Save();
            Assert.Equal(TerminalUiStyle.WinUi3, TerminalConfiguration.Load(path).UiStyle);
            Assert.Equal(TerminalThemeIds.Light, TerminalConfiguration.Load(path).Theme);
            config.UiStyle = TerminalUiStyle.Default;
            File.WriteAllText(path, "[colors]\ntheme = 'one'\ntheme_mode = 'light'\n[font]\nsize = 25\n[kaze]\nui_style = 'default'\n");
            Assert.True(watcher.Reload());
            Assert.Equal(TerminalUiStyle.Default, config.UiStyle);
            Assert.Equal(25, config.FontSize);
            Assert.Empty(config.ConfigurationConflicts);
            File.WriteAllText(path, "[colors]\ntheme = 'one'\ntheme_mode = 'light'\n[font]\nsize = 25\n[kaze]\nui_style = 'winui3'\n");
            Assert.True(watcher.Reload());
            Assert.Equal(TerminalUiStyle.WinUi3, config.UiStyle);
            watcher.MarkConflict("kaze.ui_style");
            config.UiStyle = TerminalUiStyle.Default;
            watcher.Save();
            Assert.Contains("kaze.ui_style", config.ConfigurationConflicts);
            Assert.Contains("ui_style = 'winui3'", File.ReadAllText(path));
            config.UiStyle = TerminalUiStyle.WinUi3;
            watcher.Save();
            Assert.Empty(config.ConfigurationConflicts);
            config.UiStyle = TerminalUiStyle.Default;
            watcher.Save();
            Assert.Equal(TerminalUiStyle.Default, TerminalConfiguration.Load(path).UiStyle);
            Assert.Contains("ui_style = 'default'", File.ReadAllText(path));
            File.WriteAllText(path, "[kaze]\nui_style = 'other'\n");
            Assert.Contains("kaze.ui_style", Assert.Throws<IOException>(() => TerminalConfiguration.Load(path)).Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void UiStyleChangesTheTabIndicatorAndKeepsThePaneAndSettingsHits()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        using var bitmap = new SKBitmap(400, 400);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 400, 400);
        app.ui.Render(canvas, bounds);
        var originalTab = app.State.tabRects.Single(value => value.Tab == tab).Rect;
        var originalPane = app.State.paneRects.Single().Rect;
        Assert.Equal(originalTab.Width, app.State.Indicator.Width);
        Assert.Equal(2, app.State.Indicator.Height);
        app.config.UiStyle = TerminalUiStyle.WinUi3;
        app.ui.Render(canvas, bounds);
        Assert.Equal(originalTab, app.State.tabRects.Single(value => value.Tab == tab).Rect);
        Assert.Equal(originalPane, app.State.paneRects.Single().Rect);
        Assert.Equal(18, app.State.Indicator.Width);
        Assert.Equal(3, app.State.Indicator.Height);
        Assert.Equal(app.State.Palette.Accent, bitmap.GetPixel((int)app.State.Indicator.MidX, (int)app.State.Indicator.MidY));
        app.config.VerticalTabs = true;
        app.config.Transitions = false;
        app.ui.Render(canvas, bounds);
        Assert.Equal(3, app.State.Indicator.Width);
        Assert.Equal(16, app.State.Indicator.Height);
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
        app.ui.Render(canvas, bounds);
        Assert.True(app.State.settingsFieldRects[TerminalIds.UiStyle].Width >= 112);
        Assert.True(app.State.settingsFieldRects[TerminalIds.UiStyle].Bottom < app.State.settingsRects.First(value => value.Label == TerminalIds.ThemePrefix + TerminalThemeIds.Dark).Rect.Top);
    }
}
