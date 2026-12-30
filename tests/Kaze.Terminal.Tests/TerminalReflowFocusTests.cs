namespace Kaze.Terminal.Tests;

using Kaze.Terminal.VT;

public sealed class TerminalReflowFocusTests
{
    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void ReflowPreservesLogicalHistoryAcrossTheScreenBoundary(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(4, 2, 20, mode);
        buffer.Write("abcdefghij\r\nZ");
        Assert.Equal(2, buffer.ScrollbackCount);
        Assert.True(buffer.GetLineWrap(-1).Wrapped);
        buffer.Resize(8, 2);
        Assert.Equal(1, buffer.ScrollbackCount);
        Assert.Equal("abcdefgh", Row(buffer, -1));
        Assert.Equal("ij", Row(buffer, 0));
        Assert.Equal("Z", Row(buffer, 1));
        Assert.True(buffer.GetLineWrap(-1).Wrapped);
        Assert.False(buffer.GetLineWrap(0).Wrapped);
        buffer.Resize(3, 2);
        Assert.Equal(3, buffer.ScrollbackCount);
        Assert.Equal("abc", Row(buffer, -3));
        Assert.Equal("def", Row(buffer, -2));
        Assert.Equal("ghi", Row(buffer, -1));
        Assert.Equal("j", Row(buffer, 0));
        Assert.Equal("Z", Row(buffer, 1));
        Assert.True(buffer.GetLineWrap(-1).Wrapped);
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void ReflowKeepsGraphemesStylesLinksAndExplicitNewlines(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(8, 2, 20, mode);
        buffer.Write("\u001b[38;2;4;5;6m\u001b[4:3m\u001b]8;;https://example.test\u001b\\A界e\u0301\u001b]8;;\u001b\\\u001b[0m\r\nB\r\nC");
        buffer.Resize(3, 2);
        Assert.Equal("A界", Row(buffer, -2));
        Assert.Equal("e\u0301", Row(buffer, -1));
        Assert.Equal(2, buffer.GetCellAt(1, -2).Width);
        Assert.Equal(0, buffer.GetCellAt(2, -2).Width);
        Assert.Equal("https://example.test", buffer.GetCellAt(0, -1).Hyperlink);
        Assert.Equal(new TerminalColor(4, 5, 6), buffer.GetCellAt(0, -1).Style.Foreground);
        Assert.Equal(TerminalUnderlineStyle.Curly, buffer.GetCellAt(0, -1).Style.UnderlineStyle);
        Assert.False(buffer.GetLineWrap(-1).Wrapped);
        buffer.Resize(8, 2);
        Assert.Equal("A界e\u0301", Row(buffer, -1));
        Assert.Equal("https://example.test", buffer.GetCellAt(1, -1).Hyperlink);
        Assert.Equal("B", Row(buffer, 0));
        Assert.Equal("C", Row(buffer, 1));
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void ReflowKeepsViewportAnchorAndCursor(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(4, 2, 20, mode);
        buffer.Write("abcdefghij\r\nZ\r\nY");
        buffer.ScrollTo(3);
        buffer.Resize(8, 2);
        Assert.Equal(2, buffer.ScrollOffset);
        Assert.Equal("abcdefgh", Row(buffer, -2));
        Assert.Equal("ij", Row(buffer, -1));
        buffer.ScrollTo(0);
        buffer.Resize(3, 2);
        Assert.Equal((1, 1), (buffer.CursorX, buffer.CursorY));
        Assert.Equal("Y", Row(buffer, 1));
    }

    [Fact]
    public void ReflowRemapsShellIntegrationColumnsAndPreservesDelayedWrapping()
    {
        var buffer = new TerminalBuffer(4, 2);
        buffer.Write("\u001b]133;A\u001b\\abcdef\u001b]133;B\u001b\\gh");
        buffer.Resize(8, 2);
        var block = buffer.Protocols.ShellIntegration.ActiveBlock!;
        Assert.Equal((0, 6), (block.InputStartRow, block.InputStartColumn));
        Assert.Equal((7, 0), (buffer.CursorX, buffer.CursorY));
        buffer.Write("i");
        Assert.Equal("abcdefgh", Row(buffer, 0));
        Assert.Equal("i", Row(buffer, 1));
        Assert.True(buffer.GetLineWrap(0).Wrapped);
    }

    [Fact]
    public void UnlimitedPageHistoryReflowsWhileDisabledRingHistoryDoesNotReturn()
    {
        var page = new TerminalBuffer(4, 2, -1, TerminalScrollbackMode.PageBuffer);
        page.Write("abcdefghij\r\nZ\r\nY");
        page.Resize(2, 2);
        Assert.Equal(5, page.ScrollbackCount);
        page.Resize(8, 2);
        Assert.Equal("abcdefgh", Row(page, -2));
        Assert.Equal("ij", Row(page, -1));
        var ring = new TerminalBuffer(4, 2, 0);
        ring.Write("abcdefghij\r\nZ");
        ring.Resize(2, 2);
        Assert.Equal(0, ring.ScrollbackCount);
        Assert.Equal("ij", Row(ring, 0));
        Assert.Equal("Z", Row(ring, 1));
    }

    [Fact]
    public void FocusReportsPaneTabWindowAndDetachChangesOnceInOrder()
    {
        using var layout = new TerminalLayout();
        using var other = new TerminalLayout();
        var events = new List<string>();
        void Watch(TerminalPane pane, string name) => pane.Session!.Buffer.Response += value => events.Add(name + value);
        var tab = layout.Add(shell: "kaze-missing-shell");
        var first = tab.Active!;
        Watch(first, "first");
        first.Session!.Buffer.Write("\u001b[?1004h");
        layout.SetWindowFocus(true);
        layout.SetWindowFocus(true);
        var second = layout.Split(tab, true, shell: "kaze-missing-shell");
        Watch(second, "second");
        second.Session!.Buffer.Write("\u001b[?1004h");
        layout.Focus(tab, first);
        layout.Focus(tab, first);
        layout.Focus(tab, second);
        var next = layout.Add(shell: "kaze-missing-shell");
        var third = next.Active!;
        Watch(third, "third");
        third.Session!.Buffer.Write("\u001b[?1004h");
        layout.Activate(0);
        layout.SetWindowFocus(false);
        layout.SetWindowFocus(false);
        layout.Focus(tab, first);
        layout.SetWindowFocus(true);
        layout.ClosePane(tab, first);
        layout.DetachTab(tab);
        other.SetWindowFocus(true);
        other.AttachTab(tab);
        other.SetWindowFocus(false);
        Assert.Equal(["first\u001b[I", "first\u001b[O", "second\u001b[O", "first\u001b[I", "first\u001b[O", "second\u001b[I", "second\u001b[O", "third\u001b[O", "second\u001b[I", "second\u001b[O", "first\u001b[I", "first\u001b[O", "second\u001b[I", "second\u001b[O", "third\u001b[I", "second\u001b[I", "second\u001b[O"], events);
    }

    [Fact]
    public void HeadlessWindowReportsFocusToItsActiveSession()
    {
        using var app = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration());
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var first = tab.Active!;
        var events = new List<string>();
        first.Session!.Buffer.Response += events.Add;
        first.Session.Buffer.Write("\u001b[?1004h");
        ((HeadlessWindowStub)(object)app.window).RaiseFocus(true);
        var second = app.layout.Split(tab, true, shell: "kaze-missing-shell");
        second.Session!.Buffer.Response += events.Add;
        second.Session.Buffer.Write("\u001b[?1004h");
        ((HeadlessWindowStub)(object)app.window).RaiseFocus(false);
        Assert.Equal(["\u001b[I", "\u001b[O", "\u001b[O"], events);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AlacrittyMouseHidingDoesNotChangePaneHover(bool hide)
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-hover-{Guid.NewGuid():N}.toml");
        try
        {
            File.WriteAllText(path, $"[mouse]\nhide_when_typing={hide.ToString().ToLowerInvariant()}\n");
            foreach (var hover in new[] { false, true })
            {
                var config = new TerminalConfiguration { FocusOnHover = hover, HideMouseWhenTyping = !hide };
                TerminalAlacrittyImport.Import(path, config);
                Assert.Equal(hover, config.FocusOnHover);
                Assert.Equal(hide, config.HideMouseWhenTyping);
            }
            File.WriteAllText(path, "[font]\nsize=16\n");
            var unchanged = new TerminalConfiguration { FocusOnHover = true, HideMouseWhenTyping = true };
            TerminalAlacrittyImport.Import(path, unchanged);
            Assert.True(unchanged.FocusOnHover);
            Assert.True(unchanged.HideMouseWhenTyping);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MouseSettingsRoundTripIndependently()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-hover-{Guid.NewGuid():N}.toml");
        try
        {
            var config = new TerminalConfiguration { FocusOnHover = true, HideMouseWhenTyping = false };
            config.Save(path);
            var loaded = TerminalConfiguration.Load(path);
            Assert.True(loaded.FocusOnHover);
            Assert.False(loaded.HideMouseWhenTyping);
            config.FocusOnHover = false;
            config.HideMouseWhenTyping = true;
            config.Save(path);
            loaded = TerminalConfiguration.Load(path);
            Assert.False(loaded.FocusOnHover);
            Assert.True(loaded.HideMouseWhenTyping);
        }
        finally { File.Delete(path); }
    }

    private static string Row(TerminalBuffer buffer, int row) => string.Concat(Enumerable.Range(0, buffer.Columns).Select(column => buffer.GetCellAt(column, row).Text)).TrimEnd();
}
