namespace Kaze.Terminal.Tests;

using Kaze.Rendering;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using Silk.NET.Input;
using SkiaSharp;

public sealed class TerminalTransparencyTests
{
    [Fact]
    public void RustAppearanceKeysLoadSaveAndReloadWithoutChangingImports()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-transparency-");
        try
        {
            var path = Path.Combine(directory.FullName, "main.toml");
            var import = Path.Combine(directory.FullName, "shared.toml");
            File.WriteAllText(path, """
                imports = ['shared.toml']
                [appearance]
                background_opacity = 0.6
                [kaze]
                custom = 'keep'
                """);
            File.WriteAllText(import, "[appearance]\nbackground_opacity = 0.75\nbackground_blur = true\n");
            var imported = File.ReadAllText(import);
            var config = TerminalConfiguration.Load(path);
            Assert.Equal(0.75f, config.BackgroundOpacity);
            Assert.True(config.BackgroundBlur);
            config.BackgroundOpacity = 0.3f;
            config.BackgroundBlur = false;
            config.Save(path);
            Assert.Equal(imported, File.ReadAllText(import));
            var written = Tomlyn.Toml.ToModel(File.ReadAllText(path));
            var appearance = Assert.IsType<Tomlyn.Model.TomlTable>(written["appearance"]);
            Assert.Equal(0.3d, appearance["background_opacity"]);
            Assert.Equal(false, appearance["background_blur"]);
            var loaded = TerminalConfiguration.Load(path);
            Assert.Equal(0.75f, loaded.BackgroundOpacity);
            Assert.True(loaded.BackgroundBlur);
            File.Delete(import);
            loaded = TerminalConfiguration.Load(path);
            Assert.Equal(0.3f, loaded.BackgroundOpacity);
            Assert.False(loaded.BackgroundBlur);
            Assert.Contains("custom = 'keep'", File.ReadAllText(path));
            using var watcher = new TerminalConfigurationWatcher(loaded, path);
            File.WriteAllText(path, "[appearance]\nbackground_opacity = 0\nbackground_blur = true\n");
            Assert.True(watcher.Reload());
            Assert.Equal(0, loaded.BackgroundOpacity);
            Assert.True(loaded.BackgroundBlur);
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData("-0.1")]
    [InlineData("1.1")]
    [InlineData("nan")]
    [InlineData("inf")]
    [InlineData("'invalid'")]
    public void InvalidAppearanceOpacityIsRejectedWithoutLosingThePreviousConfiguration(string value)
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-transparency-{Guid.NewGuid():N}.toml");
        try
        {
            File.WriteAllText(path, "[appearance]\nbackground_opacity = 0.8\n");
            var config = TerminalConfiguration.Load(path);
            using var watcher = new TerminalConfigurationWatcher(config, path);
            File.WriteAllText(path, $"[appearance]\nbackground_opacity = {value}\n");
            Assert.Contains("appearance.background_opacity", Assert.Throws<IOException>(() => TerminalConfiguration.Load(path)).Message);
            Assert.True(watcher.Reload());
            Assert.Contains("appearance.background_opacity", watcher.Error);
            Assert.Equal(0.8f, config.BackgroundOpacity);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AppearanceDefaultsAndAlacrittyImportMatchTheRustKeys()
    {
        var config = new TerminalConfiguration();
        Assert.Equal(1, config.BackgroundOpacity);
        Assert.False(config.BackgroundBlur);
        config.BackgroundOpacity = -2;
        Assert.Equal(0, config.BackgroundOpacity);
        config.BackgroundOpacity = 2;
        Assert.Equal(1, config.BackgroundOpacity);
        config.BackgroundOpacity = float.NaN;
        Assert.Equal(1, config.BackgroundOpacity);
        var path = Path.Combine(Path.GetTempPath(), $"kaze-transparency-{Guid.NewGuid():N}.toml");
        try
        {
            File.WriteAllText(path, "[window]\nopacity = 0.75\nblur = true\n");
            TerminalAlacrittyImport.Import(path, config);
            Assert.Equal(0.75f, config.BackgroundOpacity);
            Assert.True(config.BackgroundBlur);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void WindowsBlurUsesRustAcrylicPolicyAndFallsBackToTransparentWithoutSystemEffects()
    {
        Assert.Equal((0, 0, 0u), NativeWindowTransparency.WindowsPolicy(false, false, true));
        Assert.Equal((0, 0, 0u), NativeWindowTransparency.WindowsPolicy(false, true, true));
        Assert.Equal((2, 2, 0u), NativeWindowTransparency.WindowsPolicy(true, false, true));
        Assert.Equal((2, 2, 0u), NativeWindowTransparency.WindowsPolicy(true, true, false));
        Assert.Equal((4, 0, 0x01000000u), NativeWindowTransparency.WindowsPolicy(true, true, true));
    }

    [Fact]
    public void AppearanceWarnsWhenWindowsBlurIsUnavailableWithoutChangingTheSetting()
    {
        if (!OperatingSystem.IsWindows()) return;
        var configuration = new TerminalConfiguration { BackgroundOpacity = 0.5f, BackgroundBlur = true };
        using var app = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: configuration);
        var transparency = new NativeWindowTransparency();
        if (!transparency.WindowsBlurDisabled) return;
        Assert.True(app.WindowsBlurUnavailable);
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
        using var bitmap = new SKBitmap(816, 639);
        using var canvas = new SKCanvas(bitmap);
        app.ui.Render(canvas, new UiRect(0, 0, 816, 639));
        var warning = app.State.Palette.Warning;
        Assert.Contains(Enumerable.Range(570, 30).SelectMany(y => Enumerable.Range(260, 350).Select(x => bitmap.GetPixel(x, y))),
            color => color.Red == warning.Red && color.Green == warning.Green && color.Blue == warning.Blue && color.Alpha > 0);
        Assert.True(configuration.BackgroundBlur);
        Assert.Equal(0.5f, configuration.BackgroundOpacity);
        Assert.Contains("Transparency effects", TerminalStrings.WindowsBlurHint);
        configuration.BackgroundOpacity = 1;
        Assert.False(app.WindowsBlurUnavailable);
    }

    [Fact]
    public void SettingsEditSaveDiscardAndSearchTransparencyWithoutFadingForeground()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-transparency-{Guid.NewGuid():N}.toml");
        try
        {
            using var app = HeadlessWindow.Application(new LaunchOptions { Config = path, Restore = false });
            Assert.True(app.window.TransparentFramebuffer);
            app.ui.Settings.ToggleSettings();
            app.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
            Assert.Contains(app.ui.Settings.SettingsRows(), value => value.Label == TerminalIds.BackgroundOpacity && value.Value == "1");
            app.ui.Settings.Setting(TerminalIds.BackgroundOpacity);
            app.State.settingValue = "0.5";
            Assert.True(app.ui.Settings.FinishField());
            Assert.Equal(0.5f, app.config.BackgroundOpacity);
            Assert.Equal(128, app.State.Palette.Background.Alpha);
            Assert.Equal(255, app.State.Palette.Foreground.Alpha);
            Assert.Equal(255, app.State.Palette.Accent.Alpha);
            app.ui.Settings.Setting(TerminalIds.BackgroundBlur);
            Assert.True(app.config.BackgroundBlur);
            app.ui.Settings.SaveSettings();
            Assert.Equal(0.5f, TerminalConfiguration.Load(path).BackgroundOpacity);
            Assert.True(TerminalConfiguration.Load(path).BackgroundBlur);
            app.ui.Settings.Setting(TerminalIds.BackgroundOpacity);
            app.State.settingValue = "2";
            Assert.False(app.ui.Settings.FinishField());
            Assert.Equal(TerminalStrings.BackgroundOpacityMustBeNumber, app.State.error);
            app.ui.Settings.Setting(TerminalIds.Close);
            Assert.Equal(0.5f, app.config.BackgroundOpacity);
            app.ui.Settings.ToggleSettings();
            app.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
            app.ui.Settings.Setting(TerminalIds.BackgroundOpacity);
            app.State.settingValue = "0";
            Assert.True(app.ui.Settings.FinishField());
            app.ui.Settings.Setting(TerminalIds.BackgroundBlur);
            app.ui.Settings.Setting(TerminalIds.Back);
            Assert.Equal(0.5f, app.config.BackgroundOpacity);
            Assert.True(app.config.BackgroundBlur);
            app.ui.Settings.ToggleSettings();
            app.State.settingsQuery = "opacity";
            Assert.Equal(TerminalIds.BackgroundOpacity, Assert.Single(app.ui.Settings.SearchResults()).Label);
            app.ui.Settings.OpenSearchResult();
            Assert.Equal(TerminalSettingsPage.Appearance, app.State.settingsPage);
            Assert.Equal(TerminalIds.BackgroundOpacity, app.State.settingField);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(400, 400)]
    [InlineData(816, 639)]
    [InlineData(1000, 620)]
    public void AppearanceTransparencyControlsRemainClickableWithoutOverlappingTypography(int width, int height)
    {
        using var app = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration());
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Appearance);
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, width, height);
        app.ui.Render(canvas, bounds);
        var opacity = app.State.settingsFieldRects[TerminalIds.BackgroundOpacity];
        var blur = app.State.settingsFieldRects[TerminalIds.BackgroundBlur];
        var family = app.State.settingsFieldRects[TerminalIds.UiFontFamily];
        var size = app.State.settingsFieldRects[TerminalIds.UiFontSize];
        var style = app.State.settingsFieldRects[TerminalIds.UiStyle];
        Assert.True(opacity.Bottom <= family.Top);
        Assert.True(blur.Bottom <= family.Top);
        Assert.True(opacity.Top >= style.Bottom);
        Assert.True(opacity.Width >= 50);
        Assert.True(family.Top - 6 - (opacity.MidY + 4) >= 16);
        Assert.True(size.Top - 6 - (blur.MidY + 4) >= 16);
        var theme = app.State.settingsRects.First(value => value.Label.StartsWith(TerminalIds.ThemePrefix, StringComparison.Ordinal)).Rect;
        Assert.True(family.Bottom + 4 <= theme.Top);
        Assert.True(size.Bottom + 4 <= theme.Top);
        app.inputController.Mouse.MouseDown(TerminalUiTests.MouseAt(opacity.MidX, opacity.MidY), MouseButton.Left);
        Assert.Equal(TerminalIds.BackgroundOpacity, app.State.settingField);
        app.State.settingValue = "0.4";
        Assert.True(app.ui.Settings.FinishField());
        app.inputController.Mouse.MouseDown(TerminalUiTests.MouseAt(blur.Right - 8, blur.MidY), MouseButton.Left);
        Assert.True(app.config.BackgroundBlur);
        Assert.Equal(0.4f, app.config.BackgroundOpacity);
    }

    [Theory]
    [InlineData(true, 1, 255)]
    [InlineData(true, 0.5f, 128)]
    [InlineData(true, 0, 0)]
    [InlineData(false, 0.5f, 255)]
    public void WindowRendersTransparentBackgroundAndKeepsTerminalTextOpaque(bool compositor, float opacity, int alpha)
    {
        using var app = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration { BackgroundOpacity = opacity, Transitions = false });
        var tab = app.layout.Add(shell: "missing-shell");
        tab.Active!.Session!.Buffer.Write("X");
        var renderer = new TestRenderer(compositor);
        app.renderer = renderer;
        app.Render();
        Assert.Equal(alpha, renderer.Bitmap.GetPixel(400, 300).Alpha);
        Assert.Equal(255, app.State.Palette.Foreground.Alpha);
        Assert.Contains(Enumerable.Range(0, renderer.Bitmap.Width * renderer.Bitmap.Height).Select(index => renderer.Bitmap.GetPixel(index % renderer.Bitmap.Width, index / renderer.Bitmap.Width)),
            pixel => pixel.Alpha == 255 && pixel != app.State.Palette.Background.WithAlpha(255));
        app.config.BackgroundOpacity = 1;
        app.Render();
        Assert.Equal(255, renderer.Bitmap.GetPixel(400, 300).Alpha);
        Assert.Equal(app.State.Palette.Background, renderer.Bitmap.GetPixel(400, 300));
    }

    [Theory]
    [InlineData(true, 0.5f, 128, 0)]
    [InlineData(true, 0.5f, 128, 100)]
    [InlineData(true, 0, 0, 100)]
    [InlineData(true, 1, 255, 100)]
    [InlineData(false, 0.5f, 255, 100)]
    public void ScrollbarTrackMatchesTheTerminalBackgroundWithAndWithoutHistory(bool compositor, float opacity, int alpha, int history)
    {
        using var app = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration { BackgroundOpacity = opacity, Transitions = false });
        app.config.Colors["primary.background"] = "#203040";
        var tab = app.layout.Add(shell: "missing-shell");
        var pane = tab.Active!;
        var buffer = pane.Session!.Buffer;
        for (var index = 0; index < history; index++) buffer.Write("line\r\n");
        var renderer = new TestRenderer(compositor);
        app.renderer = renderer;
        app.Render();
        var track = app.State.scrollbars.Single(value => ReferenceEquals(value.Pane, pane)).Geometry.Track;
        var x = (int)track.Left + 2;
        var y = (int)track.Top + 8;
        var content = renderer.Bitmap.GetPixel(x - 15, y);
        var scrollbar = renderer.Bitmap.GetPixel(x, y);
        Assert.Equal(alpha, scrollbar.Alpha);
        Assert.Equal(content, scrollbar);
        if (alpha > 0) Assert.Equal(app.State.Palette.Background.WithAlpha((byte)alpha), scrollbar);
    }

    [Theory]
    [InlineData(0f, TerminalUiStyle.Default, TerminalThemeIds.Dark)]
    [InlineData(0.5f, TerminalUiStyle.WinUi3, TerminalThemeIds.Light)]
    [InlineData(1f, TerminalUiStyle.Default, TerminalThemeIds.HighContrast)]
    public void ContextAndProfileMenusKeepOpaqueSurfacesAndHover(float opacity, TerminalUiStyle style, string theme)
    {
        using var app = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration { BackgroundOpacity = opacity, UiStyle = style, Theme = theme });
        app.layout.Add(shell: "missing-shell");
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        var palette = app.State.Palette;
        Assert.Equal((byte)Math.Round(opacity * 255), palette.Chrome.Alpha);
        foreach (var name in new[] { "pane", "profiles" })
        {
            app.ui.Menu.ShowMenu(name, new SKPoint(60, 100));
            app.State.hover = new SKPoint(-1, -1);
            canvas.Clear(SKColors.Transparent);
            app.ui.Render(canvas, bounds);
            var normal = app.State.menuRects[1].Rect;
            Assert.Equal(palette.Chrome.WithAlpha(255), bitmap.GetPixel((int)normal.Left + 2, (int)normal.MidY));
            var hovered = app.State.menuRects[0].Rect;
            app.State.hover = new SKPoint(hovered.Left + 2, hovered.MidY);
            canvas.Clear(SKColors.Transparent);
            app.ui.Render(canvas, bounds);
            Assert.Equal(palette.Hover.WithAlpha(255), bitmap.GetPixel((int)hovered.Left + 2, (int)hovered.MidY));
            Assert.Equal(palette.Chrome.WithAlpha(255), bitmap.GetPixel((int)normal.Left + 2, (int)normal.MidY));
        }
    }

    [Theory]
    [InlineData(0f, TerminalUiStyle.Default, TerminalThemeIds.Dark)]
    [InlineData(0.5f, TerminalUiStyle.WinUi3, TerminalThemeIds.Light)]
    [InlineData(1f, TerminalUiStyle.Default, TerminalThemeIds.HighContrast)]
    public void SettingsDropdownKeepsOpaqueSurfacesAndSelectionWithoutChangingSettingsOpacity(float opacity, TerminalUiStyle style, string theme)
    {
        using var app = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration { BackgroundOpacity = opacity, UiStyle = style, Theme = theme });
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Terminal);
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);
        app.ui.Settings.ToggleDropdown(TerminalIds.ScrollbackMode);
        app.State.hover = new SKPoint(-1, -1);
        canvas.Clear(SKColors.Transparent);
        app.ui.Render(canvas, bounds);
        var palette = app.State.Palette;
        var normal = app.State.settingsDropdownRects.Single(value => value.Value == "page").Rect;
        var selected = app.State.settingsDropdownRects.Single(value => value.Value == "ring").Rect;
        Assert.Equal(palette.Chrome.WithAlpha(255), bitmap.GetPixel((int)normal.Left + 2, (int)normal.MidY));
        Assert.Equal(palette.Hover.WithAlpha(255), bitmap.GetPixel((int)selected.Left + 2, (int)selected.MidY));
        var outside = bitmap.GetPixel(795, 50);
        if (opacity == 0) Assert.Equal(0, outside.Alpha);
        else Assert.Equal(palette.Background, outside);
        Assert.Equal((byte)Math.Round(opacity * 255), palette.Chrome.Alpha);
    }

    [Theory]
    [InlineData(0f, TerminalUiStyle.Default, TerminalThemeIds.Dark)]
    [InlineData(0.5f, TerminalUiStyle.WinUi3, TerminalThemeIds.Light)]
    [InlineData(1f, TerminalUiStyle.Default, TerminalThemeIds.HighContrast)]
    public void FontDropdownKeepsOpaqueSurfacesAndSelection(float opacity, TerminalUiStyle style, string theme)
    {
        using var app = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration { BackgroundOpacity = opacity, UiStyle = style, Theme = theme });
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Font);
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);
        app.State.fontOptions = [TerminalIds.System, "Custom UI"];
        app.ui.Font.FocusFont(TerminalIds.UiFontFamily);
        app.State.hover = new SKPoint(-1, -1);
        canvas.Clear(SKColors.Transparent);
        app.ui.Render(canvas, bounds);
        var palette = app.State.Palette;
        var normal = app.State.fontOptionRects.Single(value => value.Label == "Custom UI").Rect;
        var selected = app.State.fontOptionRects.Single(value => value.Label == TerminalIds.System).Rect;
        Assert.Equal(palette.Chrome.WithAlpha(255), bitmap.GetPixel((int)normal.Left + 2, (int)normal.MidY));
        Assert.Equal(palette.Hover.WithAlpha(255), bitmap.GetPixel((int)selected.Left + 2, (int)selected.MidY));
        Assert.Equal((byte)Math.Round(opacity * 255), palette.Chrome.Alpha);
    }

    [Theory]
    [InlineData(0f, TerminalUiStyle.Default, TerminalThemeIds.Dark)]
    [InlineData(0.5f, TerminalUiStyle.WinUi3, TerminalThemeIds.Light)]
    [InlineData(1f, TerminalUiStyle.Default, TerminalThemeIds.HighContrast)]
    public void DialogsKeepOpaqueCardsAndInputsWithoutMakingTheBackdropOpaque(float opacity, TerminalUiStyle style, string theme)
    {
        using var app = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration { BackgroundOpacity = opacity, UiStyle = style, Theme = theme });
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        var palette = app.State.Palette;
        foreach (var dialog in new[] { TerminalIds.About, TerminalIds.CloseWindow, TerminalIds.RenameGroup })
        {
            if (dialog == TerminalIds.About) app.State.overlay = dialog;
            else if (dialog == TerminalIds.CloseWindow) app.ui.Overlay.ConfirmClose();
            else { app.ui.Overlay.DismissClose(); app.ui.Overlay.RenameGroup("Work"); }
            app.State.hover = new SKPoint(-1, -1);
            canvas.Clear(SKColors.Transparent);
            app.ui.Render(canvas, bounds);
            Assert.Equal(palette.Chrome.WithAlpha(255), bitmap.GetPixel(400, 220));
            Assert.Equal(SKColors.Black.WithAlpha(125), bitmap.GetPixel(20, 100));
            if (dialog == TerminalIds.RenameGroup)
            {
                var input = app.State.overlayRects.Single(value => value.Label == TerminalIds.Input).Rect;
                Assert.Equal(palette.Background.WithAlpha(255), bitmap.GetPixel((int)input.Left + 2, (int)input.Top + 8));
            }
            Assert.Equal((byte)Math.Round(opacity * 255), app.State.Palette.Chrome.Alpha);
        }
    }

    [Theory]
    [InlineData(0f, TerminalUiStyle.Default, TerminalThemeIds.Dark)]
    [InlineData(0.5f, TerminalUiStyle.WinUi3, TerminalThemeIds.Light)]
    [InlineData(1f, TerminalUiStyle.Default, TerminalThemeIds.HighContrast)]
    public void CommandPaletteKeepsOpaqueCardInputAndSelectionWithoutMakingTheBackdropOpaque(float opacity, TerminalUiStyle style, string theme)
    {
        using var app = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration { BackgroundOpacity = opacity, UiStyle = style, Theme = theme });
        app.ui.Overlay.OpenCommandPalette();
        app.State.hover = new SKPoint(-1, -1);
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        app.ui.Render(canvas, new UiRect(0, 0, 800, 600));
        var palette = app.State.Palette;
        var card = app.State.overlayRects.Single(value => value.Label == TerminalIds.CommandPalette).Rect;
        var input = app.State.overlayRects.Single(value => value.Label == TerminalIds.Input).Rect;
        var selected = app.State.paletteRects[0].Rect;
        var normal = app.State.paletteRects[1].Rect;
        Assert.Equal(palette.Chrome.WithAlpha(255), bitmap.GetPixel((int)card.Left + 8, (int)card.Top + 8));
        Assert.Equal(palette.Background.WithAlpha(255), bitmap.GetPixel((int)input.Left + 2, (int)input.Top + 8));
        Assert.Equal(palette.Active.WithAlpha(255), bitmap.GetPixel((int)selected.Left + 2, (int)selected.MidY));
        Assert.Equal(palette.Chrome.WithAlpha(255), bitmap.GetPixel((int)normal.Left + 2, (int)normal.MidY));
        Assert.Equal(SKColors.Black.WithAlpha(110), bitmap.GetPixel(20, 100));
        Assert.Equal((byte)Math.Round(opacity * 255), palette.Chrome.Alpha);
    }

    [Fact]
    public void PopupPaletteRestoresOnlySurfaceAlphaAcrossThemesAndStyles()
    {
        foreach (var theme in TerminalThemes.All)
        foreach (var style in Enum.GetValues<TerminalUiStyle>())
        foreach (var opacity in new[] { 0f, 0.5f, 1f })
        {
            var original = TerminalChrome.StylePalette(theme.Palette, style);
            var faded = TerminalChrome.BackgroundOpacity(original, opacity);
            var popup = TerminalChrome.PopupPalette(faded);
            Assert.Equal(original, popup);
            Assert.Equal((byte)Math.Round(opacity * 255), faded.Chrome.Alpha);
            Assert.Equal(original.Background.WithAlpha((byte)Math.Round(opacity * 255)), faded.Background);
        }
    }

    private sealed class TestRenderer(bool supportsTransparency) : ISurfaceRenderer
    {
        internal SKBitmap Bitmap { get; private set; } = new(1, 1);
        public bool SupportsTransparency => supportsTransparency;

        public void Draw(SKBitmap bitmap, int framebufferWidth, int framebufferHeight)
        {
            this.Bitmap.Dispose();
            this.Bitmap = bitmap.Copy();
        }

        public void Dispose() => this.Bitmap.Dispose();
    }
}
