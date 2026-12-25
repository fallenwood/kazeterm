namespace Kaze.Terminal.Tests;

using System.Reflection;
using System.Runtime.CompilerServices;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using SkiaSharp;

public sealed class TerminalViewTests
{
    private static readonly TerminalPalette Palette = new(SKColors.Black, SKColors.White, new SKColor(10, 120, 220), SKColors.White);

    [Fact]
    public void HyperlinkUnderlineAppearsOnlyOnTheHoveredLinkAndFollowsItsFullRange()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(60, 3);
        buffer.Write("\u001b]8;;https://target.test\u001b\\one two\u001b]8;;\u001b\\! https://example.test");
        using var bitmap = new SKBitmap(600, 100);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new SKRect(0, 0, 600, 100);
        var y = 6 + (int)view.CellHeight - 2;
        int X(int column) => (int)(10 + (column + 0.5f) * view.CellWidth);

        view.Draw(canvas, buffer, bounds, Palette, false, false);
        Assert.Equal(Palette.Background, bitmap.GetPixel(X(3), y));
        Assert.Equal(Palette.Background, bitmap.GetPixel(X(17), y));
        view.Draw(canvas, buffer, bounds, Palette, false, false, (1, 0));
        Assert.NotEqual(Palette.Background, bitmap.GetPixel(X(3), y));
        Assert.Equal(Palette.Background, bitmap.GetPixel(X(7), y));
        Assert.Equal(Palette.Background, bitmap.GetPixel(X(17), y));
        view.Draw(canvas, buffer, bounds, Palette, false, false, (17, 0));
        Assert.Equal(Palette.Background, bitmap.GetPixel(X(3), y));
        Assert.NotEqual(Palette.Background, bitmap.GetPixel(X(17), y));
        Assert.Equal("https://example.test", view.HyperlinkAt(buffer, (17, 0)));
        Assert.Null(view.HyperlinkAt(buffer, (7, 0)));
        view.Draw(canvas, buffer, bounds, Palette, false, false);
        Assert.Equal(Palette.Background, bitmap.GetPixel(X(17), y));
    }

    [Fact]
    public void DeletedAndUnplacedImagesAreReleasedAndNewBuffersDoNotReuseTheirBitmaps()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(10, 4);
        using var bitmap = new SKBitmap(160, 100);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new SKRect(0, 0, 160, 100);
        var image = DrawImage(view, canvas, bitmap, buffer, bounds, 1, SKColors.Red);
        buffer.Graphics.Command("a=d,d=I,i=1", 0, 0);
        view.Draw(canvas, buffer, bounds, Palette, false, false);
        Collect();
        Assert.False(image.TryGetTarget(out _));
        Assert.Null(buffer.Graphics.Image(1));

        image = DrawImage(view, canvas, bitmap, buffer, bounds, 2, SKColors.Red);
        buffer.Graphics.Command("a=d,d=i,i=2", 0, 0);
        Assert.NotNull(buffer.Graphics.Image(2));
        view.Draw(canvas, buffer, bounds, Palette, false, false);
        Collect();
        Assert.False(image.TryGetTarget(out _));

        image = DrawImage(view, canvas, bitmap, buffer, bounds, 2, SKColors.Blue);
        var other = new TerminalBuffer(10, 4);
        view.Draw(canvas, other, bounds, Palette, false, false);
        Collect();
        Assert.False(image.TryGetTarget(out _));
        DrawImage(view, canvas, bitmap, other, bounds, 2, SKColors.Lime);
        Assert.Equal(SKColors.Lime, bitmap.GetPixel(11, 7));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<SKBitmap> DrawImage(TerminalView view, SKCanvas canvas, SKBitmap target, TerminalBuffer buffer, SKRect bounds, int id, SKColor color)
    {
        buffer.Graphics.Command($"a=T,i={id},s=1,v=1,c=2,r=2,C=1;{Convert.ToBase64String([color.Red, color.Green, color.Blue, color.Alpha])}", 0, 0);
        view.Draw(canvas, buffer, bounds, Palette, false, false);
        Assert.Equal(color, target.GetPixel(11, 7));
        var images = (Dictionary<int, (TerminalImage Image, SKBitmap Bitmap)>)typeof(TerminalView).GetField("images", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
        return new WeakReference<SKBitmap>(images[id].Bitmap);
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    [Fact]
    public void SelectionHighlightAndCopyFollowTheSameTextWhenScrolling()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(12, 4);
        buffer.Write("first\r\nsecond\r\nthird\r\nfourth\r\nfifth\r\nsixth");
        using var bitmap = new SKBitmap(180, 120);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new SKRect(0, 0, 180, 120);

        view.Select(buffer, (0, 1));
        view.Select(buffer, (3, 1), true);
        Assert.Equal("fou", view.SelectedText(buffer));
        view.Draw(canvas, buffer, bounds, Palette, false, false);
        AssertSelection(view, bitmap, 1);

        buffer.Scroll(1);
        Assert.Equal("fou", view.SelectedText(buffer));
        view.Draw(canvas, buffer, bounds, Palette, false, false);
        AssertSelection(view, bitmap, 2);

        buffer.Scroll(1);
        Assert.Equal("fou", view.SelectedText(buffer));
        view.Draw(canvas, buffer, bounds, Palette, false, false);
        AssertSelection(view, bitmap, 3);

        buffer.Scroll(-2);
        Assert.Equal("fou", view.SelectedText(buffer));
        view.Draw(canvas, buffer, bounds, Palette, false, false);
        AssertSelection(view, bitmap, 1);
    }

    [Fact]
    public void SelectionCanStartInHistoryAndExtendAcrossTheViewport()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(12, 4);
        buffer.Write("first\r\nsecond\r\nthird\r\nfourth\r\nfifth\r\nsixth");
        buffer.Scroll(2);

        view.Select(buffer, (2, 1));
        view.Select(buffer, (2, 2), true);
        Assert.Equal("cond\nth", view.SelectedText(buffer));

        buffer.Scroll(-1);
        Assert.Equal("cond\nth", view.SelectedText(buffer));
        view.Select(buffer, (4, 1), true);
        Assert.Equal("cond\nthir", view.SelectedText(buffer));

        view.Select(buffer, (6, 0), true);
        Assert.Equal("cond", view.SelectedText(buffer));
        buffer.Scroll(1);
        Assert.Equal("cond", view.SelectedText(buffer));
    }

    [Fact]
    public void SelectionFollowsNewOutputAndStopsAtEvictedHistory()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(12, 3, 3);
        buffer.Write("one\r\ntwo\r\nthree");
        view.Select(buffer, (0, 0));
        view.Select(buffer, (3, 0), true);

        buffer.Write("\r\nfour");
        Assert.Equal("one", view.SelectedText(buffer));
        buffer.Scroll(1);
        Assert.Equal("one", view.SelectedText(buffer));
        buffer.Write("\r\nfive");
        Assert.Equal(2, buffer.ScrollOffset);
        Assert.Equal("one", view.SelectedText(buffer));
        buffer.Scroll(-2);
        buffer.Write("\r\nsix\r\nseven");
        Assert.Equal(string.Empty, view.SelectedText(buffer));
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void SelectionTracksHistoryAcrossMultipleWrapsAndLimitChanges(TerminalScrollbackMode mode)
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(4, 2, 2, mode);
        buffer.Write("A\r\nB\r\nC\r\nD\r\nE");
        buffer.ScrollTo(2);
        view.Select(buffer, (0, 1));
        view.Select(buffer, (1, 1), true);
        Assert.Equal("C", view.SelectedText(buffer));

        buffer.Write("\r\nF");
        Assert.Equal("C", view.SelectedText(buffer));
        buffer.Write("\r\nG");
        Assert.Equal(string.Empty, view.SelectedText(buffer));
        buffer.ScrollTo(2);
        view.Select(buffer, (0, 0));
        view.Select(buffer, (1, 0), true);
        Assert.Equal("D", view.SelectedText(buffer));

        buffer.SetScrollbackLimit(1);
        Assert.Equal(string.Empty, view.SelectedText(buffer));
        buffer.ScrollTo(1);
        view.Select(buffer, (0, 0));
        view.Select(buffer, (1, 0), true);
        Assert.Equal("E", view.SelectedText(buffer));
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void SelectionJoinsSoftWrapsButPreservesExplicitNewlinesAcrossHistory(TerminalScrollbackMode mode)
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(4, 5, 8, mode);
        buffer.Write("abcdefghi\r\njklm\n\rnopq");
        buffer.Write("\r\nend");
        buffer.ScrollTo(buffer.ScrollbackCount);

        view.Select(buffer, (1, 0));
        view.Select(buffer, (2, 4), true);
        Assert.Equal("bcdefghi\njklm\nno", view.SelectedText(buffer));

        view.Select(buffer, (2, 4));
        view.Select(buffer, (1, 0), true);
        Assert.Equal("bcdefghi\njklm\nno", view.SelectedText(buffer));

        buffer.SetScrollbackMode(mode == TerminalScrollbackMode.RingBuffer ? TerminalScrollbackMode.PageBuffer : TerminalScrollbackMode.RingBuffer);
        Assert.Equal("bcdefghi\njklm\nno", view.SelectedText(buffer));
    }

    [Fact]
    public void SelectionPreservesPrintedSpacesAtSoftWrapsAndDoesNotCopyWidePadding()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(4, 3);
        buffer.Write("ab  cd");
        view.Select(buffer, (0, 0));
        view.Select(buffer, (2, 1), true);
        Assert.Equal("ab  cd", view.SelectedText(buffer));

        buffer.Clear();
        buffer.Write("abc界x");
        view.Select(buffer, (0, 0));
        view.Select(buffer, (2, 1), true);
        Assert.Equal("abc界", view.SelectedText(buffer));
        view.Select(buffer, (0, 0));
        view.Select(buffer, (4, 0), true);
        Assert.Equal("abc", view.SelectedText(buffer));

        buffer.Clear();
        buffer.Write("abc😀x");
        view.Select(buffer, (0, 0));
        view.Select(buffer, (3, 1), true);
        Assert.Equal("abc😀x", view.SelectedText(buffer));
    }

    [Fact]
    public void SelectionDistinguishesAnExactMarginFromASoftWrapAndPreservesBlankHardLines()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(4, 4);
        buffer.Write("abcd\r\n\r\nefgh\u001b[31mi");
        view.Select(buffer, (0, 0));
        view.Select(buffer, (1, 3), true);
        Assert.Equal("abcd\n\nefghi", view.SelectedText(buffer));
        view.Select(buffer, (0, 2));
        view.Select(buffer, (1, 3), true);
        Assert.Equal("efghi", view.SelectedText(buffer));

        buffer.Clear();
        buffer.Write("abcd\u001b[?7l\r\nxy");
        view.Select(buffer, (0, 0));
        view.Select(buffer, (2, 1), true);
        Assert.Equal("abcd\nxy", view.SelectedText(buffer));
    }

    [Fact]
    public void SelectionWrapsStayWithTheirScreenAcrossAlternateMode()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(4, 3);
        buffer.Write("abcdef");
        view.Select(buffer, (0, 0));
        view.Select(buffer, (2, 1), true);
        buffer.Write("\u001b[?1049h123456");
        Assert.Equal("123456", view.SelectedText(buffer));
        buffer.Write("\u001b[?1049l");
        Assert.Equal("abcdef", view.SelectedText(buffer));
    }

    [Fact]
    public void WordSelectionAndSelectAllKeepTheirOriginalVisibleLines()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(6, 3);
        buffer.Write("first\r\nsecond\r\nthird\r\nfourth");
        buffer.Scroll(1);

        Assert.Equal("second", view.WordAt(buffer, (2, 1)));
        buffer.Scroll(-1);
        Assert.Equal("second", view.SelectedText(buffer));

        view.SelectAll(buffer);
        Assert.Equal("second\nthird\nfourth", view.SelectedText(buffer));
        buffer.Scroll(1);
        Assert.Equal("second\nthird\nfourth", view.SelectedText(buffer));
        view.ClearSelection();
        Assert.Equal(string.Empty, view.SelectedText(buffer));
    }

    [Fact]
    public void LegacyViewportSelectionUsesTheLastKnownBuffer()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(12, 2);
        buffer.Write("first\r\nsecond\r\nthird");
        view.CellAt(10, 6, 0, 0, buffer);
        view.Select((0, 0));
        view.Select((6, 0), true);
        buffer.Scroll(1);
        Assert.Equal("second", view.SelectedText(buffer));

        view.ClearSelection();
        view.Select((0, 0));
        view.Select((5, 0), true);
        Assert.Equal("first", view.SelectedText(buffer));

        var other = new TerminalBuffer(12, 2);
        other.Write("other");
        Assert.Equal(string.Empty, view.SelectedText(other));
    }

    private static void AssertSelection(TerminalView view, SKBitmap bitmap, int row)
    {
        for (var current = 0; current < 4; current++)
        for (var column = 0; column < 4; column++)
        {
            var x = (int)(10 + (column + 0.5f) * view.CellWidth);
            var y = 6 + current * (int)view.CellHeight + 2;
            Assert.Equal(current == row && column < 3 ? Palette.Selection : Palette.Background, bitmap.GetPixel(x, y));
        }
    }
}
