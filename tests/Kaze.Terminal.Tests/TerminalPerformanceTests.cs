namespace Kaze.Terminal.Tests;

using System.Text;
using Kaze.Rendering;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using SkiaSharp;

public sealed class TerminalPerformanceTests
{
    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void SnapshotReusesRowsAndTracksScrollbackAndAlternateScreens(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(8, 3, 4, mode);
        var snapshot = new TerminalBufferSnapshot();
        buffer.Write("one\r\ntwo\r\nthree");
        buffer.Capture(snapshot, 3);
        Assert.Equal((8, 3, 0), (snapshot.Columns, snapshot.Rows, snapshot.ScrollOffset));
        Assert.Equal("one", string.Concat(Enumerable.Range(0, 3).Select(column => snapshot.GetCell(column, 0).Text)));
        var first = snapshot.RowVersion(0);
        var second = snapshot.RowVersion(1);
        buffer.Write("!");
        buffer.Capture(snapshot, 3);
        Assert.Equal(first, snapshot.RowVersion(0));
        Assert.Equal(second, snapshot.RowVersion(1));
        Assert.Equal("!", snapshot.GetCell(5, 2).Text);
        buffer.Write("\r\nfour");
        buffer.ScrollTo(1);
        buffer.Capture(snapshot, 3);
        Assert.Equal("one", snapshot.GetCell(0, 0).Text + snapshot.GetCell(1, 0).Text + snapshot.GetCell(2, 0).Text);
        buffer.Write("\r\nfive");
        buffer.Capture(snapshot, 3);
        Assert.Equal(2, snapshot.ScrollOffset);
        buffer.ScrollTo(0);
        buffer.Capture(snapshot, 3);
        buffer.Write("\u001b[?1049hALT");
        buffer.Capture(snapshot, 3);
        Assert.Equal("A", snapshot.GetCell(0, 0).Text);
        buffer.Write("\u001b[?1049l");
        buffer.Capture(snapshot, 3);
        Assert.Equal("t", snapshot.GetCell(0, 0).Text);
        buffer.Resize(10, 4);
        buffer.Capture(snapshot, 4);
        Assert.Equal((10, 4), (snapshot.Columns, snapshot.Rows));
        Assert.Equal(string.Empty, snapshot.GetCell(9, 3).Text);
    }

    [Fact]
    public void SnapshotHandlesSameRevisionAtDifferentScreenRowsAndBufferReplacement()
    {
        var buffer = new TerminalBuffer(8, 4, 4);
        var snapshot = new TerminalBufferSnapshot();
        buffer.Write("A\r\nB\r\nC\r\nD\r\nE");
        buffer.Capture(snapshot, 4);
        var old = snapshot.RowVersion(0);
        buffer.Scroll(1);
        buffer.Capture(snapshot, 4);
        Assert.NotEqual(old, snapshot.RowVersion(0));
        Assert.Equal("A", snapshot.GetCell(0, 0).Text);
        Assert.Equal("B", snapshot.GetCell(0, 1).Text);
        var next = new TerminalBuffer(8, 4);
        snapshot.Reset();
        next.Write("X");
        next.Capture(snapshot, 4);
        Assert.Equal("X", snapshot.GetCell(0, 0).Text);
    }

    [Fact]
    public void AsciiAndSplitUtf8ReuseCharactersWithoutChangingStyleOrControls()
    {
        var buffer = new TerminalBuffer(30, 3);
        var ascii = Encoding.ASCII.GetBytes("plain\u001b[38;2;120;170;240m color\u001b[0m\u001b]2;title\u001b\\");
        buffer.Write(ascii);
        var first = buffer.GetCell(0, 0).Text;
        buffer.Write("\rplain");
        Assert.Same(first, buffer.GetCell(0, 0).Text);
        Assert.Equal(new TerminalColor(120, 170, 240), buffer.GetCell(6, 0).Style.Foreground);
        Assert.Equal("title", buffer.Title);
        var unicode = Encoding.UTF8.GetBytes("界e\u0301😀");
        for (var index = 0; index < unicode.Length; index++) buffer.Write(unicode.AsSpan(index, 1));
        Assert.Equal("界", buffer.GetCell(5, 0).Text);
        Assert.Equal("e\u0301", buffer.GetCell(7, 0).Text);
        Assert.Equal("😀", buffer.GetCell(8, 0).Text);
    }

