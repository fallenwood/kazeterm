namespace Kaze.Terminal.Tests;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OscStatusReplacesTheTabShellIconWithoutMovingTheTitle(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        var tab = app.layout.Add(shell: "kaze-missing-shell", title: "Status");
        var buffer = tab.Active!.Session!.Buffer;
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var rect = app.State.tabRects.Single().Rect;
        var icon = new SKRect(rect.Left + 8, rect.Top + (rect.Height - 15) / 2, rect.Left + 23, rect.Top + (rect.Height - 15) / 2 + 15);
        var title = new SKRect(rect.Left + 30, rect.Top + 10, rect.Left + 65, rect.Top + 30);
        var originalIcon = StatusPixels(bitmap, icon);
        var originalTitle = StatusPixels(bitmap, title);
        var palette = app.State.Palette;
        Assert.Equal((TerminalIcon.Shell, palette.Foreground), TerminalChromeComponent.TabIcon(tab, palette, true));
        Assert.Equal((TerminalIcon.Shell, palette.Muted), TerminalChromeComponent.TabIcon(tab, palette, false));

        foreach (var (state, expected, color) in new[] { ("working", TerminalIcon.Spinner, palette.Accent), ("done", TerminalIcon.Check, palette.Success), ("blocked", TerminalIcon.Warning, palette.Warning), ("error", TerminalIcon.Error, palette.Error) })
        {
            buffer.Write($"\u001b]7501;state={state}:id=task\u001b\\");
            app.ui.Render(canvas, bounds);
            Assert.Equal((expected, color), TerminalChromeComponent.TabIcon(tab, palette, true));
            Assert.False(originalIcon.SequenceEqual(StatusPixels(bitmap, icon)));
            Assert.True(originalTitle.SequenceEqual(StatusPixels(bitmap, title)));
        }

        buffer.Write("\u001b]7501;state=clear:id=task\u001b\\");
        app.ui.Render(canvas, bounds);
        Assert.Equal((TerminalIcon.Shell, palette.Foreground), TerminalChromeComponent.TabIcon(tab, palette, true));
        Assert.True(originalIcon.SequenceEqual(StatusPixels(bitmap, icon)));
        Assert.True(originalTitle.SequenceEqual(StatusPixels(bitmap, title)));
    }

    [Fact]
    public void OscStatusUsesTheHighestPriorityAcrossPanesAndDoesNotAffectOtherTabs()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell", title: "First");
        var other = app.layout.Add(shell: "kaze-missing-shell", title: "Second");
        var split = app.layout.Split(tab, true, shell: "kaze-missing-shell");
        var palette = app.State.Palette;
        tab.Root!.First!.Session!.Buffer.Write("\u001b]7501;state=working:id=first\u001b\\");
        split.Session!.Buffer.Write("\u001b]7501;state=blocked:id=second\u001b\\");
        Assert.Equal((TerminalIcon.Warning, palette.Warning), TerminalChromeComponent.TabIcon(tab, palette, true));
        Assert.Equal((TerminalIcon.Shell, palette.Muted), TerminalChromeComponent.TabIcon(other, palette, false));
        tab.Root.First.Session.Buffer.Write("\u001b]7501;state=error:id=first\u001b\\");
        Assert.Equal((TerminalIcon.Error, palette.Error), TerminalChromeComponent.TabIcon(tab, palette, true));
    }

    private static SKColor[] StatusPixels(SKBitmap bitmap, SKRect rect)
        => Enumerable.Range((int)rect.Top, (int)rect.Height).SelectMany(y => Enumerable.Range((int)rect.Left, (int)rect.Width).Select(x => bitmap.GetPixel(x, y))).ToArray();
}
