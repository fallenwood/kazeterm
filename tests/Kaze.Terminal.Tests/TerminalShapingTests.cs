namespace Kaze.Terminal.Tests;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

public sealed class TerminalShapingTests
{
    [Fact]
    public void HarfBuzzShapesCombiningMarksAndTerminalRendersThem()
    {
        var typeface = TerminalFontOptions.Match(TerminalConfiguration.DefaultFontFamily, SKFontStyle.Normal)!;
        using var font = new SKFont(typeface, 15);
        using var shaper = new SKShaper(typeface);
        var plain = shaper.Shape("e", font);
        var combined = shaper.Shape("e\u0301", font);
        var direct = font.GetGlyphs("e\u0301");
        Assert.NotEmpty(plain.Codepoints);
        Assert.NotEmpty(combined.Codepoints);
        Assert.True(combined.Codepoints.Length != direct.Length || combined.Codepoints[0] != direct[0]);
        Assert.True(combined.Codepoints.Length > 1 || combined.Codepoints[0] != plain.Codepoints[0]);
        Assert.NotEqual(Render("e"), Render("e\u0301"));
    }

    [Fact]
    public void HarfBuzzFallbackAndStyledTextRenderWithoutLosingCells()
    {
        var typeface = TerminalFontOptions.Match(TerminalConfiguration.DefaultFontFamily, SKFontStyle.Normal)!;
        var fallback = SKFontManager.Default.MatchCharacter(typeface.FamilyName, typeface.FontStyle, [], 0x754c);
        if (fallback is not null) fallback.Dispose();
        var pixels = Render("\u001b[1m界\u001b[0mA");
        Assert.Contains(pixels, value => value != 0 && value != 255);
        var buffer = new TerminalBuffer(12, 2);
        buffer.Write("\u001b[1m界\u001b[0mA");
        Assert.Equal(2, buffer.GetCell(0, 0).Width);
        Assert.Equal("A", buffer.GetCell(2, 0).Text);
    }

    [Fact]
    public void AdjacentArabicCellsUseContextualFormsWhenAFontSupportsThem()
    {
        var primary = TerminalFontOptions.Match(TerminalConfiguration.DefaultFontFamily, SKFontStyle.Normal)!;
        var fallback = SKFontManager.Default.MatchCharacter(primary.FamilyName, primary.FontStyle, [], 0x628);
        if (fallback is null) return;
        using (fallback)
        using (var font = new SKFont(fallback, 15))
        using (var shaper = new SKShaper(fallback))
        {
            var isolated = shaper.Shape("ب", font).Codepoints;
            var joined = shaper.Shape("بب", font).Codepoints;
            if (joined.Length != 2 || isolated.Length == 0 || joined[0] == isolated[0] && joined[1] == isolated[0]) return;
            using var view = new TerminalView(15);
            var together = CellPixels(view, "بب", 1);
            var apart = CellPixels(view, "ب ب", 2);
            Assert.NotEqual(together, apart);
        }
    }

    private static SKColor[] CellPixels(TerminalView view, string text, int column)
    {
        var buffer = new TerminalBuffer(12, 2);
        buffer.Write(text);
        using var bitmap = new SKBitmap(160, 70);
        using var canvas = new SKCanvas(bitmap);
        view.Draw(canvas, buffer, new SKRect(0, 0, 160, 70), new(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White), false, false);
        var x = (int)(10 + column * view.CellWidth);
        var values = new List<SKColor>();
        for (var row = 6; row < 6 + view.CellHeight; row++)
        for (var offset = 0; offset < (int)view.CellWidth; offset++) values.Add(bitmap.GetPixel(x + offset, row));
        return values.ToArray();
    }

    private static byte[] Render(string text)
    {
        using var view = new TerminalView(15);
        var buffer = new TerminalBuffer(20, 2);
        buffer.Write(text);
        using var bitmap = new SKBitmap(240, 80);
        using var canvas = new SKCanvas(bitmap);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White);
        view.Draw(canvas, buffer, new SKRect(0, 0, 240, 80), palette, false, false);
        return bitmap.GetPixelSpan().ToArray();
    }
}