    [Fact]
    public void JoinedEmojiAndVariationSelectorsStayInOneCell()
    {
        var buffer = new TerminalBuffer(12, 2);
        buffer.Write("👩\u200d💻!❤\ufe0fX");
        Assert.Equal("👩\u200d💻", buffer.GetCell(0, 0).Text);
        Assert.Equal(0, buffer.GetCell(1, 0).Width);
        Assert.Equal("!", buffer.GetCell(2, 0).Text);
        Assert.Equal("❤\ufe0f", buffer.GetCell(3, 0).Text);
        Assert.Equal(2, buffer.GetCell(3, 0).Width);
        Assert.Equal("X", buffer.GetCell(5, 0).Text);
    }

    [Fact]
    public void DamageTracksOnlyChangedRowsAndResetsOnResize()
    {
        using var bitmap = new SKBitmap(8, 8);
        var damage = new SurfaceDamage();
        bitmap.Erase(SKColors.Black);
        damage.Update(bitmap);
        Assert.Equal([(0, 8)], damage.Bands);
        damage.Update(bitmap);
        Assert.Empty(damage.Bands);
        bitmap.SetPixel(2, 1, SKColors.Red);
        bitmap.SetPixel(3, 4, SKColors.Blue);
        bitmap.SetPixel(4, 5, SKColors.Green);
        damage.Update(bitmap);
        Assert.Equal([(1, 2), (4, 6)], damage.Bands);
        bitmap.SetPixel(2, 1, SKColors.Black);
        damage.Update(bitmap);
        Assert.Equal([(1, 2)], damage.Bands);
        damage.Reset();
        damage.Update(bitmap);
        Assert.Equal([(0, 8)], damage.Bands);
    }

