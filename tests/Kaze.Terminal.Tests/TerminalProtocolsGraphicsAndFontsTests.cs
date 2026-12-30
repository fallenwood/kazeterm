namespace Kaze.Terminal.Tests;

using System.Text;
using Kaze.Terminal;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using SkiaSharp;
using Xunit;

public sealed class TerminalProtocolsGraphicsAndFontsTests
{
    // ── Kitty Graphics Completeness ────────────────────────────────────

    [Fact]
    public void KittyGraphicsSupportsFileAndTempFileTransmissionMedia()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kazeterm-kitty-file-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var rawRgba = new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 0, 255 };
            var filePath = Path.Combine(dir, "img.rgba");
            File.WriteAllBytes(filePath, rawRgba);

            using var graphics = new TerminalGraphics(timerEnabled: false);
            var responses = new List<string>();
            graphics.Response += responses.Add;

            var b64Path = Convert.ToBase64String(Encoding.UTF8.GetBytes(filePath));
            graphics.Command($"a=T,f=32,s=2,v=2,t=f,i=7;{b64Path}", 0, 0);

            Assert.Contains(responses, r => r.Contains("i=7;OK"));
            var img = graphics.Image(7);
            Assert.NotNull(img);
            Assert.Equal(2, img!.Width);
            Assert.Equal(2, img.Height);
            Assert.True(File.Exists(filePath));

            // t=t (temp file) reads and removes the temporary file automatically
            var tempFile = Path.Combine(dir, "tty-graphics-protocol-tmp.rgba");
            File.WriteAllBytes(tempFile, rawRgba);
            var b64Temp = Convert.ToBase64String(Encoding.UTF8.GetBytes(tempFile));
            graphics.Command($"a=t,f=32,s=2,v=2,t=t,i=8;{b64Temp}", 0, 0);

            Assert.NotNull(graphics.Image(8));
            Assert.False(File.Exists(tempFile));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void KittyGraphicsSupportsRelativeParentPlacements()
    {
        using var graphics = new TerminalGraphics(timerEnabled: false);
        var pixel = Convert.ToBase64String(new byte[] { 255, 0, 0, 255 });
        graphics.Command($"a=T,f=32,s=1,v=1,i=10,p=1;{pixel}", 5, 3);
        graphics.Command($"a=t,f=32,s=1,v=1,i=11;{pixel}", 0, 0);
        graphics.Command("a=p,i=11,p=2,P=10,Q=1,H=4,V=-2", 0, 0);

        var child = Assert.Single(graphics.Placements, p => p.Id == 11);
        Assert.Equal(10, child.ParentImageId);
        Assert.Equal(1, child.ParentPlacementId);
        Assert.Equal((9, 1), graphics.ResolvePosition(child));
    }

    [Fact]
    public void KittyUnicodePlaceholdersDecodeAndRenderImageSlices()
    {
        var buffer = new TerminalBuffer(20, 6);
        // 2x2 image: top-left red, top-right green, bottom-left blue, bottom-right yellow
        var rgba = new byte[]
        {
            255, 0, 0, 255, 0, 255, 0, 255,
            0, 0, 255, 255, 255, 255, 0, 255
        };
        var b64 = Convert.ToBase64String(rgba);
        // Transmit and create a 2x2 virtual placement (U=1) for image ID 42 (0x00002A)
        buffer.Write($"\u001b_Ga=T,U=1,f=32,s=2,v=2,i=42,c=2,r=2;{b64}\u001b\\");
        var vp = buffer.Graphics.FindVirtualPlacement(42, 0);
        Assert.NotNull(vp);
        Assert.True(vp!.Virtual);

        // Emit U+10EEEE + diacritic row 0 / col 0 with fg RGB(0,0,42) and second implicit cell on same row
        var ph = char.ConvertFromUtf32(TerminalGraphicsPlaceholders.PlaceholderCodepoint);
        var d0 = char.ConvertFromUtf32(TerminalGraphicsPlaceholders.DiacriticAt(0));
        var d1 = char.ConvertFromUtf32(TerminalGraphicsPlaceholders.DiacriticAt(1));
        buffer.Write($"\u001b[38;2;0;0;42m{ph}{d0}{d0}{ph}\r\n{ph}{d1}{d0}{ph}{d1}{d1}\u001b[0m");

        var cell00 = buffer.GetCell(0, 0);
        Assert.True(TerminalGraphicsPlaceholders.TryParseCell(cell00.Text, cell00.Style, out var imgId, out var placeId, out var rowIdx, out var colIdx));
        Assert.Equal(42, imgId);
        Assert.Equal(0, placeId);
        Assert.Equal(0, rowIdx);
        Assert.Equal(0, colIdx);

        using var view = new TerminalView(16);
        using var bitmap = new SKBitmap(320, 160);
        using var canvas = new SKCanvas(bitmap);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Gray, SKColors.White);
        view.Draw(canvas, buffer, new SKRect(0, 0, 320, 160), palette, true, false);

        // Verify red pixel drawn in cell (0,0) and green pixel drawn in cell (1,0)
        var px0 = bitmap.GetPixel((int)(10 + view.CellWidth * 0.5f), (int)(6 + view.CellHeight * 0.5f));
        var px1 = bitmap.GetPixel((int)(10 + view.CellWidth * 1.5f), (int)(6 + view.CellHeight * 0.5f));
        Assert.True(px0.Red > 200 && px0.Green < 40);
        Assert.True(px1.Green > 200 && px1.Red < 40);
    }

    // ── VT Protocol Compatibility Details ──────────────────────────────

    [Fact]
    public void BufferSupportsDecfraDeceraDeccraAndRep()
    {
        var buffer = new TerminalBuffer(12, 5);
        // REP: 'A' followed by CSI 4 b -> "AAAAA"
        buffer.Write("A\u001b[4b");
        Assert.StartsWith("AAAAA", buffer.GetText());

        // DECFRA: fill rows 2..3, cols 3..5 with '#' (35)
        buffer.Write("\u001b[35;2;3;3;5$x");
        Assert.Equal("#", buffer.GetCell(2, 1).Text);
        Assert.Equal("#", buffer.GetCell(4, 2).Text);

        // DECCRA: copy rows 2..3, cols 3..5 to row 4, col 7
        buffer.Write("\u001b[2;3;3;5;1;4;7;1$v");
        Assert.Equal("#", buffer.GetCell(6, 3).Text);
        Assert.Equal("#", buffer.GetCell(8, 4).Text);

        // DECERA: erase rows 2..3, cols 3..5
        buffer.Write("\u001b[2;3;3;5$z");
        Assert.Equal(string.Empty, buffer.GetCell(2, 1).Text);
        Assert.Equal(string.Empty, buffer.GetCell(4, 2).Text);
    }

    [Fact]
    public void BufferRespondsToDecrqssAndExtendedXtgettcap()
    {
        var buffer = new TerminalBuffer(80, 24);
        var responses = new List<string>();
        buffer.Response += responses.Add;

        buffer.Write("\u001b[5 q"); // blinking bar cursor
        buffer.Write("\u001b[3;20r"); // DECSTBM
        buffer.Write("\u001b[1;38;2;10;20;30m"); // SGR bold + rgb fg

        buffer.Write("\u001bP$q q\u001b\\");
        buffer.Write("\u001bP$qr\u001b\\");
        buffer.Write("\u001bP$qm\u001b\\");
        buffer.Write("\u001bP+q4D73;736D6F6C;636F6C6F7273\u001b\\"); // Ms, smol, colors

        Assert.Contains("\u001bP1$r5 q\u001b\\", responses);
        Assert.Contains("\u001bP1$r3;20r\u001b\\", responses);
        Assert.Contains(responses, r => r.StartsWith("\u001bP1$r0;1;38;2;10;20;30m\u001b\\", StringComparison.Ordinal));
        Assert.Contains(responses, r => r.StartsWith("\u001bP1+r4D73=", StringComparison.Ordinal));
        Assert.Contains(responses, r => r.StartsWith("\u001bP1+r736D6F6C=", StringComparison.Ordinal));
        Assert.Contains(responses, r => r.StartsWith("\u001bP1+r636F6C6F7273=", StringComparison.Ordinal));
    }

    [Fact]
    public void VisualBellTriggersTemporaryFlashOverlay()
    {
        using var view = new TerminalView(16);
        Assert.False(view.IsVisualBellActive);
        view.TriggerVisualBell(200);
        Assert.True(view.IsVisualBellActive);

        var buffer = new TerminalBuffer(20, 4);
        using var bitmap = new SKBitmap(200, 100);
        using var canvas = new SKCanvas(bitmap);
        view.Draw(canvas, buffer, new SKRect(0, 0, 200, 100), new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Gray, SKColors.White), true, false);
        var px = bitmap.GetPixel(20, 20);
        Assert.True(px.Red > 10 && px.Green > 10 && px.Blue > 10);
    }

    // ── Font Fallback Chain, Codepoint Map & Metric Alignment ──────────

    [Fact]
    public void FontCodepointRangeParsesSingleAndRangeSpecs()
    {
        Assert.True(TerminalFontCodepointRange.TryParseRange("U+4E00-U+9FFF", out var s1, out var e1));
        Assert.Equal(0x4E00, s1);
        Assert.Equal(0x9FFF, e1);

        Assert.True(TerminalFontCodepointRange.TryParseRange("0xE000-0xF8FF", out var s2, out var e2));
        Assert.Equal(0xE000, s2);
        Assert.Equal(0xF8FF, e2);

        Assert.True(TerminalFontCodepointRange.TryParseRange("U+1F600", out var s3, out var e3));
        Assert.Equal(0x1F600, s3);
        Assert.Equal(0x1F600, e3);

        Assert.False(TerminalFontCodepointRange.TryParseRange("not-a-range", out _, out _));
    }

    [Fact]
    public void ConfigurationLoadsFontCodepointMapAndVisualBell()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kazeterm-font-cp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "kazeterm.toml");
            File.WriteAllText(path, """
                [font]
                fallback = ["Segoe UI Emoji", "Consolas"]

                [font.codepoint_map]
                "U+4E00-U+9FFF" = "Microsoft YaHei"
                "U+E000-U+F8FF" = { family = "Symbols Nerd Font", scale = 1.05 }

                [kaze]
                visual_bell = true
                visual_bell_duration_ms = 220
                """);

            var loaded = TerminalConfiguration.Load(path);
            Assert.Equal(["Segoe UI Emoji", "Consolas"], loaded.FallbackFontFamilies);
            Assert.Equal(2, loaded.FontCodepointMap.Count);
            Assert.Contains(loaded.FontCodepointMap, r => r.Start == 0x4E00 && r.End == 0x9FFF && r.Family == "Microsoft YaHei" && MathF.Abs(r.Scale - 1f) < 0.01f);
            Assert.Contains(loaded.FontCodepointMap, r => r.Start == 0xE000 && r.End == 0xF8FF && r.Family == "Symbols Nerd Font" && MathF.Abs(r.Scale - 1.05f) < 0.01f);
            Assert.True(loaded.VisualBell);
            Assert.Equal(220, loaded.VisualBellDurationMs);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TextShaperMetricScaleClampsToSafeRangeAndClassifiesEmojiAndNerdSymbols()
    {
        Assert.True(TerminalTextShaper.IsEmojiCodepoint(0x1F680)); // 🚀
        Assert.True(TerminalTextShaper.IsNerdFontSymbol(0xE0A0)); // Powerline / PUA
        Assert.False(TerminalTextShaper.IsEmojiCodepoint('A'));
        Assert.False(TerminalTextShaper.IsNerdFontSymbol('A'));

        using var font = new SKFont(SKTypeface.Default, 18f);
        var scale = TerminalTextShaper.ComputeMetricScale(font, SKTypeface.Default);
        Assert.InRange(scale, 0.72f, 1.15f);
    }

    [Fact]
    public void CrossPlatformTransparencyHandlesNullOrNonLinuxHandlesSafely()
    {
        var transparency = new NativeWindowTransparency();
        transparency.Apply(0, transparent: true, blur: true);
        transparency.ApplyLinuxX11(0, 0, transparent: true, blur: true);
        Assert.Equal((4, 0, 0x01000000u), NativeWindowTransparency.WindowsPolicy(transparent: true, blur: true, systemTransparency: true));
    }
}
