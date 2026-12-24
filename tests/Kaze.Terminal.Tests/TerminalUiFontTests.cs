namespace Kaze.Terminal.Tests;

using System.Globalization;
using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Fact]
    public void UiFontsKeepTheOriginalScaleAndAreIndependentOfTerminalText()
    {
        using var app = MouseApplication();
        var pane = app.layout.Add(shell: "kaze-missing-shell").Active!;
        var view = app.sessions.View(pane);
        var originalCell = view.CellHeight;
        Assert.Null(app.config.UiFontFamily);
        Assert.Equal(TerminalConfiguration.DefaultFontFamily, app.config.FontFamily);
        Assert.Equal(18, app.config.UiFontSize);
        Assert.Equal(18, app.State.font.Size);
        Assert.Equal(13, app.State.smallFont.Size);
        Assert.Equal(16, app.State.settingsLabelFont.Size);
        Assert.Equal(23, app.State.headingFont.Size);

        app.config.UiFontSize = 24;
        Assert.Equal(24, app.State.font.Size);
        Assert.Equal(24 * 13f / 18, app.State.smallFont.Size);
        Assert.Equal(24 * 16f / 18, app.State.settingsLabelFont.Size);
        Assert.Equal(24 * 23f / 18, app.State.headingFont.Size);
        Assert.Equal(originalCell, view.CellHeight);
        Assert.Equal(18, app.config.FontSize);

        var platform = app.State.font.Typeface!.FamilyName;
        var installed = TerminalFontOptions.Installed().FirstOrDefault(name => name != TerminalIds.System && !name.Equals(platform, StringComparison.OrdinalIgnoreCase));
        if (installed is not null)
        {
            app.config.UiFontFamily = installed;
            Assert.Equal(installed, app.State.font.Typeface!.FamilyName);
            Assert.Equal(installed, app.State.smallFont.Typeface!.FamilyName);
            Assert.Equal(installed, app.State.headingFont.Typeface!.FamilyName);
            Assert.Equal(installed, app.State.settingsLabelFont.Typeface!.FamilyName);
            app.config.UiFontSize = 25;
            Assert.Equal(installed, app.State.font.Typeface!.FamilyName);
            Assert.Equal(25, app.State.font.Size);
        }
        app.config.UiFontFamily = "Kaze Missing UI Font";
        Assert.Equal(platform, app.State.font.Typeface!.FamilyName);
        app.config.UiFontFamily = TerminalIds.System;
        Assert.Equal(platform, app.State.font.Typeface!.FamilyName);
        app.config.UiFontSize = 100;
        Assert.Equal(TerminalConfiguration.MaximumUiFontSize, app.State.font.Size);
        app.config.UiFontSize = 2;
        Assert.Equal(TerminalConfiguration.MinimumUiFontSize, app.State.font.Size);
        app.config.UiFontSize = float.NaN;
        Assert.Equal(TerminalConfiguration.DefaultUiFontSize, app.State.font.Size);
        app.config.FontSize = 25;
        app.sessions.ApplyConfiguration();
        Assert.Equal(18, app.State.font.Size);
        Assert.True(view.CellHeight > originalCell);
    }

    [Fact]
    public void UiFontSettingsAreAvailableInAppearanceAndFontAndSupportMouseAndKeyboard()
    {
        using var app = MouseApplication();
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var family = app.State.settingsFieldRects[TerminalIds.UiFontFamily];
        var size = app.State.settingsFieldRects[TerminalIds.UiFontSize];
        Assert.True(family.Bottom <= app.State.settingsRects.First(value => value.Label == TerminalIds.ThemePrefix + TerminalThemeIds.Dark).Rect.Top);
        Assert.True(family.Right < size.Left);
        app.inputController.Mouse.MouseDown(MouseAt(family.MidX, family.MidY), MouseButton.Left);
        Assert.Equal(TerminalIds.UiFontFamily, app.State.settingField);
        app.State.fontOptions = [TerminalIds.System, "Custom UI"];
        app.ui.Font.RefreshFonts();
        app.ui.Render(canvas, bounds);
        var option = app.State.fontOptionRects.Single(value => value.Label == "Custom UI").Rect;
        app.inputController.Mouse.MouseDown(MouseAt(option.MidX, option.MidY), MouseButton.Left);
        Assert.Equal("Custom UI", app.config.UiFontFamily);
        Assert.Equal(TerminalConfiguration.DefaultFontFamily, app.config.FontFamily);
        Assert.True(app.State.settingsDirty);

        app.ui.Render(canvas, bounds);
        app.inputController.Mouse.MouseDown(MouseAt(size.MidX, size.MidY), MouseButton.Left);
        var keyboard = KeyboardAt();
        Press(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.A, 0);
        Release(keyboard, Key.ControlLeft);
        foreach (var value in "2x2" + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + "5") app.inputController.Keyboard.KeyChar(keyboard, value);
        app.inputController.Keyboard.KeyDown(keyboard, Key.Enter, 0);
        Assert.Equal(22.5f, app.config.UiFontSize);
        Assert.Equal(22.5f, app.State.font.Size);
        app.ui.Settings.Setting(TerminalIds.UiFontSize);
        app.State.settingValue = "";
        Assert.False(app.ui.Settings.FinishField());
        Assert.Equal(TerminalStrings.UiFontSizeMustBeNumber, app.State.error);
        app.inputController.Keyboard.KeyDown(keyboard, Key.Escape, 0);
        Assert.Null(app.State.error);

        app.ui.Settings.SelectPage(TerminalSettingsPage.Font);
        app.ui.Render(canvas, bounds);
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.UiFontFamily);
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.UiFontSize);
        app.ui.Settings.Setting(TerminalIds.UiFontFamily);
        app.ui.Font.SelectFont(TerminalIds.System);
        Assert.Null(app.config.UiFontFamily);
        Assert.Equal(22.5f, app.config.UiFontSize);
        app.State.settingsQuery = "UI font family";
        Assert.Equal(TerminalIds.UiFontFamily, Assert.Single(app.ui.Settings.SearchResults()).Label);
        app.ui.Settings.OpenSearchResult();
        Assert.Equal(TerminalSettingsPage.Font, app.State.settingsPage);
        Assert.Equal(TerminalIds.UiFontFamily, app.State.settingField);
        Assert.True(app.State.fontDropdownOpen);
    }

    [Fact]
    public void TerminalFontDefaultsToTheBundleAndSystemCanBeSavedExplicitly()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-terminal-font-{Guid.NewGuid():N}.toml");
        try
        {
            File.WriteAllText(path, "[font]\nsize = 20\n");
            var config = TerminalConfiguration.Load(path);
            Assert.Equal(TerminalConfiguration.DefaultFontFamily, config.FontFamily);
            config.Save(path);
            Assert.DoesNotContain("family", File.ReadAllText(path));
            config.FontFamily = TerminalIds.System;
            config.Save(path);
            Assert.Equal(TerminalIds.System, TerminalConfiguration.Load(path).FontFamily);
            using var app = MouseApplication();
            app.config.UiFontFamily = TerminalConfiguration.DefaultFontFamily;
            Assert.Equal(TerminalConfiguration.DefaultFontFamily, app.State.font.Typeface!.FamilyName);
            app.config.UiFontFamily = "Kaze Missing UI Font";
            Assert.NotEqual(TerminalConfiguration.DefaultFontFamily, app.State.font.Typeface!.FamilyName);
            app.config.UiFontFamily = TerminalConfiguration.DefaultFontFamily;
            Assert.Equal(TerminalConfiguration.DefaultFontFamily, app.State.font.Typeface!.FamilyName);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void UiFontSettingsSaveReloadAndDiscardWithoutChangingTerminalFont()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-ui-font-{Guid.NewGuid():N}.toml");
        try
        {
            File.WriteAllText(path, "[font]\nfamily = 'Terminal Family'\nsize = 25\n[kaze]\nui_font_family = 'Initial UI'\nui_font_size = 19.5\n");
            var config = TerminalConfiguration.Load(path);
            using var watcher = new TerminalConfigurationWatcher(config, path);
            Assert.Equal("Initial UI", config.UiFontFamily);
            Assert.Equal(19.5f, config.UiFontSize);
            Assert.Equal("Terminal Family", config.FontFamily);
            Assert.Equal(25, config.FontSize);
            config.UiFontFamily = "Local UI";
            watcher.Save();
            Assert.Equal("Local UI", TerminalConfiguration.Load(path).UiFontFamily);
            Assert.Contains("ui_font_size = 19.5", File.ReadAllText(path));
            Assert.Equal("Terminal Family", TerminalConfiguration.Load(path).FontFamily);

            File.WriteAllText(path, "[font]\nfamily = 'Terminal Family'\nsize = 25\n[kaze]\nui_font_family = 'External UI'\nui_font_size = 21\n");
            Assert.True(watcher.Reload());
            Assert.Equal("External UI", config.UiFontFamily);
            Assert.Equal(21, config.UiFontSize);
            watcher.MarkConflict("kaze.ui_font_size");
            config.UiFontSize = 23;
            watcher.Save();
            Assert.Contains("kaze.ui_font_size", config.ConfigurationConflicts);
            Assert.Contains("ui_font_size = 21", File.ReadAllText(path));
            config.UiFontSize = 21;
            watcher.Save();
            Assert.Empty(config.ConfigurationConflicts);

            using var app = HeadlessWindow.Application(new LaunchOptions { Config = path, Restore = false });
            app.ui.Settings.ToggleSettings();
            app.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
            app.ui.Settings.Setting(TerminalIds.UiFontFamily);
            app.ui.Font.SelectFont("Temporary UI");
            app.ui.Settings.Setting(TerminalIds.UiFontSize);
            app.State.settingValue = "28";
            Assert.True(app.ui.Settings.FinishField());
            app.ui.Settings.Setting(TerminalIds.Close);
            Assert.Equal("External UI", app.config.UiFontFamily);
            Assert.Equal(21, app.config.UiFontSize);
            Assert.Equal(21, app.State.font.Size);
            Assert.Equal(25, app.config.FontSize);

            File.WriteAllText(path, "[kaze]\nui_font_size = 'invalid'\n");
            Assert.Contains("kaze.ui_font_size", Assert.Throws<IOException>(() => TerminalConfiguration.Load(path)).Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AppearanceTypographyRemainsUsableAtNarrowWidthsAndLargerSizes()
    {
        using var app = MouseApplication();
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
        using var bitmap = new SKBitmap(400, 400);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 400, 400);
        app.ui.Render(canvas, bounds);
        var style = app.State.settingsFieldRects[TerminalIds.UiStyle];
        var family = app.State.settingsFieldRects[TerminalIds.UiFontFamily];
        var size = app.State.settingsFieldRects[TerminalIds.UiFontSize];
        Assert.True(style.Bottom < family.Top);
        Assert.True(family.Width >= 100);
        Assert.True(size.Width >= 68);
        Assert.Equal(2, app.State.settingsVisibleRows);
        app.config.UiFontSize = 32;
        app.ui.Render(canvas, bounds);
        Assert.True(app.State.settingsFieldRects[TerminalIds.UiFontFamily].Height > family.Height);
        Assert.True(app.State.settingsFieldRects[TerminalIds.UiFontSize].Right < bounds.Width);
        var opacity = app.State.settingsFieldRects[TerminalIds.BackgroundOpacity];
        var largeFamily = app.State.settingsFieldRects[TerminalIds.UiFontFamily];
        Assert.True(largeFamily.Top - 6 - (opacity.MidY + 4) >= 23);
        var theme = app.State.settingsRects.First(value => value.Label.StartsWith(TerminalIds.ThemePrefix, StringComparison.Ordinal)).Rect;
        Assert.True(largeFamily.Bottom + 4 <= theme.Top);
        app.State.settingsQuery = "UI font size";
        Assert.Equal(TerminalIds.UiFontSize, Assert.Single(app.ui.Settings.SearchResults()).Label);
        app.ui.Settings.OpenSearchResult();
        Assert.Equal(TerminalIds.UiFontSize, app.State.settingField);
    }
}