    [Fact]
    public void CachedRowsRedrawAfterOutputAndSelectionWithoutAffectingOtherRows()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(20, 3);
        buffer.Write("first\r\nsecond\r\nthird");
        using var bitmap = new SKBitmap(240, 90);
        using var canvas = new SKCanvas(bitmap);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White);
        var bounds = new SKRect(0, 0, 240, 90);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        var initial = bitmap.GetPixelSpan().ToArray();
        var rows = (SKBitmap?[])typeof(TerminalView).GetField("rowBitmaps", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view)!;
        var first = rows[0];
        var second = rows[1];
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(initial, bitmap.GetPixelSpan().ToArray());
        Assert.Same(first, rows[0]);
        Assert.Same(second, rows[1]);
        view.SetMatches([new TerminalMatch(99, 0, 1)], -1);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(initial, bitmap.GetPixelSpan().ToArray());
        view.Select(buffer, (0, 1));
        view.Select(buffer, (3, 1), true);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        var x = (int)(10 + view.CellWidth / 2);
        var y = 6 + (int)view.CellHeight + 2;
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(x, y));
        view.ClearSelection();
        view.Draw(canvas, buffer, bounds, palette, false, false);
        first = rows[0];
        second = rows[1];
        buffer.Write("\u001b[1;1HX");
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(SKColors.Black, bitmap.GetPixel(x, y));
        Assert.Equal("X", buffer.GetCell(0, 0).Text);
        Assert.Same(first, rows[0]);
        Assert.Same(second, rows[1]);
    }

    [Fact]
    public void UnchangedHintsShaderAndSelectionDoNotRedrawCachedRows()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(20, 3);
        buffer.Write("first\r\nsecond\r\nthird");
        using var bitmap = new SKBitmap(240, 90);
        using var canvas = new SKCanvas(bitmap);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White);
        var bounds = new SKRect(0, 0, 240, 90);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(0, view.LastRowsRedrawn);
        view.SetHints([], string.Empty);
        view.SetHints([], string.Empty);
        view.SetMatches([], -1);
        view.SetMatches([], -1);
        Assert.True(view.SetCustomShader(null));
        Assert.True(view.SetCustomShader(string.Empty));
        view.ApplyConfiguration(new TerminalConfiguration { FontSize = 15, FontFamily = null, CustomBoxDrawing = false });
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(0, view.LastRowsRedrawn);
        view.WordAt(buffer, (2, 1));
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(1, view.LastRowsRedrawn);
        view.WordAt(buffer, (2, 1));
        view.Select(buffer, (6, 1), true);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(0, view.LastRowsRedrawn);
        view.ClearSelection();
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(1, view.LastRowsRedrawn);
    }

    [Fact]
    public void SelectionMovesWithCachedRowsWhileNewOutputRedrawsOnlyTheNewRow()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(20, 4, 16);
        buffer.Write("row0\r\nrow1\r\nrow2\r\nrow3");
        using var bitmap = new SKBitmap(240, 120);
        using var canvas = new SKCanvas(bitmap);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White);
        var bounds = new SKRect(0, 0, 240, 120);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        view.WordAt(buffer, (1, 1));
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(1, view.LastRowsRedrawn);
        buffer.Write("\r\nrow4");
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(1, view.LastRowsRedrawn);
        Assert.Equal("row1", view.SelectedText(buffer));
        var x = (int)(10 + view.CellWidth / 2);
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(x, 8));
        buffer.Scroll(1);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(1, view.LastRowsRedrawn);
        Assert.Equal("row1", view.SelectedText(buffer));
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(x, 6 + (int)view.CellHeight + 2));
    }

    [Fact]
    public void RowBitmapsKeepFractionalDpiAndPaneOffsetsAligned()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(12, 3);
        buffer.Write("WWWW\r\nSECOND");
        using var bitmap = new SKBitmap(240, 120);
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale(1.25f, 1.25f);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White);
        var rect = new SKRect(10.4f, 6.4f, 180, 85);
        view.Select(buffer, (0, 1));
        view.Select(buffer, (3, 1), true);
        view.Draw(canvas, buffer, rect, palette, false, false);
        var x = (int)((rect.Left + 10 + view.CellWidth / 2) * 1.25f);
        var y = (int)((rect.Top + 6 + view.CellHeight + 2) * 1.25f);
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(x, y));
        var before = bitmap.GetPixelSpan().ToArray();
        view.Draw(canvas, buffer, rect, palette, false, false);
        Assert.Equal(before, bitmap.GetPixelSpan().ToArray());
    }

    [Fact]
    public void ScrollingReusesCachedRowBitmapsByRowIdentity()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(20, 4, 16);
        buffer.Write("row0\r\nrow1\r\nrow2\r\nrow3");
        using var bitmap = new SKBitmap(240, 120);
        using var canvas = new SKCanvas(bitmap);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White);
        var bounds = new SKRect(0, 0, 240, 120);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(4, view.LastRowsRedrawn);
        var rows = (SKBitmap?[])typeof(TerminalView).GetField("rowBitmaps", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(view)!;
        var row1Bitmap = rows[1];
        var row2Bitmap = rows[2];
        var row3Bitmap = rows[3];

        // Scrolling up by 1 line shifts rows 1..3 into screen rows 0..2; only the new bottom row should redraw.
        buffer.Write("\r\nrow4");
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(1, view.LastRowsRedrawn);
        Assert.Same(row1Bitmap, rows[0]);
        Assert.Same(row2Bitmap, rows[1]);
        Assert.Same(row3Bitmap, rows[2]);

        // Scrolling viewport into scrollback also reuses shifted rows.
        buffer.Scroll(1);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(1, view.LastRowsRedrawn);
        Assert.Same(row1Bitmap, rows[1]);
        Assert.Same(row2Bitmap, rows[2]);
        Assert.Same(row3Bitmap, rows[3]);
    }

    [Fact]
    public void KittyGraphicsOnlyBypassesRowsIntersectingMiddleZPlacements()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(20, 4);
        buffer.Write("row0\r\nrow1\r\nrow2\r\nrow3");
        // 1x1 red RGBA pixel placed above text (z=1) on row 0 should keep all rows cached.
        var pixel = Convert.ToBase64String([255, 0, 0, 255]);
        buffer.Write($"\u001b[1;1H\u001b_Ga=T,f=32,s=1,v=1,i=1,z=1,c=1,r=1;{pixel}\u001b\\");
        using var bitmap = new SKBitmap(240, 120);
        using var canvas = new SKCanvas(bitmap);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White);
        var bounds = new SKRect(0, 0, 240, 120);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(0, view.LastRowsRedrawn);

        // Placement with middle z (-1) covering only row 1 should bypass only row 1, keeping rows 0, 2, 3 cached.
        buffer.Write($"\u001b[2;1H\u001b_Ga=T,f=32,s=1,v=1,i=2,z=-1,c=1,r=1;{pixel}\u001b\\");
        view.Draw(canvas, buffer, bounds, palette, false, false);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(1, view.LastRowsRedrawn);
    }

    [Fact]
    public void ContiguousBackgroundCellsCoalesceIntoSingleDrawRect()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(20, 2);
        buffer.Write("\u001b[48;2;40;80;120mHELLOWORLD\u001b[0m   \u001b[48;2;120;40;80mABC\u001b[0m");
        using var bitmap = new SKBitmap(240, 60);
        using var canvas = new SKCanvas(bitmap);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White);
        var bounds = new SKRect(0, 0, 240, 60);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        Assert.Equal(2, view.LastBackgroundRects);
        var firstX = (int)(10 + view.CellWidth * 5);
        var secondX = (int)(10 + view.CellWidth * 14);
        var y = 6 + 1;
        Assert.Equal(new SKColor(40, 80, 120), bitmap.GetPixel(firstX, y));
        Assert.Equal(new SKColor(120, 40, 80), bitmap.GetPixel(secondX, y));
    }

    [Fact]
    public void NonAsciiSingleCodepointRunBatchesIntoTextBlobsWithoutPerCharShaping()
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(20, 2);
        // 8 CJK characters (previously 8 separate HarfBuzz shaper.Draw calls).
        buffer.Write("你好世界中文测试");
        using var bitmap = new SKBitmap(400, 60);
        using var canvas = new SKCanvas(bitmap);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White);
        var bounds = new SKRect(0, 0, 400, 60);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        // All characters sharing a fallback font merge into a single DrawText run (<= 2 fonts across Yu Gothic / JhengHei).
        Assert.InRange(view.LastDrawRunFlushes, 1, 2);

        // Box-drawing characters are all in the bundled Cascadia Code NF font -> strictly 1 run flush.
        var boxBuffer = new TerminalBuffer(20, 2);
        boxBuffer.Write("┌──────────┐");
        view.Draw(canvas, boxBuffer, bounds, palette, false, false);
        Assert.Equal(1, view.LastDrawRunFlushes);
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void SampleLineEndsMatchesPerCellMinimapScan(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(20, 3, 16, mode);
        buffer.Write("hello\r\n  world   \r\n\u001b[41m   \u001b[0m\r\n\r\nend");
        Span<int> ends = stackalloc int[5];
        var version = buffer.SampleLineEnds(ends, 20);
        Assert.Equal(buffer.Version, version);
        Assert.Equal(5, ends[0]);
        Assert.Equal(7, ends[1]);
        Assert.Equal(3, ends[2]);
        Assert.Equal(0, ends[3]);
        Assert.Equal(3, ends[4]);
    }

    [Fact]
    public void WindowsPseudoTerminalFilterOutputFastPathMatchesTeardownBoundaries()
    {
        var pty = new WindowsPseudoTerminal("cmd.exe", [], ".", 80, 24);
        var plain = Encoding.ASCII.GetBytes("hello world 1234567890 without escape");
        Assert.Equal(plain, pty.FilterOutput(plain));
        var mixed = Encoding.ASCII.GetBytes("abc\u001b[31mred\u001b[0mxyz");
        Assert.Equal(mixed, pty.FilterOutput(mixed));
        // Split teardown sequence across two chunks.
        var part1 = Encoding.ASCII.GetBytes("keep\u001b[?9001l\u001b[?1004l");
        var part2 = Encoding.ASCII.GetBytes("\u001b[2J\u001b[m\u001b[Hignored");
        Assert.Equal("keep"u8.ToArray(), pty.FilterOutput(part1));
        Assert.Empty(pty.FilterOutput(part2));
    }
}
