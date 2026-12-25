namespace Kaze.Terminal.Tests;

using Kaze.Terminal.VT;

public sealed class TerminalLinksTests
{
    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void PlainLinksDetectWholeUrlsAndIgnoreSurroundingPunctuation(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(100, 4, 10, mode);
        buffer.Write("see (https://example.test/a_(b)?x=1&y=2), then HTTP://other.test/path! and www.third.test.");
        var first = TerminalLinks.Find(buffer, 9, 0);
        Assert.NotNull(first);
        Assert.Equal("https://example.test/a_(b)?x=1&y=2", first.Value.Target);
        Assert.Equal([new TerminalLinkRange(0, 5, 39)], first.Value.Ranges);
        AssertLink(first, TerminalLinks.Find(buffer, 38, 0));
        Assert.Null(TerminalLinks.Find(buffer, 39, 0));
        var second = TerminalLinks.Find(buffer, 50, 0);
        Assert.NotNull(second);
        Assert.Equal("HTTP://other.test/path", second.Value.Target);
        var third = TerminalLinks.Find(buffer, 80, 0);
        Assert.NotNull(third);
        Assert.Equal("https://www.third.test", third.Value.Target);
        Assert.Null(TerminalLinks.Find(buffer, 0, 0));
        Assert.Null(TerminalLinks.Find(buffer, -1, 0));
        Assert.Null(TerminalLinks.Find(buffer, 100, 0));
    }

    [Fact]
    public void ExplicitLinksOverridePlainTextAndOnlyHighlightTheirPrintedCells()
    {
        var buffer = new TerminalBuffer(30, 4);
        buffer.Write("\u001b]8;id=one;https://target.test\u001b\\one two\u001b]8;;\u001b\\! ");
        buffer.Write("\u001b]8;;https://target.test\u001b\\next\u001b]8;;\u001b\\ ");
        buffer.Write("\u001b]8;;javascript:bad\u001b\\https://plain.test\u001b]8;;\u001b\\");
        var first = TerminalLinks.Find(buffer, 3, 0);
        Assert.NotNull(first);
        Assert.Equal("https://target.test", first.Value.Target);
        Assert.Equal([new TerminalLinkRange(0, 0, 7)], first.Value.Ranges);
        AssertLink(first, TerminalLinks.Find(buffer, 6, 0));
        Assert.Null(TerminalLinks.Find(buffer, 7, 0));
        var second = TerminalLinks.Find(buffer, 10, 0);
        Assert.NotNull(second);
        Assert.Equal([new TerminalLinkRange(0, 9, 13)], second.Value.Ranges);
        Assert.Null(TerminalLinks.Find(buffer, 14, 0));
        Assert.Null(TerminalLinks.Find(buffer, 18, 0));
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void SoftWrappedPlainLinksAndExplicitLinksUseVisibleRowsInHistory(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(10, 3, 10, mode);
        buffer.Write("https://example.test/path\r\nend\r\nnext");
        buffer.ScrollTo(buffer.ScrollbackCount);
        var link = TerminalLinks.Find(buffer, 3, 1);
        Assert.NotNull(link);
        Assert.Equal("https://example.test/path", link.Value.Target);
        Assert.Equal([new TerminalLinkRange(0, 0, 10), new TerminalLinkRange(1, 0, 10), new TerminalLinkRange(2, 0, 5)], link.Value.Ranges);
        AssertLink(link, TerminalLinks.Find(buffer, 4, 2));
        Assert.Null(TerminalLinks.Find(buffer, 5, 2));

        buffer = new TerminalBuffer(10, 3, 10, mode);
        buffer.Write("\u001b]8;;https://target.test\u001b\\abcdefghijklm\u001b]8;;\u001b\\\r\nend\r\nnext");
        buffer.ScrollTo(buffer.ScrollbackCount);
        link = TerminalLinks.Find(buffer, 2, 1);
        Assert.NotNull(link);
        Assert.Equal([new TerminalLinkRange(0, 0, 10), new TerminalLinkRange(1, 0, 3)], link.Value.Ranges);
        Assert.Null(TerminalLinks.Find(buffer, 3, 1));
    }

    [Fact]
    public void PlainLinksCanStartInHistoryOutsideTheViewport()
    {
        var buffer = new TerminalBuffer(10, 2);
        buffer.Write("https://example.test/pathmore\r\nend");
        buffer.ScrollTo(1);
        var link = TerminalLinks.Find(buffer, 3, 0);
        Assert.NotNull(link);
        Assert.Equal("https://example.test/pathmore", link.Value.Target);
        Assert.Equal([new TerminalLinkRange(0, 0, 10), new TerminalLinkRange(1, 0, 9)], link.Value.Ranges);
        buffer.ScrollTo(0);
        link = TerminalLinks.Find(buffer, 3, 0);
        Assert.NotNull(link);
        Assert.Equal("https://example.test/pathmore", link.Value.Target);
        Assert.Equal([new TerminalLinkRange(0, 0, 9)], link.Value.Ranges);
    }

    [Fact]
    public void WideCellsAndHardNewlinesKeepExplicitLinkRanges()
    {
        var buffer = new TerminalBuffer(12, 4);
        buffer.Write("\u001b]8;;https://target.test\u001b\\界🙂\r\nend\u001b]8;;\u001b\\!");
        var link = TerminalLinks.Find(buffer, 1, 0);
        Assert.NotNull(link);
        Assert.Equal([new TerminalLinkRange(0, 0, 4), new TerminalLinkRange(1, 0, 3)], link.Value.Ranges);
        AssertLink(link, TerminalLinks.Find(buffer, 3, 0));
        AssertLink(link, TerminalLinks.Find(buffer, 2, 1));
        Assert.Null(TerminalLinks.Find(buffer, 3, 1));
        Assert.Equal("https://target.test", buffer.GetCell(0, 0).Hyperlink);
        Assert.Equal("https://target.test", buffer.GetCell(2, 0).Hyperlink);
    }

    private static void AssertLink(TerminalLink? expected, TerminalLink? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected!.Value.Target, actual.Value.Target);
        Assert.Equal(expected.Value.Ranges.ToArray(), actual.Value.Ranges.ToArray());
    }

    [Fact]
    public void InvalidLinksDoNotOpenAndPlainLinksDoNotCrossHardNewlines()
    {
        var buffer = new TerminalBuffer(60, 4);
        buffer.Write("https://\r\nexample.test https:/// host.test nothttps://other.test");
        Assert.Null(TerminalLinks.Find(buffer, 3, 0));
        Assert.Null(TerminalLinks.Find(buffer, 3, 1));
        Assert.Null(TerminalLinks.Find(buffer, 19, 1));
        Assert.Null(TerminalLinks.Find(buffer, 45, 1));
        buffer.Clear();
        buffer.Write("\u001b]8;;javascript:alert(1)\u001b\\label\u001b]8;;\u001b\\");
        Assert.Null(TerminalLinks.Find(buffer, 1, 0));
    }
}
