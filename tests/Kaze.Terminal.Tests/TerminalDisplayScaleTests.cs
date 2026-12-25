namespace Kaze.Terminal.Tests;

using System.Numerics;
using Silk.NET.Input;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Fact]
    public void DisplayScalingUsesTheFramebufferRatioWithoutDoubleScalingRetina()
    {
        Assert.Equal(1f, TerminalDisplayScale.Calculate(1000, 620, 1000, 620, 1));
        Assert.Equal(1.5f, TerminalDisplayScale.Calculate(1000, 620, 1000, 620, 1.5f));
        Assert.Equal(1.75f, TerminalDisplayScale.Calculate(1000, 620, 1000, 620, 1.75f));
        Assert.Equal(2f, TerminalDisplayScale.Calculate(1000, 620, 1000, 620, 2));
        Assert.Equal(1f, TerminalDisplayScale.Calculate(1000, 620, 2000, 1240, 2));
        Assert.Equal(1.25f, TerminalDisplayScale.Calculate(1000, 620, 2000, 1240, 2.5f));
        Assert.Equal(1.5f, TerminalDisplayScale.Calculate(1000, 620, 2000, 1240, 2, "1.5"));
        Assert.Equal(1.5f, TerminalDisplayScale.Calculate(1000, 620, 1000, 620, 2, "150%"));
        Assert.Equal(1f, TerminalDisplayScale.Calculate(0, 0, 0, 0, 2));
    }

    [Fact]
    public void DisplayScalingSelectsTheMonitorContainingTheWindowCenter()
    {
        TerminalDisplayScale.Monitor[] monitors =
        [
            new(0, 0, 1920, 1080, 1),
            new(1920, 0, 2560, 1440, 1.5f),
            new(-1280, 0, 1280, 1024, 2)
        ];
        Assert.Equal(1f, TerminalDisplayScale.SelectMonitor(100, 100, 1000, 620, monitors));
        Assert.Equal(1.5f, TerminalDisplayScale.SelectMonitor(2200, 200, 1000, 620, monitors));
        Assert.Equal(2f, TerminalDisplayScale.SelectMonitor(-1100, 100, 1000, 620, monitors));
        Assert.Equal(1.5f, TerminalDisplayScale.SelectMonitor(1800, 100, 1000, 620, monitors));
        Assert.Equal(1f, TerminalDisplayScale.SelectMonitor(0, 0, 1000, 620, []));
    }

    [Fact]
    public void DisplayScalingKeepsViewportAndPointerInLogicalCoordinates()
    {
        using var app = MouseApplication();
        app.display.Update(1000, 620, 1000, 620, 2);
        Assert.Equal(2f, app.LayoutScale);
        Assert.Equal(500, app.LayoutWidth);
        Assert.Equal(310, app.LayoutHeight);
        Assert.Equal((800, 600), app.MinimumSize);
        Assert.Equal(new SKPoint(150, 125), app.LayoutPosition(300, 250));
        var window = app.window.Position;
        Assert.Equal((window.X + 300, window.Y + 250), app.ScreenPosition(150, 125));
        Assert.True(app.HitTabBar(100, 20));
        Assert.False(app.HitTabBar(100, 50));
        Assert.True(app.HitTabBarAtScreen(window.X + 200, window.Y + 40));
        Assert.False(app.HitTabBarAtScreen(window.X + 200, window.Y + 100));
        Assert.Equal(667, TerminalDisplayScale.Dimension(1000, 1.5f));
        Assert.Equal(414, TerminalDisplayScale.Dimension(620, 1.5f));
        Assert.Equal((1.5f, 1.5f), TerminalDisplayScale.CanvasScale(1500, 930, 1000, 620));
        Assert.Equal((2f, 2f), TerminalDisplayScale.CanvasScale(2000, 1240, 1000, 620));
    }

    [Fact]
    public void ScaledMouseSelectionAndContextMenuUseTheRenderedPaneCoordinates()
    {
        using var app = MouseApplication();
        app.display.Update(1000, 620, 1000, 620, 2);
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var pane = tab.Active!;
        var session = pane.Session!;
        session.Buffer.Write("abcdef");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var scale = TerminalDisplayScale.CanvasScale(bitmap.Width, bitmap.Height, app.LayoutWidth, app.LayoutHeight);
        canvas.Scale(scale.X, scale.Y);
        var bounds = new UiRect(0, 0, app.LayoutWidth, app.LayoutHeight);
        app.ui.Render(canvas, bounds);
        var rect = Assert.Single(app.State.paneRects).Rect;
        var view = app.sessions.View(pane);
        var left = rect.Left + 10 + view.CellWidth * 0.2f;
        var right = rect.Left + 10 + view.CellWidth * 3.2f;
        var y = rect.Top + 6 + view.CellHeight * 0.2f;
        var mouse = MouseAt(left * 2, y * 2);
        app.inputController.Mouse.MouseDown(mouse, MouseButton.Left);
        app.inputController.Mouse.MouseMove(mouse, new Vector2(right * 2, y * 2));
        app.inputController.Mouse.MouseUp(MouseAt(right * 2, y * 2), MouseButton.Left);

        Assert.Equal("abc", view.SelectedText(session.Buffer));
        app.inputController.Mouse.MouseDown(MouseAt(600, 400), MouseButton.Right);
        Assert.Equal(new SKPoint(300, 200), app.State.menuAnchor);
        app.ui.Render(canvas, bounds);
        var menu = app.State.menuRects.First(value => value.Label == TerminalIds.Copy);
        app.inputController.Mouse.MouseDown(MouseAt(menu.Rect.MidX * 2, menu.Rect.MidY * 2), MouseButton.Left);
        Assert.Null(app.State.menu);
    }

    [Fact]
    public void ScaledWindowResizeKeepsTheMinimumInLogicalCoordinates()
    {
        var bounds = (100, 200, 1000, 620);
        Assert.Equal((300, 220, 800, 600), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.TopLeft, 2000, 2000, 800, 600));
        Assert.Equal((100, 200, 800, 600), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.BottomRight, -2000, -2000, 800, 600));
    }
}
