namespace Kaze.Terminal.Tests;

using System.Text;
using Kaze.Terminal.VT;

public sealed class TerminalVtScannerTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void VectorAndScalarScannersAgreeAtAllAlignments(int value)
    {
        var mode = (TerminalVtMode)value;
        var random = new Random(42);
        var bytes = new byte[193];
        var chars = new char[193];
        for (var index = 0; index < bytes.Length; index++)
        {
            bytes[index] = (byte)random.Next(256);
            chars[index] = (char)random.Next(65536);
        }
        for (var offset = 0; offset < 65; offset++)
        {
            for (var position = offset; position < bytes.Length; position++)
            {
                var special = mode is TerminalVtMode.String or TerminalVtMode.RawString ? (byte)(position % 2 == 0 ? 7 : 27) : mode == TerminalVtMode.Csi ? (byte)'m' : (byte)'\n';
                bytes[position] = special;
                chars[position] = (char)special;
                Assert.Equal(TerminalVtScanner.Find(bytes.AsSpan(offset), mode, true), TerminalVtScanner.Find(bytes.AsSpan(offset), mode));
                Assert.Equal(TerminalVtScanner.Find(chars.AsSpan(offset), mode, true), TerminalVtScanner.Find(chars.AsSpan(offset), mode));
                bytes[position] = (byte)random.Next(256);
                chars[position] = (char)random.Next(65536);
            }
        }
        var printable = Enumerable.Repeat(mode == TerminalVtMode.Csi ? ';' : 'x', 160).ToArray();
        Assert.Equal(printable.Length, TerminalVtScanner.Find(printable, mode));
        Assert.Equal(printable.Length, TerminalVtScanner.Find(Encoding.ASCII.GetBytes(printable), mode));
    }

    [Fact]
    public void RunsAndControlsRemainEquivalentAcrossChunkBoundaries()
    {
        var input = new string('a', 70) + "\r\n" + new string('b', 35) + "\u001b[38;2;120;170;240mXYZ\u001b[0m\u001b]2;title\u001b\\" + new string('c', 160) + "\u001b[?1049hALT\u001b[?1049l界e\u0301";
        var bytes = Encoding.UTF8.GetBytes(input);
        var whole = new TerminalBuffer(40, 8, 40);
        whole.Write(bytes);
        var scalar = new TerminalBuffer(40, 8, 40);
        scalar.WriteScalar(bytes);
        Assert.Equal(whole.GetText(), scalar.GetText());
        Assert.Equal(whole.Title, scalar.Title);
        for (var chunk = 1; chunk <= 65; chunk++)
        {
            var split = new TerminalBuffer(40, 8, 40);
            for (var offset = 0; offset < bytes.Length; offset += chunk) split.Write(bytes.AsSpan(offset, Math.Min(chunk, bytes.Length - offset)));
            Assert.Equal(whole.Title, split.Title);
            Assert.Equal(whole.GetText(), split.GetText());
            Assert.Equal((whole.CursorX, whole.CursorY), (split.CursorX, split.CursorY));
            for (var row = 0; row < whole.Rows; row++)
            for (var column = 0; column < whole.Columns; column++) Assert.Equal(whole.GetCell(column, row), split.GetCell(column, row));
        }
    }

    [Fact]
    public void LongOscApcAndCsiRunsKeepTheirCapsAndTerminators()
    {
        var buffer = new TerminalBuffer(80, 4);
        buffer.Write("\u001b]2;" + new string('x', 5000) + "\u001b\\ok");
        Assert.Equal(4096 - 2, buffer.Title.Length);
        Assert.Equal("ok", buffer.GetText(0, 0)[..2]);
        buffer.Write("\u001b_G" + new string('x', 20_000) + "\u001b\\done");
        Assert.Equal("done", buffer.GetText(0, 0).Substring(2, 4));
        buffer.Write("\u001b[" + new string('1', 300) + "mZ");
        Assert.Equal("Z", buffer.GetCell(6, 0).Text);
        var unicode = Encoding.UTF8.GetBytes("\u001b]2;中文 title 界\u001b\\");
        for (var index = 0; index < unicode.Length; index++) buffer.Write(unicode.AsSpan(index, 1));
        Assert.Equal("中文 title 界", buffer.Title);
    }
}
