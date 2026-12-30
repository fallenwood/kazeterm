namespace Kaze.Terminal.Tests;

using System.IO.Compression;
using System.Text;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using SkiaSharp;

public sealed class TerminalModernVtProtocolTests
{
    private sealed class RecordingPty : IPseudoTerminal
    {
        public readonly List<string> Written = [];
        public bool IsRunning => true;
        public event Action<byte[], int>? Output;
        public event Action<int>? Exited;
        public event Action<string>? Error;
        public void Start() { }
        public void Write(byte[] data) => this.Written.Add(Encoding.UTF8.GetString(data));
        public void Resize(int columns, int rows) { }
        public void Dispose() { _ = this.Output; _ = this.Exited; _ = this.Error; }
    }

    [Fact]
    public void KittyKeyboardProtocolPushPopSetQueryAndEncodingWorkAcrossMainAndAlternateScreens()
    {
        var pty = new RecordingPty();
        using var session = new TerminalSession(pty);
        var responses = new List<string>();
        session.Buffer.Response += responses.Add;

        session.Buffer.Write("\u001b[?u");
        Assert.Equal("\u001b[?0u", Assert.Single(responses));
        responses.Clear();

        // Push Disambiguate + ReportEventTypes (1 | 2 = 3)
        session.Buffer.Write("\u001b[>3u\u001b[?u");
        Assert.Equal(TerminalKittyKeyboardFlags.DisambiguateEscapeCodes | TerminalKittyKeyboardFlags.ReportEventTypes, session.Buffer.KittyKeyboardFlags);
        Assert.Equal("\u001b[?3u", Assert.Single(responses));
        responses.Clear();

        // Ctrl+I disambiguates from Tab; Shift+Enter sends CSI 13;2u; Escape sends CSI 27u
        pty.Written.Clear();
        session.SendKey(TerminalKey.I, control: true);
        session.SendKey(TerminalKey.Enter, shift: true);
        session.SendKey(TerminalKey.Escape);
        session.SendKey(TerminalKey.A, control: true, shift: false, alt: false, TerminalKeyEventType.Release);
        Assert.Equal(["\u001b[105;5u", "\u001b[13;2u", "\u001b[27u", "\u001b[97;5:3u"], pty.Written);
        pty.Written.Clear();

        // Alternate screen has its own independent stack
        session.Buffer.Write("\u001b[?1049h\u001b[?u");
        Assert.Equal(TerminalKittyKeyboardFlags.None, session.Buffer.KittyKeyboardFlags);
        Assert.Equal("\u001b[?0u", Assert.Single(responses));
        responses.Clear();

        // Set flags with mode=2 (OR) and mode=3 (AND NOT)
        session.Buffer.Write("\u001b[=1;1u\u001b[=8;2u\u001b[?u");
        Assert.Equal("\u001b[?9u", Assert.Single(responses));
        responses.Clear();
        session.Buffer.Write("\u001b[=1;3u\u001b[?u");
        Assert.Equal("\u001b[?8u", Assert.Single(responses));
        responses.Clear();

        // Leave alternate screen restores main stack
        session.Buffer.Write("\u001b[?1049l\u001b[?u");
        Assert.Equal("\u001b[?3u", Assert.Single(responses));
        responses.Clear();

        // Pop main stack
        session.Buffer.Write("\u001b[<1u\u001b[?u");
        Assert.Equal(TerminalKittyKeyboardFlags.None, session.Buffer.KittyKeyboardFlags);
        Assert.Equal("\u001b[?0u", Assert.Single(responses));
    }

