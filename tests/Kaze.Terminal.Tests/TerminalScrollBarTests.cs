namespace Kaze.Terminal.Tests;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using SkiaSharp;

public sealed class TerminalScrollBarTests
{
    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void ScrollbarMapsHistoryAndPreservesTheThumbGrab(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(30, 10, 100, mode);
        Fill(buffer, 80);
        var rect = new SKRect(10, 20, 810, 420);
        var geometry = TerminalScrollBarGeometry.Measure(buffer, rect, false);
        Assert.Equal(12, geometry.Track.Width);
        Assert.Equal(798, TerminalScrollBarGeometry.Content(rect, false).Right);
        Assert.Equal(buffer.ScrollbackCount, geometry.History);
        Assert.Equal(417, geometry.Thumb.Bottom);
        Assert.Equal(0, geometry.Offset);

        buffer.ScrollTo(geometry.History);
        geometry = TerminalScrollBarGeometry.Measure(buffer, rect, false);
        Assert.Equal(23, geometry.Thumb.Top);
        Assert.Equal(geometry.History, geometry.Offset);

        buffer.ScrollTo(0);
        geometry = TerminalScrollBarGeometry.Measure(buffer, rect, false);
        var drag = geometry.Begin(buffer, geometry.Thumb.MidY);
        Assert.NotNull(drag);
        Assert.Equal(0, buffer.ScrollOffset);
        drag.Value.Move(geometry.Track.Top + 3 + geometry.Thumb.Height / 2);
        Assert.Equal(geometry.History, buffer.ScrollOffset);

        geometry = TerminalScrollBarGeometry.Measure(buffer, rect, false);
        geometry.Begin(buffer, geometry.Track.Top + 5);
        Assert.Equal(geometry.History, buffer.ScrollOffset);
        geometry.Begin(buffer, geometry.Track.Bottom - 5);
        Assert.Equal(geometry.History - (buffer.Rows - 1), buffer.ScrollOffset);
        buffer.ScrollTo(geometry.History / 2);
        geometry = TerminalScrollBarGeometry.Measure(buffer, rect, false);
        geometry.Begin(buffer, geometry.Track.Top + 5);
        Assert.Equal(Math.Min(geometry.History, geometry.History / 2 + buffer.Rows - 1), buffer.ScrollOffset);
        geometry.Begin(buffer, geometry.Track.Bottom - 5);
        Assert.Equal(Math.Max(0, Math.Min(geometry.History, geometry.History / 2 + buffer.Rows - 1) - (buffer.Rows - 1)), buffer.ScrollOffset);
    }

    [Fact]
    public void MinimapMapsClicksAndDraggingAndFallsBackToAScrollbarForNarrowPanes()
    {
        var buffer = new TerminalBuffer(30, 10, 100);
        Fill(buffer, 80);
        var rect = new SKRect(0, 0, 400, 300);
        var geometry = TerminalScrollBarGeometry.Measure(buffer, rect, true);
        Assert.True(geometry.Minimap);
        Assert.Equal(70, geometry.Track.Width);
        Assert.Equal(330, TerminalScrollBarGeometry.Content(rect, true).Right);
        Assert.Equal(0, geometry.Offset);
        Assert.False(TerminalScrollBarGeometry.Measure(buffer, new SKRect(0, 0, 100, 300), true).Minimap);
        Assert.Equal(0, TerminalScrollBarGeometry.Width(30, false));

        geometry.Begin(buffer, geometry.Track.Top + 3);
        Assert.Equal(geometry.History, buffer.ScrollOffset);
        geometry = TerminalScrollBarGeometry.Measure(buffer, rect, true);
        var drag = geometry.Begin(buffer, geometry.Thumb.MidY);
        Assert.NotNull(drag);
        Assert.Equal(geometry.History, buffer.ScrollOffset);
        drag.Value.Move(geometry.Track.Bottom - 3 - geometry.Thumb.Height / 2);
        Assert.Equal(0, buffer.ScrollOffset);
        geometry = TerminalScrollBarGeometry.Measure(buffer, rect, true);
        geometry.Begin(buffer, geometry.Track.MidY);
        Assert.InRange(buffer.ScrollOffset, geometry.History / 2 - 1, geometry.History / 2 + 1);
    }

    [Fact]
    public void MinimapDrawsHistoricalTextAndScrollbarHidesThumbWithoutHistory()
    {
        var buffer = new TerminalBuffer(20, 2, 100);
        buffer.Write("MARK\r\n");
        for (var index = 0; index < 8; index++) buffer.Write("\r\n");
        var rect = new SKRect(0, 0, 140, 100);
        var geometry = TerminalScrollBarGeometry.Measure(buffer, rect, true);
        Assert.True(geometry.Minimap);
        Assert.Equal("M", buffer.GetCellAt(0, -geometry.History).Text);
        using var bitmap = new SKBitmap(140, 100);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        TerminalScrollBarGeometry.Draw(canvas, buffer, geometry, SKColors.Black, SKColors.White, SKColors.Gray, SKColors.Blue, false, false);
        canvas.Flush();
        Assert.NotEqual(SKColors.Black, bitmap.GetPixel(76, 3));
        Assert.Equal(SKColors.Black, bitmap.GetPixel(76, 21));

        var empty = new TerminalBuffer(20, 2, 0);
        var normal = TerminalScrollBarGeometry.Measure(empty, rect, false);
        Assert.Equal(0, normal.Thumb.Width);
        Assert.Null(normal.Begin(empty, 40));
        Assert.Equal(0, normal.OffsetAt(0));
    }

    [Fact]
    public void ScrollbarUsesTheTerminalBackgroundAndKeepsThumbColorsIndependentOfOpacity()
    {
        var buffer = new TerminalBuffer(20, 2, 100);
        for (var index = 0; index < 20; index++) buffer.Write("line\r\n");
        var rect = new SKRect(0, 0, 140, 100);
        var geometry = TerminalScrollBarGeometry.Measure(buffer, rect, false);
        using var bitmap = new SKBitmap(140, 100);
        using var canvas = new SKCanvas(bitmap);
        var background = new SKColor(32, 48, 64, 128);
        var track = new SKColor(40, 56, 72, 128);
        var foreground = new SKColor(245, 245, 245);
        var thumb = geometry.Thumb;
        var previousRed = 0;
        foreach (var (hovered, pressed, expectedAlpha) in new[] { (false, false, 95), (true, false, 160), (false, true, 210) })
        {
            canvas.Clear(SKColors.Transparent);
            TerminalScrollBarGeometry.Draw(canvas, buffer, geometry, track, foreground, SKColors.Gray, SKColors.Blue, hovered, pressed, background);
            canvas.Flush();
            var y = (int)geometry.Track.Top + 8;
            var trackPixel = bitmap.GetPixel((int)thumb.MidX, y);
            if (hovered || pressed)
            {
                Assert.True(trackPixel.Alpha > background.Alpha);
                Assert.NotEqual(background, trackPixel);
            }
            else Assert.Equal(background, trackPixel);
            var thumbPixel = bitmap.GetPixel((int)thumb.MidX, (int)thumb.MidY);
            Assert.True(thumbPixel.Red > trackPixel.Red);
            Assert.True(thumbPixel.Red > previousRed);
            Assert.True(thumbPixel.Red < foreground.Red);
            Assert.True(thumbPixel.Alpha > expectedAlpha);
            previousRed = thumbPixel.Red;
        }
    }

    private static void Fill(TerminalBuffer buffer, int count)
    {
        for (var index = 0; index < count; index++) buffer.Write("line\r\n");
    }
}
