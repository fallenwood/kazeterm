namespace Kaze.Terminal.Tests;

using Kaze.Terminal.VT;

public sealed class TerminalPageScrollbackTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(130)]
    [InlineData(257)]
    public void PageScrollbackPreservesExactHistoryAcrossPageBoundaries(int limit)
    {
        var buffer = new TerminalBuffer(6, 2, limit, TerminalScrollbackMode.PageBuffer);
        for (var index = 0; index < 600; index++)
        {
            WriteRow(buffer, index);
            var count = Math.Min(Math.Max(0, index - 1), limit);
            Assert.Equal(count, buffer.ScrollbackCount);
            if (count > 0)
            {
                Assert.Equal("R" + (index - 1 - count), Row(buffer, -count));
                Assert.Equal("R" + (index - 2), Row(buffer, -1));
            }
            Assert.Equal(default, buffer.GetCellAt(0, -count - 1));
        }

        for (var index = 0; index < limit; index++)
        {
            Assert.Equal("R" + (598 - limit + index), Row(buffer, -limit + index));
        }
        Assert.Equal("R598", Row(buffer, 0));
        Assert.Equal("R599", Row(buffer, 1));
        buffer.ScrollTo(limit);
        Assert.Equal(limit, buffer.ScrollOffset);
        Assert.Equal("R" + (598 - limit), Row(buffer, -limit));
        buffer.Scroll(-1);
        Assert.Equal(limit - 1, buffer.ScrollOffset);
    }

    [Fact]
    public void PageScrollbackTrimsPartialPagesAndReusesStorageAfterClear()
    {
        var buffer = new TerminalBuffer(6, 2, 140, TerminalScrollbackMode.PageBuffer);
        for (var index = 0; index < 200; index++) WriteRow(buffer, index);
        buffer.ScrollTo(100);
        buffer.SetScrollbackLimit(75);
        Assert.Equal(75, buffer.ScrollbackCount);
        Assert.Equal(75, buffer.ScrollOffset);
        Assert.Equal("R123", Row(buffer, -75));
        Assert.Equal("R197", Row(buffer, -1));

        WriteRow(buffer, 200);
        Assert.Equal("R124", Row(buffer, -75));
        buffer.SetScrollbackLimit(150);
        for (var index = 201; index < 350; index++) WriteRow(buffer, index);
        Assert.Equal(150, buffer.ScrollbackCount);
        Assert.Equal("R198", Row(buffer, -150));
        Assert.Equal("R347", Row(buffer, -1));

        buffer.Clear();
        Assert.Equal(0, buffer.ScrollbackCount);
        Assert.Equal(0, buffer.ScrollOffset);
        Assert.Equal(default, buffer.GetCellAt(0, -1));
        buffer.SetScrollbackLimit(0);
        WriteRow(buffer, 0);
        WriteRow(buffer, 1);
        WriteRow(buffer, 2);
        Assert.Equal(0, buffer.ScrollbackCount);
        Assert.Equal(default, buffer.GetCellAt(0, -1));

        buffer.SetScrollbackLimit(70);
        for (var index = 3; index < 150; index++) WriteRow(buffer, index);
        Assert.Equal(70, buffer.ScrollbackCount);
        Assert.Equal("R78", Row(buffer, -70));
        Assert.Equal("R147", Row(buffer, -1));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-7)]
    public void NegativePageScrollbackGrowsBeyondTheFiniteMaximumAndCanBeTrimmed(int limit)
    {
        var buffer = new TerminalBuffer(8, 2, limit, TerminalScrollbackMode.PageBuffer);
        for (var index = 0; index < 100_010; index++) WriteRow(buffer, index);

        Assert.Equal(100_008, buffer.ScrollbackCount);
        Assert.Equal("R0", Row(buffer, -100_008));
        Assert.Equal("R50000", Row(buffer, -50_008));
        Assert.Equal("R100007", Row(buffer, -1));
        buffer.ScrollTo(int.MaxValue);
        Assert.Equal(100_008, buffer.ScrollOffset);
        Assert.Equal("R", buffer.GetCell(0, 0).Text);
        Assert.Equal("0", buffer.GetCell(1, 0).Text);
        buffer.Scroll(int.MaxValue);
        Assert.Equal(100_008, buffer.ScrollOffset);

        buffer.SetScrollbackLimit(65);
        Assert.Equal(65, buffer.ScrollbackCount);
        Assert.Equal(65, buffer.ScrollOffset);
        Assert.Equal("R99943", Row(buffer, -65));
        Assert.Equal("R100007", Row(buffer, -1));
        buffer.SetScrollbackLimit(limit);
        for (var index = 100_010; index < 100_080; index++) WriteRow(buffer, index);
        Assert.Equal(135, buffer.ScrollbackCount);
        Assert.Equal("R99943", Row(buffer, -135));
        Assert.Equal("R100077", Row(buffer, -1));
        buffer.SetScrollbackLimit(0);
        Assert.Equal(0, buffer.ScrollbackCount);
        Assert.Equal(0, buffer.ScrollOffset);
        WriteRow(buffer, 100_080);
        Assert.Equal(0, buffer.ScrollbackCount);
        buffer.SetScrollbackLimit(limit);
        WriteRow(buffer, 100_081);
        Assert.Equal(1, buffer.ScrollbackCount);
        Assert.Equal("R100079", Row(buffer, -1));
    }

    [Fact]
    public void NegativeLimitOnlyDisablesRingHistoryAndModeChangesClampTheViewport()
    {
        var buffer = new TerminalBuffer(6, 2, -3, TerminalScrollbackMode.RingBuffer);
        WriteRow(buffer, 0);
        WriteRow(buffer, 1);
        WriteRow(buffer, 2);
        Assert.Equal(0, buffer.ScrollbackCount);
        buffer.SetScrollbackMode(TerminalScrollbackMode.PageBuffer);
        WriteRow(buffer, 3);
        WriteRow(buffer, 4);
        Assert.Equal(2, buffer.ScrollbackCount);
        Assert.Equal("R1", Row(buffer, -2));
        Assert.Equal("R2", Row(buffer, -1));
        buffer.ScrollTo(2);
        buffer.SetScrollbackMode(TerminalScrollbackMode.RingBuffer);
        Assert.Equal(0, buffer.ScrollbackCount);
        Assert.Equal(0, buffer.ScrollOffset);
        buffer.SetScrollbackLimit(0);
        buffer.SetScrollbackMode(TerminalScrollbackMode.PageBuffer);
        WriteRow(buffer, 5);
        Assert.Equal(0, buffer.ScrollbackCount);
        buffer.SetScrollbackMode(TerminalScrollbackMode.RingBuffer);
        buffer.SetScrollbackLimit(-3);
        WriteRow(buffer, 5);
        Assert.Equal(0, buffer.ScrollbackCount);
        buffer.SetScrollbackMode(TerminalScrollbackMode.PageBuffer);
        WriteRow(buffer, 6);
        Assert.Equal(1, buffer.ScrollbackCount);
        Assert.Equal("R5", Row(buffer, -1));

        buffer.SetScrollbackLimit(2);
        buffer.SetScrollbackMode(TerminalScrollbackMode.RingBuffer);
        WriteRow(buffer, 7);
        WriteRow(buffer, 8);
        Assert.Equal(2, buffer.ScrollbackCount);
        Assert.Equal("R5", Row(buffer, -2));
        Assert.Equal("R6", Row(buffer, -1));
        buffer.SetScrollbackMode(TerminalScrollbackMode.PageBuffer);
        buffer.SetScrollbackLimit(-3);
        WriteRow(buffer, 9);
        Assert.Equal(3, buffer.ScrollbackCount);
        Assert.Equal("R5", Row(buffer, -3));
    }

    [Fact]
    public void PageScrollbackSharesStylesAndHyperlinksAndResizesPackedCells()
    {
        var buffer = new TerminalBuffer(8, 2, 130, TerminalScrollbackMode.PageBuffer);
        for (var index = 0; index < 140; index++)
        {
            if (index > 0) buffer.Write("\r\n");
            buffer.Write($"\u001b[38;2;{index % 5 + 1};2;3m\u001b]8;;https://example.test/{index % 3}\u001b\\界e\u0301");
        }

        for (var index = 8; index < 138; index++)
        {
            var row = index - 138;
            var cell = buffer.GetCellAt(0, row);
            Assert.Equal("界", cell.Text);
            Assert.Equal(2, cell.Width);
            Assert.Equal(new TerminalColor((byte)(index % 5 + 1), 2, 3), cell.Style.Foreground);
            Assert.Equal($"https://example.test/{index % 3}", cell.Hyperlink);
            Assert.Equal(new TerminalCell(string.Empty, cell.Style, 0), buffer.GetCellAt(1, row));
            var combining = buffer.GetCellAt(2, row);
            Assert.Equal("e\u0301", combining.Text);
            Assert.Equal(cell.Style, combining.Style);
            Assert.Equal(cell.Hyperlink, combining.Hyperlink);
        }

        buffer.Resize(2, 3);
        Assert.Equal(130, buffer.ScrollbackCount);
        Assert.Equal("e\u0301", buffer.GetCellAt(0, -130).Text);
        Assert.Equal("https://example.test/1", buffer.GetCellAt(0, -130).Hyperlink);
        Assert.Equal("界", buffer.GetCellAt(0, -129).Text);
        Assert.Equal(0, buffer.GetCellAt(1, -129).Width);
        buffer.Resize(8, 3);
        Assert.Equal(65, buffer.ScrollbackCount);
        Assert.Equal("e\u0301", buffer.GetCellAt(0, -65).Text);
        Assert.Equal("https://example.test/2", buffer.GetCellAt(0, -1).Hyperlink);
        buffer.Resize(8, 2);
        Assert.Equal("界", buffer.GetCellAt(0, -1).Text);
    }

    [Fact]
    public void PageScrollbackReflowsWideCellsAndPreservesStyledBlankRows()
    {
        var buffer = new TerminalBuffer(4, 2, 130, TerminalScrollbackMode.PageBuffer);
        buffer.Write("A界\r\n\u001b[41m\u001b[K\r\n\u001b[0mB\r\nC");
        Assert.Equal("界", buffer.GetCellAt(1, -2).Text);
        Assert.Equal(0, buffer.GetCellAt(2, -2).Width);
        Assert.Equal(TerminalColor.Ansi[1], buffer.GetCellAt(3, -1).Style.Background);
        buffer.Resize(2, 2);
        Assert.Equal("A", buffer.GetCellAt(0, -3).Text);
        Assert.Equal("界", buffer.GetCellAt(0, -2).Text);
        Assert.Equal(0, buffer.GetCellAt(1, -2).Width);
        Assert.Equal(new TerminalCell(string.Empty, new(Background: TerminalColor.Ansi[1]), 1), buffer.GetCellAt(1, -1));
        buffer.Resize(4, 2);
        Assert.Equal("界", buffer.GetCellAt(1, -2).Text);
        Assert.Equal(TerminalColor.Ansi[1], buffer.GetCellAt(1, -1).Style.Background);
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void SwitchingScrollbackPreservesCellsViewportAndSubsequentWrites(TerminalScrollbackMode initial)
    {
        var buffer = new TerminalBuffer(6, 2, 130, initial);
        Assert.Equal(initial, buffer.ScrollbackMode);
        for (var index = 0; index < 150; index++)
        {
            if (index > 0) buffer.Write("\r\n");
            if (index % 7 == 0) buffer.Write("\u001b[31m\u001b]8;;https://example.test\u001b\\");
            if (index % 7 == 1) buffer.Write("\u001b[0m\u001b]8;;\u001b\\");
            if (index % 5 != 0) buffer.Write("R" + index);
        }

        buffer.ScrollTo(70);
        var snapshot = Enumerable.Range(-130, 130).Select(row => (Row: row, Cells: Enumerable.Range(0, 6).Select(column => buffer.GetCellAt(column, row)).ToArray())).ToArray();
        var offset = buffer.ScrollOffset;
        var alternate = initial == TerminalScrollbackMode.RingBuffer ? TerminalScrollbackMode.PageBuffer : TerminalScrollbackMode.RingBuffer;
        buffer.SetScrollbackMode(alternate);
        buffer.SetScrollbackMode(alternate);
        Assert.Equal(alternate, buffer.ScrollbackMode);
        Assert.Equal(130, buffer.ScrollbackCount);
        Assert.Equal(offset, buffer.ScrollOffset);
        foreach (var (row, cells) in snapshot)
        {
            for (var column = 0; column < cells.Length; column++) Assert.Equal(cells[column], buffer.GetCellAt(column, row));
        }

        buffer.SetScrollbackMode(initial);
        Assert.Equal(offset, buffer.ScrollOffset);
        foreach (var (row, cells) in snapshot)
        {
            for (var column = 0; column < cells.Length; column++) Assert.Equal(cells[column], buffer.GetCellAt(column, row));
        }

        WriteRow(buffer, 150);
        Assert.Equal(130, buffer.ScrollbackCount);
        Assert.Equal("R149", Row(buffer, 0));
        Assert.Equal("R150", Row(buffer, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.SetScrollbackMode((TerminalScrollbackMode)99));
        Assert.Equal(initial, buffer.ScrollbackMode);
    }

    [Fact]
    public void PageScrollbackSupportsSingleRowScreenAndModeChangesWithUnlimitedHistory()
    {
        var buffer = new TerminalBuffer(4, 1, -1, TerminalScrollbackMode.PageBuffer);
        buffer.Write("A\r\nB\r\nC");
        Assert.Equal(2, buffer.ScrollbackCount);
        Assert.Equal("A", buffer.GetCellAt(0, -2).Text);
        Assert.Equal("B", buffer.GetCellAt(0, -1).Text);
        buffer.ScrollTo(2);
        Assert.Equal("A", buffer.GetCell(0, 0).Text);
        buffer.SetScrollbackMode(TerminalScrollbackMode.RingBuffer);
        Assert.Equal(0, buffer.ScrollOffset);
        buffer.SetScrollbackMode(TerminalScrollbackMode.PageBuffer);
        buffer.SetScrollbackLimit(65);
        buffer.Write("\r\nD\r\nE");
        Assert.Equal(2, buffer.ScrollbackCount);
        Assert.Equal("C", buffer.GetCellAt(0, -2).Text);
        Assert.Equal("D", buffer.GetCellAt(0, -1).Text);
        for (var index = 0; index < 100; index++) buffer.Write("\r\nX");
        Assert.Equal(65, buffer.ScrollbackCount);
        Assert.Equal("X", buffer.GetCellAt(0, -65).Text);
        Assert.Equal("X", buffer.GetCellAt(0, -1).Text);
        Assert.Equal("X", buffer.GetCell(0, 0).Text);
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void ZeroScrollbackDisablesAndClearsHistoryInBothModes(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(4, 2, 0, mode);
        buffer.Write("A\r\nB\r\nC");
        Assert.Equal(0, buffer.ScrollbackCount);
        buffer.SetScrollbackLimit(3);
        buffer.Write("\r\nD");
        Assert.Equal(1, buffer.ScrollbackCount);
        buffer.ScrollTo(1);
        buffer.SetScrollbackLimit(0);
        Assert.Equal(0, buffer.ScrollbackCount);
        Assert.Equal(0, buffer.ScrollOffset);
        buffer.Write("\r\nE");
        Assert.Equal(0, buffer.ScrollbackCount);
        buffer.SetScrollbackLimit(-1);
        buffer.Write("\r\nF");
        Assert.Equal(mode == TerminalScrollbackMode.PageBuffer ? 1 : 0, buffer.ScrollbackCount);
    }

    private static void WriteRow(TerminalBuffer buffer, int index)
    {
        if (index > 0) buffer.Write("\r\n");
        buffer.Write("R" + index);
    }

    private static string Row(TerminalBuffer buffer, int row)
    {
        var builder = new System.Text.StringBuilder();
        for (var column = 0; column < buffer.Columns; column++)
        {
            var cell = buffer.GetCellAt(column, row);
            if (cell.Text is { Length: > 0 }) builder.Append(cell.Text);
        }
        return builder.ToString();
    }
}