    [Fact]
    public void ModifyOtherKeysAndXtermModifiedKeysEncodeProperly()
    {
        var pty = new RecordingPty();
        using var session = new TerminalSession(pty);
        var responses = new List<string>();
        session.Buffer.Response += responses.Add;

        // Standard xterm modified arrows and function keys
        session.SendKey(TerminalKey.Left, control: true);
        session.SendKey(TerminalKey.Up, shift: true);
        session.SendKey(TerminalKey.Right, control: true, shift: true);
        session.SendKey(TerminalKey.F1, alt: true);
        session.SendKey(TerminalKey.F5, control: true);
        session.SendKey(TerminalKey.Delete, shift: true);
        Assert.Equal(["\u001b[1;5D", "\u001b[1;2A", "\u001b[1;6C", "\u001b[1;3P", "\u001b[15;5~", "\u001b[3;2~"], pty.Written);
        pty.Written.Clear();

        // Enable modifyOtherKeys level 2 and query
        session.Buffer.Write("\u001b[>4;2m\u001b[?4m");
        Assert.Equal(2, session.Buffer.ModifyOtherKeys);
        Assert.Equal("\u001b[>4;2m", Assert.Single(responses));
        pty.Written.Clear();
        session.SendKey(TerminalKey.Enter, shift: true);
        session.SendKey(TerminalKey.A, control: true);
        Assert.Equal(["\u001b[27;2;13~", "\u001b[27;5;97~"], pty.Written);
    }

    [Fact]
    public void SynchronizedOutputSuppressesIntermediateRedrawNotificationsUntilDisabled()
    {
        var buffer = new TerminalBuffer(20, 4);
        var notifications = 0;
        buffer.Changed += () => notifications++;

        buffer.Write("\u001b[?2026h");
        Assert.True(buffer.SynchronizedOutput);
        Assert.Equal(0, notifications);

        buffer.Write("frame part 1");
        buffer.Write(" frame part 2");
        Assert.Equal(0, notifications);
        Assert.Equal("frame part 1 frame p", buffer.GetText(0, 0));

        buffer.Write("\u001b[?2026l");
        Assert.False(buffer.SynchronizedOutput);
        Assert.Equal(1, notifications);
    }

    [Fact]
    public void FocusReportingThemeReportingGraphemeModeAndDecscusrWork()
    {
        var buffer = new TerminalBuffer(20, 4);
        var responses = new List<string>();
        buffer.Response += responses.Add;
        buffer.Protocols.PaletteProvider = () => new(new(240, 240, 240), new(20, 20, 24), new(100, 150, 250), DarkTheme: true);

        buffer.Write("\u001b[?1004h\u001b[?2027h\u001b[?2031h");
        Assert.True(buffer.FocusReporting);
        Assert.True(buffer.GraphemeClusterMode);
        Assert.True(buffer.ThemeReporting);

        buffer.ReportFocus(true);
        buffer.ReportFocus(false);
        buffer.ReportTheme(true);
        buffer.ReportTheme(false);
        buffer.Write("\u001b[?996n");
        Assert.Equal(["\u001b[I", "\u001b[O", "\u001b[?997;1n", "\u001b[?997;2n", "\u001b[?997;1n"], responses);

        // DECSCUSR cursor style + blink state
        buffer.Write("\u001b[6 q");
        Assert.Equal(TerminalCursorStyle.SteadyBar, buffer.CursorStyle);
        Assert.False(buffer.CursorBlinking);

        buffer.Write("\u001b[3 q");
        Assert.Equal(TerminalCursorStyle.BlinkingUnderline, buffer.CursorStyle);
        Assert.True(buffer.CursorBlinking);

        buffer.Write("\u001b[0 q");
        Assert.Equal(TerminalCursorStyle.Default, buffer.CursorStyle);
        Assert.True(buffer.CursorBlinking);
    }

