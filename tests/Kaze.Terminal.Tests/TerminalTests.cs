namespace Kaze.Terminal.Tests;

using System.Text;
using Kaze.Terminal.VT;

public sealed class TerminalTests
{
    [Fact]
    public void CursorMovementAndEraseFollowVtRules()
    {
        var buffer = new TerminalBuffer(10, 3);
        buffer.Write("abcdef\u001b[2DXY");
        Assert.Equal("abcdXY", buffer.GetText(0, 0)[..6]);
        buffer.Write("\u001b[2;3HZ\u001b[1;1H\u001b[K");
        Assert.Equal("          ", buffer.GetText(0, 0));
        Assert.Equal("Z", buffer.GetCell(2, 1).Text);
        Assert.Equal((0, 0), (buffer.CursorX, buffer.CursorY));
    }

    [Fact]
    public void StreamingUtf8AndStylesRemainStableAcrossWrites()
    {
        var buffer = new TerminalBuffer(15, 3);
        buffer.Write("\u001b[31m");
        var encoded = Encoding.UTF8.GetBytes("界e\u0301");
        buffer.Write(encoded.AsSpan(0, 1));
        buffer.Write(encoded.AsSpan(1));
        Assert.Equal("界", buffer.GetCell(0, 0).Text);
        Assert.Equal(0, buffer.GetCell(1, 0).Width);
        Assert.Equal("e\u0301", buffer.GetCell(2, 0).Text);
        Assert.Equal(TerminalColor.Ansi[1], buffer.GetCell(0, 0).Style.Foreground);
        buffer.Write("\u001b[0m!");
        Assert.Null(buffer.GetCell(3, 0).Style.Foreground);
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void ScrollingAndAlternateScreenPreserveHistory(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(10, 2, scrollbackMode: mode);
        buffer.Write("first\r\nsecond\r\nthird");
        Assert.Equal(1, buffer.ScrollbackCount);
        buffer.Scroll(1);
        Assert.Equal('f', buffer.GetCell(0, 0).Text[0]);
        buffer.Scroll(-1);
        buffer.Write("\u001b[?1049hALT");
        Assert.Equal("ALT", buffer.GetText(0, 0)[..3]);
        buffer.Write("\u001b[?1049l");
        Assert.Equal("second", buffer.GetText(0, 0)[..6]);
        Assert.Equal("third", buffer.GetText(1, 1)[..5]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    public void ScrollbackWrapsAndPreservesHistoryOrder(int limit)
    {
        var buffer = new TerminalBuffer(4, 2, limit);
        for (var index = 0; index < 20; index++)
        {
            if (index > 0) buffer.Write("\r\n");
            buffer.Write(((char)('A' + index)).ToString());

            var count = Math.Min(Math.Max(0, index - 1), limit);
            Assert.Equal(count, buffer.ScrollbackCount);
            for (var row = -count; row < 0; row++)
            {
                Assert.Equal(((char)('A' + index - 1 + row)).ToString(), buffer.GetCellAt(0, row).Text);
            }

            Assert.Equal(default, buffer.GetCellAt(0, -count - 1));
            if (index > 0) Assert.Equal(((char)('A' + index - 1)).ToString(), buffer.GetCell(0, 0).Text);
            Assert.Equal(((char)('A' + index)).ToString(), buffer.GetCell(0, index == 0 ? 0 : 1).Text);
        }

        buffer.ScrollTo(limit);
        Assert.Equal(limit, buffer.ScrollOffset);
        Assert.Equal(((char)('A' + 18 - limit)).ToString(), buffer.GetCell(0, 0).Text);
        buffer.Scroll(-1);
        Assert.Equal(limit - 1, buffer.ScrollOffset);
        buffer.ScrollTo(int.MaxValue);
        Assert.Equal(limit, buffer.ScrollOffset);
    }

    [Fact]
    public void ScrollbackLimitChangesKeepNewestRowsAndAllowRegrowth()
    {
        var buffer = new TerminalBuffer(4, 2, 5);
        buffer.Write("A\r\nB\r\nC\r\nD\r\nE\r\nF\r\nG\r\nH\r\nI");
        buffer.ScrollTo(5);
        Assert.Equal(5, buffer.ScrollbackCount);
        Assert.Equal("C", buffer.GetCellAt(0, -5).Text);

        buffer.SetScrollbackLimit(2);
        Assert.Equal(2, buffer.ScrollbackCount);
        Assert.Equal(2, buffer.ScrollOffset);
        Assert.Equal("F", buffer.GetCellAt(0, -2).Text);
        Assert.Equal("G", buffer.GetCellAt(0, -1).Text);
        Assert.Equal("F", buffer.GetCell(0, 0).Text);

        buffer.SetScrollbackLimit(0);
        Assert.Equal(0, buffer.ScrollbackCount);
        Assert.Equal(0, buffer.ScrollOffset);
        buffer.Write("\r\nJ\r\nK");
        Assert.Equal(0, buffer.ScrollbackCount);
        Assert.Equal("J", buffer.GetCell(0, 0).Text);

        buffer.SetScrollbackLimit(4);
        buffer.Write("\r\nL\r\nM\r\nN\r\nO\r\nP");
        Assert.Equal(4, buffer.ScrollbackCount);
        Assert.Equal("K", buffer.GetCellAt(0, -4).Text);
        Assert.Equal("L", buffer.GetCellAt(0, -3).Text);
        Assert.Equal("M", buffer.GetCellAt(0, -2).Text);
        Assert.Equal("N", buffer.GetCellAt(0, -1).Text);
        Assert.Equal("O", buffer.GetCell(0, 0).Text);
        Assert.Equal("P", buffer.GetCell(0, 1).Text);
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void ScrollbackRetainsBlankAndStyledLinesWithoutAliasingTheScreen(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(4, 2, 4, mode);
        buffer.Write("\r\n\u001b[41m\u001b[K\r\n\u001b[0mX\r\nY");

        Assert.Equal(2, buffer.ScrollbackCount);
        Assert.Equal(new TerminalCell(string.Empty, default, 1), buffer.GetCellAt(0, -2));
        Assert.Equal(new TerminalCell(string.Empty, default, 1), buffer.GetCellAt(3, -2));
        Assert.Equal(new TerminalCell(string.Empty, new(Background: TerminalColor.Ansi[1]), 1), buffer.GetCellAt(0, -1));
        Assert.Equal(TerminalColor.Ansi[1], buffer.GetCellAt(3, -1).Style.Background);
        Assert.Equal("X", buffer.GetCell(0, 0).Text);
        Assert.Equal("Y", buffer.GetCell(0, 1).Text);

        buffer.Write("\u001b[1;1HZ");
        Assert.Equal("Z", buffer.GetCell(0, 0).Text);
        Assert.Equal(string.Empty, buffer.GetCellAt(0, -2).Text);
        Assert.Equal(string.Empty, buffer.GetCellAt(0, -1).Text);
        Assert.Equal(TerminalColor.Ansi[1], buffer.GetCellAt(0, -1).Style.Background);
    }

    [Fact]
    public void ScrollbackResizesWrappedRowsAndClipsWideCells()
    {
        var buffer = new TerminalBuffer(4, 2, 3);
        buffer.Write("AB界\r\nC\r\nD\r\nE\r\nF");
        Assert.Equal("界", buffer.GetCellAt(2, -3).Text);
        Assert.Equal(2, buffer.GetCellAt(2, -3).Width);
        Assert.Equal(0, buffer.GetCellAt(3, -3).Width);

        buffer.Resize(3, 3);
        Assert.Equal("A", buffer.GetCellAt(0, -3).Text);
        Assert.Equal("B", buffer.GetCellAt(1, -3).Text);
        Assert.Equal(new TerminalCell(string.Empty, default, 1), buffer.GetCellAt(2, -3));
        Assert.Equal("C", buffer.GetCellAt(0, -2).Text);
        Assert.Equal("D", buffer.GetCellAt(0, -1).Text);

        buffer.Resize(6, 4);
        Assert.Equal(new TerminalCell(string.Empty, default, 1), buffer.GetCellAt(2, -3));
        Assert.Equal(new TerminalCell(string.Empty, default, 1), buffer.GetCellAt(5, -3));
        buffer.Write("\u001b[4;1H\r\nG");
        Assert.Equal("C", buffer.GetCellAt(0, -3).Text);
        Assert.Equal("D", buffer.GetCellAt(0, -2).Text);
        Assert.Equal("E", buffer.GetCellAt(0, -1).Text);

        buffer.Resize(3, 2);
        Assert.Equal("C", buffer.GetCellAt(0, -3).Text);
        Assert.Equal("D", buffer.GetCellAt(0, -2).Text);
        Assert.Equal("E", buffer.GetCellAt(0, -1).Text);
    }

    [Theory]
    [InlineData(0, TerminalScrollbackMode.RingBuffer)]
    [InlineData(1, TerminalScrollbackMode.RingBuffer)]
    [InlineData(2, TerminalScrollbackMode.RingBuffer)]
    [InlineData(0, TerminalScrollbackMode.PageBuffer)]
    [InlineData(1, TerminalScrollbackMode.PageBuffer)]
    [InlineData(2, TerminalScrollbackMode.PageBuffer)]
    public void ClearingScrollbackResetsViewportAndAllowsReuse(int mode, TerminalScrollbackMode scrollbackMode)
    {
        var buffer = new TerminalBuffer(4, 2, 2, scrollbackMode);
        buffer.Write("A\r\nB\r\nC\r\nD\r\nE");
        buffer.ScrollTo(2);
        Assert.Equal(2, buffer.ScrollOffset);

        if (mode == 0) buffer.Clear();
        else if (mode == 1) buffer.Write("\u001b[3J");
        else buffer.Write("\u001bc");

        Assert.Equal(0, buffer.ScrollbackCount);
        Assert.Equal(0, buffer.ScrollOffset);
        Assert.Equal(default, buffer.GetCellAt(0, -1));
        buffer.Write("\u001b[HF\r\nG\r\nH\r\nI\r\nJ");
        Assert.Equal(2, buffer.ScrollbackCount);
        Assert.Equal("G", buffer.GetCellAt(0, -2).Text);
        Assert.Equal("H", buffer.GetCellAt(0, -1).Text);
        Assert.Equal("I", buffer.GetCell(0, 0).Text);
        Assert.Equal("J", buffer.GetCell(0, 1).Text);
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void ScrollbackSkipsPartialAndAlternateScrollingAndClampsSavedViewport(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(4, 3, 2, mode);
        buffer.Write("A\r\nB\r\nC");
        buffer.Write("\u001b[2;3r\u001b[3;1H\r\n");
        Assert.Equal(0, buffer.ScrollbackCount);
        buffer.Write("\u001b[rD\r\nE\r\nF\r\nG\r\nH");
        Assert.Equal(2, buffer.ScrollbackCount);
        buffer.ScrollTo(2);

        buffer.Write("\u001b[?1049hALT\r\n1\r\n2\r\n3");
        Assert.Equal(0, buffer.ScrollOffset);
        Assert.Equal(2, buffer.ScrollbackCount);
        buffer.SetScrollbackLimit(1);
        buffer.Write("\u001b[?1049l");
        Assert.Equal(1, buffer.ScrollOffset);
        Assert.Equal(1, buffer.ScrollbackCount);
        Assert.Equal("E", buffer.GetCell(0, 0).Text);
    }

    [Fact]
    public void ResizingAndTitleDoNotLoseCells()
    {
        var buffer = new TerminalBuffer(8, 3);
        buffer.Write("\u001b]2;title\u001b\\abc");
        buffer.Resize(12, 4);
        Assert.Equal("title", buffer.Title);
        Assert.Equal("abc", buffer.GetText(0, 0)[..3]);
        Assert.Equal(12, buffer.Columns);
        Assert.Equal(4, buffer.Rows);
    }

    [Fact]
    public void CursorReportAndBracketedPasteAreAvailableToHosts()
    {
        var buffer = new TerminalBuffer(10, 4);
        string? response = null;
        buffer.Response += value => response = value;
        buffer.Write("\u001b[2;3H\u001b[6n\u001b[?2004h");
        Assert.Equal("\u001b[2;3R", response);
        Assert.True(buffer.BracketedPaste);
    }

    [Fact]
    public void StyleChangesAtRightMarginKeepFollowingTextAtTheStartOfTheNextRow()
    {
        var buffer = new TerminalBuffer(12, 4);
        buffer.Write(new string(' ', 12) + "\u001b[38;2;79;82;88m../");
        Assert.Equal(" ", buffer.GetCell(11, 0).Text);
        Assert.Equal("../", buffer.GetText(1, 1)[..3]);
        Assert.Equal(new TerminalColor(79, 82, 88), buffer.GetCell(0, 1).Style.Foreground);

        buffer.Write(new string(' ', 9) + "\u001b[0m./");
        Assert.Equal(" ", buffer.GetCell(11, 1).Text);
        Assert.Equal("./", buffer.GetText(2, 2)[..2]);
        Assert.Null(buffer.GetCell(0, 2).Style.Foreground);
    }

    [Fact]
    public void NonMovingControlsPreservePendingWrapButCursorMovementCancelsIt()
    {
        var buffer = new TerminalBuffer(8, 3);
        string? response = null;
        buffer.Response += value => response = value;
        buffer.Write("12345678\u001b[?25l\u001b[6n\u001b[0m.");
        Assert.Equal("\u001b[1;8R", response);
        Assert.Equal("8", buffer.GetCell(7, 0).Text);
        Assert.Equal(".", buffer.GetCell(0, 1).Text);

        buffer.Write("\u001b[1;1Habcdefgh\u001b[1GX");
        Assert.Equal("Xbcdefgh", buffer.GetText(0, 0));
        Assert.Equal(".", buffer.GetCell(0, 1).Text);
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void SoftWrapMetadataSurvivesScrollbackSwitchesAndEviction(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(4, 2, 3, mode);
        buffer.Write("abcdefghi\r\nj");
        Assert.Equal(2, buffer.ScrollbackCount);
        Assert.Equal((true, false), buffer.GetLineWrap(-2));
        Assert.Equal((true, false), buffer.GetLineWrap(-1));
        Assert.Equal((false, false), buffer.GetLineWrap(0));
        Assert.Equal((false, false), buffer.GetLineWrap(-3));

        buffer.SetScrollbackMode(mode == TerminalScrollbackMode.RingBuffer ? TerminalScrollbackMode.PageBuffer : TerminalScrollbackMode.RingBuffer);
        Assert.Equal((true, false), buffer.GetLineWrap(-2));
        Assert.Equal((true, false), buffer.GetLineWrap(-1));
        buffer.SetScrollbackLimit(1);
        Assert.Equal((true, false), buffer.GetLineWrap(-1));
        buffer.SetScrollbackLimit(3);
        buffer.Write("klmn");
        buffer.Write("opqr");
        Assert.Equal((true, false), buffer.GetLineWrap(-1));
        Assert.Equal((false, false), buffer.GetLineWrap(1));
        buffer.Write("\u001b[3J");
        Assert.Equal((false, false), buffer.GetLineWrap(-1));
    }

    [Fact]
    public void WideCharactersWrapWithoutAnExtraColumnAndContinueAfterSurrogatePairs()
    {
        var buffer = new TerminalBuffer(4, 3);
        buffer.Write("abc😀xy");
        Assert.Equal((true, true), buffer.GetLineWrap(0));
        Assert.Equal("😀", buffer.GetCell(0, 1).Text);
        Assert.Equal(0, buffer.GetCell(1, 1).Width);
        Assert.Equal("x", buffer.GetCell(2, 1).Text);
        Assert.Equal("y", buffer.GetCell(3, 1).Text);

        buffer.Clear();
        buffer.Write("ab😀x");
        Assert.Equal((true, false), buffer.GetLineWrap(0));
        Assert.Equal("😀", buffer.GetCell(2, 0).Text);
        Assert.Equal("x", buffer.GetCell(0, 1).Text);
    }

    [Fact]
    public void WorkspaceMaintainsTheActiveSessionWhenTabsClose()
    {
        using var workspace = new TerminalWorkspace();
        Assert.False(workspace.Visible);
        workspace.Show(false);
        Assert.True(workspace.Visible);
        Assert.Empty(workspace.Sessions);
        var first = workspace.New(shell: "missing-shell");
        var second = workspace.New(shell: "missing-shell");
        var third = workspace.New(shell: "missing-shell");
        workspace.Activate(1);
        workspace.Close(0);
        Assert.Same(second, workspace.Active);
        workspace.Close(1);
        Assert.Same(second, workspace.Active);
        workspace.Close(0);
        Assert.Null(workspace.Active);
        Assert.Equal(-1, workspace.ActiveIndex);
        Assert.NotSame(first, third);
    }

    [Fact]
    public async Task ShellEmitsOutputAndExits()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return;
        var output = new System.Text.StringBuilder();
        var errors = new List<string>();
        using var session = new TerminalSession(report: errors.Add);
        session.Output += data => output.Append(Encoding.UTF8.GetString(data));
        var exited = new TaskCompletionSource();
        session.Exited += _ => exited.TrySetResult();
        var shell = OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe" : "/bin/sh";
        session.Start(shell, OperatingSystem.IsWindows()
            ? ["/d", "/s", "/c", "echo KAZE_TEST & ping -n 3 127.0.0.1 >nul"]
            : ["-c", "printf 'KAZE_TEST\\n'; sleep 1"]);
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(output.ToString().Contains("KAZE_TEST"), $"exit={session.ExitCode} output={output} errors={string.Join(';', errors)}");
        Assert.Empty(errors);
        Assert.True(session.Buffer.GetText().Contains("KAZE_TEST"), $"raw={Convert.ToHexString(Encoding.UTF8.GetBytes(output.ToString()))} buffer={session.Buffer.GetText()}");
    }

    [Fact]
    public async Task ShellCanReadInputAndExit()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return;
        var output = new System.Text.StringBuilder();
        var errors = new List<string>();
        using var session = new TerminalSession(report: errors.Add);
        session.Output += data => output.Append(Encoding.UTF8.GetString(data));
        var exited = new TaskCompletionSource();
        session.Exited += _ => exited.TrySetResult();
        var shell = OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe" : "/bin/sh";
        session.Start(shell, OperatingSystem.IsWindows() ? ["/d", "/k"] : []);
        await Task.Delay(200);
        Assert.True(session.IsRunning, string.Join(';', errors));
        session.Write(OperatingSystem.IsWindows() ? "echo KAZE_INPUT\r" : "printf 'KAZE_INPUT\\n'\n");
        await Task.Delay(1000);
        session.Write(OperatingSystem.IsWindows() ? "exit\r" : "exit\n");
        var completed = await Task.WhenAny(exited.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.True(completed == exited.Task, $"running={session.IsRunning} raw={Convert.ToHexString(Encoding.UTF8.GetBytes(output.ToString()))} errors={string.Join(';', errors)}");
        Assert.Contains("KAZE_INPUT", output.ToString());
        Assert.Empty(errors);
    }

    [Fact]
    public async Task UnixShellUsesItsWorkingDirectoryEnvironmentAndControllingTerminal()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return;
        var directory = Directory.CreateTempSubdirectory("kaze-pty-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "marker"), "KAZE_DIRECTORY");
            var errors = new List<string>();
            using var session = new TerminalSession(directory.FullName, report: errors.Add, environment: new Dictionary<string, string> { ["KAZE_PTY_TEST"] = "ready" });
            var exited = new TaskCompletionSource<int>();
            session.Exited += code => exited.TrySetResult(code);
            session.Start("/bin/sh", ["-c", "test -t 0 && test -t 1 && test -t 2 && stty size < /dev/tty && cat marker && printf '\\n%s:%s\\n' \"$KAZE_PTY_TEST\" \"$TERM\""]);
            Assert.Equal(0, await exited.Task.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Empty(errors);
            var output = session.Buffer.GetText();
            Assert.Contains("24 80", output);
            Assert.Contains("KAZE_DIRECTORY", output);
            Assert.Contains("ready:xterm-256color", output);
        }
        finally { directory.Delete(true); }
    }
}
