namespace Kaze.Terminal.Tests;

using System.Numerics;
using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Fact]
    public void SettingsButtonsUsePrimaryAndNeutralStatesWithoutChangingTheirActions()
    {
        using var app = MouseApplication();
        app.ui.Settings.ToggleSettings();
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);

        var save = app.State.settingsRects.Single(value => value.Label == TerminalIds.Save).Rect;
        var close = app.State.settingsRects.Single(value => value.Label == TerminalIds.Close).Rect;
        var palette = app.State.Palette;
        Assert.Equal(TerminalChrome.ButtonColors(palette, primary: true).Background, bitmap.GetPixel((int)save.MidX, (int)save.Top + 3));
        Assert.Equal(TerminalChrome.ButtonColors(palette).Background, bitmap.GetPixel((int)close.MidX, (int)close.Top + 3));

        app.State.hover = new SKPoint(save.MidX, save.MidY);
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalChrome.ButtonColors(palette, primary: true, hovered: true).Background, bitmap.GetPixel((int)save.MidX, (int)save.Top + 3));
        app.State.mousePressed = true;
        app.State.mousePressOrigin = app.State.hover;
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalChrome.ButtonColors(palette, primary: true, pressed: true).Background, bitmap.GetPixel((int)save.MidX, (int)save.Top + 3));

        app.State.mousePressed = false;
        app.State.hover = new SKPoint(-1, -1);
        app.State.settingsSaved = true;
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalChrome.ButtonColors(palette).Background, bitmap.GetPixel((int)save.MidX, (int)save.Top + 3));
        app.inputController.Mouse.MouseDown(MouseAt(close.MidX, close.MidY), MouseButton.Left);
        Assert.False(app.State.settingsVisible);
    }

    [Fact]
    public void ToggleAndDialogButtonsUseTheCurrentThemeAndMousePressState()
    {
        using var app = MouseApplication();
        app.config.Theme = TerminalThemeIds.Midnight;
        app.ui.Settings.ToggleSettings();
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);
        var row = app.State.settingsRects.Single(value => value.Label == TerminalIds.RestoreWorkspace).Rect;
        var toggle = new SKPoint(row.Right - 33, row.MidY);
        var palette = app.State.Palette;
        Assert.Equal(palette.Accent, bitmap.GetPixel((int)toggle.X, (int)toggle.Y - 5));
        Assert.Equal(SKColors.Black, bitmap.GetPixel((int)toggle.X + 11, (int)toggle.Y));

        app.config.RestoreWorkspace = false;
        app.ui.Render(canvas, bounds);
        Assert.Equal(palette.Chrome, bitmap.GetPixel((int)toggle.X, (int)toggle.Y));
        Assert.Equal(palette.Muted, bitmap.GetPixel((int)toggle.X - 7, (int)toggle.Y));
        app.State.hover = toggle;
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalChrome.ButtonColors(palette, hovered: true).Background, bitmap.GetPixel((int)toggle.X, (int)toggle.Y));
        app.State.mousePressed = true;
        app.State.mousePressOrigin = app.State.hover;
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalChrome.ButtonColors(palette, pressed: true).Background, bitmap.GetPixel((int)toggle.X, (int)toggle.Y));
        app.State.mousePressed = false;
        app.State.hover = new SKPoint(-1, -1);

        app.State.overlay = TerminalIds.About;
        app.ui.Render(canvas, bounds);
        var cancel = app.State.overlayRects.Single(value => value.Label == TerminalIds.Cancel).Rect;
        var apply = app.State.overlayRects.Single(value => value.Label == TerminalIds.Apply).Rect;
        Assert.Equal(TerminalChrome.ButtonColors(palette).Background, bitmap.GetPixel((int)cancel.MidX, (int)cancel.Top + 3));
        Assert.Equal(TerminalChrome.ButtonColors(palette, primary: true).Background, bitmap.GetPixel((int)apply.MidX, (int)apply.Top + 3));

        app.inputController.Mouse.MouseDown(MouseAt(400, 250), MouseButton.Left);
        Assert.True(app.State.mousePressed);
        var mouse = MouseAt(450, 250);
        ((MouseStub)(object)mouse).LeftPressed = false;
        app.inputController.Mouse.MouseMove(mouse, new Vector2(450, 250));
        Assert.False(app.State.mousePressed);
    }

    [Fact]
    public void DialogAndSettingsButtonsCenterTheirLabelsAndShareTheirGeometry()
    {
        using var app = MouseApplication();
        app.config.Theme = TerminalThemeIds.Midnight;
        app.State.overlay = TerminalIds.About;
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        var palette = app.State.Palette;
        app.ui.Render(canvas, bounds);
        var cancel = app.State.overlayRects.Single(value => value.Label == TerminalIds.Cancel).Rect;
        var apply = app.State.overlayRects.Single(value => value.Label == TerminalIds.Apply).Rect;
        Assert.Equal(TerminalChrome.ButtonHeight, cancel.Height);
        Assert.Equal(cancel.Height, apply.Height);
        Assert.Equal(cancel.Top, apply.Top);
        Assert.Equal(TerminalChrome.ButtonGap, apply.Left - cancel.Right);
        Assert.Equal(20, 610 - apply.Right);
        Assert.Equal(TerminalChrome.ButtonWidth(app.State.font, TerminalStrings.Cancel), cancel.Width);
        Assert.Equal(TerminalChrome.ButtonWidth(app.State.font, TerminalStrings.Ok), apply.Width);
        AssertButtonLabelCentered(bitmap, cancel, TerminalChrome.ButtonColors(palette).Foreground);
        AssertButtonLabelCentered(bitmap, apply, TerminalChrome.ButtonColors(palette, primary: true).Foreground);

        app.Close();
        app.ui.Render(canvas, bounds);
        var closeCancel = app.State.overlayRects.Single(value => value.Label == TerminalIds.Cancel).Rect;
        var closeApply = app.State.overlayRects.Single(value => value.Label == TerminalIds.Apply).Rect;
        Assert.Equal(cancel.Width, closeCancel.Width);
        Assert.Equal(cancel.Height, closeCancel.Height);
        Assert.Equal(TerminalChrome.ButtonGap, closeApply.Left - closeCancel.Right);
        Assert.Equal(TerminalChrome.ButtonWidth(app.State.font, TerminalStrings.CloseWindow, 110), closeApply.Width);
        AssertButtonLabelCentered(bitmap, closeCancel, TerminalChrome.ButtonColors(palette).Foreground);
        AssertButtonLabelCentered(bitmap, closeApply, TerminalChrome.ButtonColors(palette, primary: true).Foreground);
        Assert.NotEqual(bitmap.GetPixel((int)closeCancel.Left - 2, (int)closeCancel.MidY), bitmap.GetPixel((int)closeApply.Left - 2, (int)closeApply.MidY));

        app.State.overlay = null;
        app.ui.Settings.ToggleSettings();
        app.ui.Render(canvas, bounds);
        var save = app.State.settingsRects.Single(value => value.Label == TerminalIds.Save).Rect;
        var settingsClose = app.State.settingsRects.Single(value => value.Label == TerminalIds.Close).Rect;
        Assert.Equal(TerminalChrome.ButtonHeight, save.Height);
        Assert.Equal(save.Height, settingsClose.Height);
        Assert.Equal(TerminalChrome.ButtonGap, settingsClose.Left - save.Right);
        AssertButtonLabelCentered(bitmap, save, TerminalChrome.ButtonColors(palette, primary: true).Foreground);
        AssertButtonLabelCentered(bitmap, settingsClose, TerminalChrome.ButtonColors(palette).Foreground);
    }

    private static void AssertButtonLabelCentered(SKBitmap bitmap, SKRect rect, SKColor foreground)
    {
        var left = int.MaxValue;
        var right = int.MinValue;
        for (var y = (int)rect.Top + 6; y <= (int)rect.Bottom - 6; y++)
        for (var x = (int)rect.Left + 5; x <= (int)rect.Right - 5; x++)
        {
            var color = bitmap.GetPixel(x, y);
            if (Math.Abs(color.Red - foreground.Red) + Math.Abs(color.Green - foreground.Green) + Math.Abs(color.Blue - foreground.Blue) > 70) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
        }
        Assert.True(left <= right, "the button label did not render");
        Assert.InRange((left + right) / 2f - rect.MidX, -2f, 2f);
    }

    [Fact]
    public void SearchOptionUsesAccessiblePrimaryColorsWhenSelected()
    {
        using var app = MouseApplication();
        app.config.Theme = TerminalThemeIds.Midnight;
        app.layout.Add(shell: "kaze-missing-shell");
        app.ui.Search.ToggleSearch();
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);
        var option = app.State.searchRects.Single(value => value.Label == TerminalIds.Case).Rect;
        var palette = app.State.Palette;
        Assert.Equal(palette.Chrome, bitmap.GetPixel((int)option.MidX, (int)option.Top + 3));

        app.State.hover = new SKPoint(option.MidX, option.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(option.MidX, option.MidY), MouseButton.Left);
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalChrome.ButtonColors(palette, primary: true, pressed: true).Background, bitmap.GetPixel((int)option.MidX, (int)option.Top + 3));
        app.State.mousePressed = false;
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalChrome.ButtonColors(palette, primary: true, hovered: true).Background, bitmap.GetPixel((int)option.MidX, (int)option.Top + 3));
    }

    [Fact]
    public void WindowCloseUsesDangerColorsOnlyOnInteraction()
    {
        using var app = MouseApplication();
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);
        var close = app.State.settingsRects.Single(value => value.Label == TerminalIds.CloseWindow).Rect;
        var palette = app.State.Palette;
        Assert.Equal(palette.Chrome, bitmap.GetPixel((int)close.MidX, (int)close.Top + 3));

        app.State.hover = new SKPoint(close.MidX, close.MidY);
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalChrome.DangerButtonColors(palette, hovered: true).Background, bitmap.GetPixel((int)close.MidX, (int)close.Top + 3));
        app.State.mousePressed = true;
        app.State.mousePressOrigin = app.State.hover;
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalChrome.DangerButtonColors(palette, pressed: true).Background, bitmap.GetPixel((int)close.MidX, (int)close.Top + 3));
    }
}