    [Fact]
    public void SgrColonSubparametersUnderlineStylesUnderlineColorBlinkAndOverlineWork()
    {
        var buffer = new TerminalBuffer(30, 4, 10, TerminalScrollbackMode.PageBuffer);
        // Curly underline (4:3), underline color RGB via ITU colon form (58:2::255:80:40), foreground via colon form (38:2::10:20:30), blink (5), overline (53)
        buffer.Write("\u001b[4:3;58:2::255:80:40;38:2::10:20:30;5;53mA\u001b[4:4;58;5;196;55;25mB\u001b[59;24mC\r\nD\r\nE\r\nF\r\nG");

        // Verify cell A survived scroll into PageBuffer scrollback with full extended style!
        var cellA = buffer.GetCellAt(0, -1);
        Assert.Equal("A", cellA.Text);
        Assert.Equal(new TerminalColor(10, 20, 30), cellA.Style.Foreground);
        Assert.Equal(TerminalUnderlineStyle.Curly, cellA.Style.UnderlineStyle);
        Assert.Equal(new TerminalColor(255, 80, 40), cellA.Style.UnderlineColor);
        Assert.True((cellA.Style.Attributes & (TerminalAttributes.Underline | TerminalAttributes.Blink | TerminalAttributes.Overline)) == (TerminalAttributes.Underline | TerminalAttributes.Blink | TerminalAttributes.Overline));

        var cellB = buffer.GetCellAt(1, -1);
        Assert.Equal("B", cellB.Text);
        Assert.Equal(TerminalUnderlineStyle.Dotted, cellB.Style.UnderlineStyle);
        Assert.Equal(TerminalColor.FromIndex(196), cellB.Style.UnderlineColor);
        Assert.False((cellB.Style.Attributes & TerminalAttributes.Blink) != 0);
        Assert.False((cellB.Style.Attributes & TerminalAttributes.Overline) != 0);

        var cellC = buffer.GetCellAt(2, -1);
        Assert.Equal("C", cellC.Text);
        Assert.Equal(TerminalUnderlineStyle.None, cellC.Style.UnderlineStyle);
        Assert.Null(cellC.Style.UnderlineColor);

        // Render through TerminalView to verify Skia path drawing for curly/dotted/double/dashed/overline
        var viewBuffer = new TerminalBuffer(20, 2);
        viewBuffer.Write("\u001b[4:2mD\u001b[4:3;58:2::255:0:0mW\u001b[4:4m.\u001b[4:5;53m-\u001b[0m");
        using var view = new TerminalView(15);
        using var bitmap = new SKBitmap(300, 80);
        using var canvas = new SKCanvas(bitmap);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Gray, SKColors.Cyan);
        view.Draw(canvas, viewBuffer, new SKRect(0, 0, 300, 80), palette, true, true);
        // Verify red pixels from curly underline color appear on bitmap
        var foundRed = false;
        for (var y = 0; y < bitmap.Height && !foundRed; y++)
            for (var x = 0; x < bitmap.Width; x++)
                if (bitmap.GetPixel(x, y) is { Red: > 200, Green: < 50, Blue: < 50 }) { foundRed = true; break; }
        Assert.True(foundRed);
    }

    [Fact]
    public void OscDynamicColorsPaletteProgressAndNotificationsWork()
    {
        var buffer = new TerminalBuffer(20, 4);
        var responses = new List<string>();
        buffer.Response += responses.Add;
        buffer.Protocols.PaletteProvider = () => new(new(0xaa, 0xbb, 0xcc), new(0x11, 0x22, 0x33), new(0x44, 0x55, 0x66));

        // Query OSC 10/11/12 with BEL and ST
        buffer.Write("\u001b]10;?\a\u001b]11;?\u001b\\\u001b]12;?\u001b\\");
        Assert.Equal([
            "\u001b]10;rgb:aaaa/bbbb/cccc\a",
            "\u001b]11;rgb:1111/2222/3333\u001b\\",
            "\u001b]12;rgb:4444/5555/6666\u001b\\"
        ], responses);
        responses.Clear();

        // Override and reset OSC 10/11/12 & OSC 4/104
        buffer.Write("\u001b]10;#ff8800\u001b\\\u001b]4;1;rgb:10/20/30\u001b\\\u001b]4;1;?\u001b\\");
        Assert.Equal(new TerminalColor(0xff, 0x88, 0x00), buffer.Protocols.ForegroundColorOverride);
        Assert.Equal(new TerminalColor(0x10, 0x20, 0x30), buffer.Protocols.PaletteOverrides[1]);
        Assert.Equal("\u001b]4;1;rgb:1010/2020/3030\u001b\\", Assert.Single(responses));
        responses.Clear();

        buffer.Write("\u001b]110\u001b\\\u001b]104;1\u001b\\");
        Assert.Null(buffer.Protocols.ForegroundColorOverride);
        Assert.False(buffer.Protocols.PaletteOverrides.ContainsKey(1));

        // OSC 9;4 progress and OSC 9 / 777 notifications
        buffer.Write("\u001b]9;4;1;75\u001b\\");
        Assert.Equal(new TerminalProgress(TerminalProgressState.Normal, 75), buffer.Protocols.Progress);
        buffer.Write("\u001b]9;4;0\u001b\\");
        Assert.Equal(TerminalProgressState.None, buffer.Protocols.Progress.State);

        buffer.Write("\u001b]9;Build complete\u001b\\");
        Assert.Equal(new TerminalNotification(string.Empty, "Build complete"), buffer.Protocols.Notification);
        buffer.Write("\u001b]777;notify;Cargo;Tests passed\u001b\\");
        Assert.Equal(new TerminalNotification("Cargo", "Tests passed"), buffer.Protocols.Notification);
    }

    [Fact]
    public void DeviceQueriesDa1Da2XtversionDecrqmXtwinopsAndXtgettcapRespondCorrectly()
    {
        var buffer = new TerminalBuffer(80, 24);
        buffer.SetCellMetrics(9, 18);
        var responses = new List<string>();
        buffer.Response += responses.Add;

        buffer.Write("\u001b[c\u001b[>c\u001b[>q\u001b[?2026$p\u001b[?2026h\u001b[?2026$p\u001b[?2026l");
        Assert.Equal("\u001b[?65;1;4;6;18;22c", responses[0]);
        Assert.Equal("\u001b[>65;500;1c", responses[1]);
        Assert.StartsWith("\u001bP>|kazeterm ", responses[2]);
        Assert.Equal("\u001b[?2026;2$y", responses[3]);
        Assert.Equal("\u001b[?2026;1$y", responses[4]);
        responses.Clear();

        // XTWINOPS 14t, 16t, 18t
        buffer.Write("\u001b[14t\u001b[16t\u001b[18t");
        Assert.Equal(["\u001b[4;432;720t", "\u001b[6;18;9t", "\u001b[8;24;80t"], responses);
        responses.Clear();

        // XTGETTCAP (RGB = 524742, unknown = 464F4F)
        buffer.Write("\u001bP+q524742;464F4F\u001b\\");
        Assert.Equal(["\u001bP1+r524742\u001b\\", "\u001bP0+r464F4F\u001b\\"], responses);
    }

    [Fact]
    public void ResizeReflowsSoftWrappedLinesOnNarrowAndWiden()
    {
        var buffer = new TerminalBuffer(6, 4);
        buffer.Write("abcdefghij");
        Assert.Equal("abcdef", buffer.GetText(0, 0));
        Assert.Equal("ghij  ", buffer.GetText(1, 1));
        Assert.True(buffer.GetLineWrap(0).Wrapped);

        // Widen to 12 columns -> unwrapped back onto a single line!
        buffer.Resize(12, 4);
        Assert.Equal("abcdefghij  ", buffer.GetText(0, 0));
        Assert.Equal(new string(' ', 12), buffer.GetText(1, 1));
        Assert.False(buffer.GetLineWrap(0).Wrapped);
        Assert.Equal((10, 0), (buffer.CursorX, buffer.CursorY));

        // Re-wrap by writing wrapped text and narrowing
        var narrow = new TerminalBuffer(8, 5);
        narrow.Write("1234567890");
        Assert.True(narrow.GetLineWrap(0).Wrapped);
        narrow.Resize(4, 5);
        Assert.Equal("1234", narrow.GetText(0, 0));
        Assert.Equal("5678", narrow.GetText(1, 1));
        Assert.Equal("90  ", narrow.GetText(2, 2));
        Assert.Equal((2, 2), (narrow.CursorX, narrow.CursorY));
    }

    [Fact]
    public void CustomTabStopsLeftRightMarginsAndDecSpecialGraphicsWork()
    {
        var buffer = new TerminalBuffer(12, 4);
        // Clear all tab stops, set one at column 3 and 7
        buffer.Write("\u001b[3g\u001b[1;4H\u001bH\u001b[1;8H\u001bH\u001b[1;1H\tX\tY\u001b[Z");
        Assert.Equal("X", buffer.GetCell(3, 0).Text);
        Assert.Equal("Y", buffer.GetCell(7, 0).Text);
        Assert.Equal(7, buffer.CursorX); // Z moves back to tab stop at col 7 from col 8

        // DEC Special Graphics G0
        var box = new TerminalBuffer(10, 2);
        box.Write("\u001b(0lqqk\u001b(BA");
        Assert.Equal("┌──┐A", box.GetText(0, 0)[..5]);

        // DECLRMM (?69h) + DECSLRM (CSI 3;6s)
        var margin = new TerminalBuffer(8, 3);
        margin.Write("12345678\r\nabcdefgh\r\nABCDEFGH");
        margin.Write("\u001b[?69h\u001b[3;6s\u001b[1S");
        // Only columns 2..5 (0-based) scrolled up; columns 0..1 and 6..7 stay intact
        Assert.Equal("12cdef78", margin.GetText(0, 0));
        Assert.Equal("abCDEFgh", margin.GetText(1, 1));
        Assert.Equal("AB    GH", margin.GetText(2, 2));
    }

    [Fact]
    public void SixelAndITerm2InlineImagesCreateGraphicsPlacements()
    {
        var buffer = new TerminalBuffer(40, 10);
        // Sixel 2x6 red bar: #1;2;100;0;0 !2~
        buffer.Write("\u001bPq#1;2;100;0;0#1!2~\u001b\\");
        var sixelPlacement = Assert.Single(buffer.Graphics.Placements);
        var sixelImage = buffer.Graphics.Image(sixelPlacement.Id);
        Assert.NotNull(sixelImage);
        Assert.Equal(2, sixelImage.Width);
        Assert.Equal(6, sixelImage.Height);
        Assert.Equal(255, sixelImage.Pixels[0]); // R
        Assert.Equal(0, sixelImage.Pixels[1]);   // G
        Assert.Equal(0, sixelImage.Pixels[2]);   // B
        Assert.Equal(255, sixelImage.Pixels[3]); // A

        // iTerm2 OSC 1337 inline 1x1 green PNG
        var png = Create1x1Png(0, 255, 0, 255);
        buffer.Write($"\u001b]1337;File=inline=1;width=2;height=1:{Convert.ToBase64String(png)}\a");
        Assert.Equal(2, buffer.Graphics.Placements.Count);
        var iterm = buffer.Graphics.Image(buffer.Graphics.Placements[1].Id);
        Assert.NotNull(iterm);
        Assert.Equal((1, 1), (iterm.Width, iterm.Height));
        Assert.Equal([0, 255, 0, 255], iterm.Pixels);
    }

    private static byte[] Create1x1Png(byte r, byte g, byte b, byte a)
    {
        using var stream = new MemoryStream();
        stream.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        WriteChunk(stream, "IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 6, 0, 0, 0]);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, true))
            zlib.Write([0, r, g, b, a]);
        WriteChunk(stream, "IDAT", compressed.ToArray());
        WriteChunk(stream, "IEND", []);
        return stream.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        stream.Write(len);
        stream.Write(Encoding.ASCII.GetBytes(type));
        stream.Write(data);
        stream.Write([0, 0, 0, 0]);
    }
}
