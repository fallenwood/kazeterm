namespace Kaze.Terminal.Tests;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using SkiaSharp;

public sealed class TerminalColorTests
{
    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void IndexedAndExplicitRgbColorsStayDistinctInCellsSnapshotsAndScrollback(TerminalScrollbackMode mode)
    {
        var buffer = new TerminalBuffer(12, 2, 8, mode);
        var snapshot = new TerminalBufferSnapshot();
        buffer.Write("\u001b[31mA\u001b[38;2;205;49;49mB\u001b[38;5;16mC\u001b[38;2;0;0;0mD\u001b[38;5;196mE");
        buffer.Write("\u001b[0m\r\nnext\r\nlast");
        buffer.ScrollTo(1);
        buffer.Capture(snapshot, 2);

        var red = TerminalColor.Ansi[1];
        Assert.Equal(red, new TerminalColor(205, 49, 49));
        Assert.Equal(red, buffer.GetCellAt(0, -1).Style.Foreground);
        Assert.Equal(red, buffer.GetCellAt(1, -1).Style.Foreground);
        Assert.Equal(1, buffer.GetCellAt(0, -1).Style.Foreground!.Value.PaletteIndex);
        Assert.Equal(-1, buffer.GetCellAt(1, -1).Style.Foreground!.Value.PaletteIndex);
        Assert.Equal(16, buffer.GetCellAt(2, -1).Style.Foreground!.Value.PaletteIndex);
        Assert.Equal(-1, buffer.GetCellAt(3, -1).Style.Foreground!.Value.PaletteIndex);
        Assert.Equal(196, buffer.GetCellAt(4, -1).Style.Foreground!.Value.PaletteIndex);
        Assert.Equal(1, snapshot.GetStyle(0, 0).Foreground!.Value.PaletteIndex);
        Assert.Equal(-1, snapshot.GetStyle(1, 0).Foreground!.Value.PaletteIndex);
        Assert.Equal(16, snapshot.GetStyle(2, 0).Foreground!.Value.PaletteIndex);
        Assert.Equal(-1, snapshot.GetStyle(3, 0).Foreground!.Value.PaletteIndex);
        Assert.Equal(196, snapshot.GetStyle(4, 0).Foreground!.Value.PaletteIndex);
        Assert.Equal(TerminalColor.FromIndex(196), snapshot.GetStyle(4, 0).Foreground);
    }

    [Fact]
    public void SgrSupportsBoldBrightColorsAndDoesNotBrightenExplicitRgbOrBackgrounds()
    {
        using var view = new TerminalView(24, TerminalConfiguration.DefaultFontFamily) { FontLigatures = false, MinimumContrast = 0f };
        var buffer = new TerminalBuffer(12, 4);
        buffer.Write("\u001b[31mA\u001b[1mB\u001b[22mC\u001b[0m\r\n");
        buffer.Write("\u001b[1;38;2;205;49;49mD\u001b[0m\r\n");
        buffer.Write("\u001b[1;38;5;1mE\u001b[0m\r\n");
        buffer.Write("\u001b[1;41m \u001b[48;2;205;49;49m \u001b[0m");
        var normal = new SKColor(20, 60, 100);
        var bright = new SKColor(240, 50, 60);
        var ansi = new SKColor[16];
        ansi[1] = normal;
        ansi[9] = bright;
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White, ansi);
        using var bitmap = new SKBitmap(240, 160);
        using var canvas = new SKCanvas(bitmap);
        view.Draw(canvas, buffer, new SKRect(0, 0, 240, 160), palette, false, false);

        AssertPixel(view, bitmap, 0, 0, normal);
        AssertPixel(view, bitmap, 1, 0, bright);
        AssertPixel(view, bitmap, 2, 0, normal);
        AssertPixel(view, bitmap, 0, 1, new SKColor(205, 49, 49));
        AssertPixel(view, bitmap, 0, 2, bright);
        Assert.Equal(normal, bitmap.GetPixel((int)(10 + view.CellWidth / 2), (int)(6 + view.CellHeight * 3.5f)));
        Assert.Equal(new SKColor(205, 49, 49), bitmap.GetPixel((int)(10 + view.CellWidth * 1.5f), (int)(6 + view.CellHeight * 3.5f)));
    }

    [Theory]
    [InlineData(TerminalThemeIds.Dark)]
    [InlineData(TerminalThemeIds.Kanagawa)]
    public void FastfetchStyleLabelsAndColorBlocksRenderWithTheThemePalette(string themeId)
    {
        using var view = new TerminalView(24, TerminalConfiguration.DefaultFontFamily) { FontLigatures = false, MinimumContrast = 45f };
        var buffer = new TerminalBuffer(30, 3);
        buffer.Write("\u001b[34m\u001b[1m/\u001b[m\u001b[33m\u001b[1m\u001b[1;3HOS\u001b[m: Windows\r\n");
        buffer.Write("\u001b[36m\u001b[1m\u001b[2;3HUSER\u001b[m@HOST\r\n");
        buffer.Write("\u001b[40m   \u001b[41m   \u001b[42m   \u001b[43m   \u001b[m");
        var theme = TerminalThemes.Find(themeId);
        var palette = new TerminalPalette(theme.Palette.Background, theme.Palette.Foreground, theme.Palette.Selection, theme.Palette.Accent, theme.Ansi.ToArray());
        using var bitmap = new SKBitmap(400, 120);
        using var canvas = new SKCanvas(bitmap);
        view.Draw(canvas, buffer, new SKRect(0, 0, 400, 120), palette, false, false);

        var logo = TerminalColorContrast.Enforce(theme.Ansi[12], theme.Palette.Background, 45f);
        var label = TerminalColorContrast.Enforce(theme.Ansi[11], theme.Palette.Background, 45f);
        var title = TerminalColorContrast.Enforce(theme.Ansi[14], theme.Palette.Background, 45f);
        if (themeId == TerminalThemeIds.Kanagawa)
        {
            Assert.Equal(theme.Ansi[12], logo);
            Assert.Equal(theme.Ansi[11], label);
            Assert.Equal(theme.Ansi[14], title);
        }
        AssertPixel(view, bitmap, 0, 0, logo);
        AssertPixel(view, bitmap, 2, 0, label);
        AssertPixel(view, bitmap, 2, 1, title);
        AssertPixel(view, bitmap, 6, 0, theme.Palette.Foreground);
        Assert.Equal(45f, view.MinimumContrast);
        for (var index = 0; index < 4; index++)
        {
            var x = (int)(10 + (index * 3 + 1.5f) * view.CellWidth);
            var y = (int)(6 + view.CellHeight * 2.5f);
            Assert.Equal(theme.Ansi[index], bitmap.GetPixel(x, y));
        }
    }

    [Fact]
    public void SharedContrastAndBoldSettingsLoadWithoutRewritingLegacyValues()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-colors-");
        try
        {
            var path = Path.Combine(directory.FullName, "kazeterm.toml");
            File.WriteAllText(path, "[colors]\nminimum_contrast = 45.0 # shared\nbold_as_bright = false\n[font]\nsize = 18\n");
            var config = TerminalConfiguration.Load(path);
            Assert.Equal(45f, config.MinimumContrast);
            Assert.False(config.BoldAsBright);
            config.FontSize = 19;
            config.Save(path);
            Assert.Contains("minimum_contrast = 45.0 # shared", File.ReadAllText(path));
            Assert.Contains("bold_as_bright = false", File.ReadAllText(path));
            Assert.Equal(45f, TerminalConfiguration.Load(path).MinimumContrast);
            Assert.False(TerminalConfiguration.Load(path).BoldAsBright);

            config.MinimumContrast = 60f;
            config.BoldAsBright = true;
            config.Save(path);
            var saved = File.ReadAllText(path);
            Assert.Contains("minimum_contrast = 60", saved);
            Assert.Contains("bold_as_bright = true", saved);
            Assert.Equal(60f, TerminalConfiguration.Load(path).MinimumContrast);
            Assert.True(TerminalConfiguration.Load(path).BoldAsBright);
            Assert.Equal(0f, TerminalConfiguration.NormalizeMinimumContrast(-1));
            Assert.Equal(0f, TerminalConfiguration.NormalizeMinimumContrast(0));
            Assert.Equal(1f, TerminalConfiguration.NormalizeMinimumContrast(1));
            Assert.Equal(21f, TerminalConfiguration.NormalizeMinimumContrast(21));
            Assert.Equal(106f, TerminalConfiguration.NormalizeMinimumContrast(300));
            Assert.Equal(45f, TerminalConfiguration.NormalizeMinimumContrast(float.NaN));
            Assert.Equal(45f, new TerminalConfiguration().MinimumContrast);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void DisablingBoldAsBrightRetainsTheNormalAnsiColorAndBoldFont()
    {
        using var view = new TerminalView(24, TerminalConfiguration.DefaultFontFamily) { FontLigatures = false, MinimumContrast = 0f };
        var config = new TerminalConfiguration { BoldAsBright = false, MinimumContrast = 0f };
        view.ApplyConfiguration(config);
        var buffer = new TerminalBuffer(4, 1);
        buffer.Write("\u001b[1;31mA\u001b[22mB\u001b[0;1mC");
        var ansi = TerminalColor.Ansi.Select(value => new SKColor(value.R, value.G, value.B)).ToArray();
        var foreground = new SKColor(180, 190, 200);
        var palette = new TerminalPalette(SKColors.Black, foreground, SKColors.Blue, SKColors.White, ansi);
        using var bitmap = new SKBitmap(100, 50);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new SKRect(0, 0, 100, 50);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        AssertPixel(view, bitmap, 0, 0, ansi[1]);
        AssertPixel(view, bitmap, 1, 0, ansi[1]);
        AssertPixel(view, bitmap, 2, 0, foreground);
        Assert.True((buffer.GetCell(0, 0).Style.Attributes & TerminalAttributes.Bold) != 0);

        view.BoldAsBright = true;
        view.Draw(canvas, buffer, bounds, palette, false, false);
        AssertPixel(view, bitmap, 0, 0, ansi[9]);
        AssertPixel(view, bitmap, 1, 0, ansi[1]);
        AssertPixel(view, bitmap, 2, 0, new SKColor(215, 225, 235));
    }

    [Fact]
    public void OscPaletteChangesRedrawExistingTextWithoutChangingExplicitRgb()
    {
        using var view = new TerminalView(24, TerminalConfiguration.DefaultFontFamily) { FontLigatures = false, MinimumContrast = 0f };
        var buffer = new TerminalBuffer(8, 2);
        buffer.Write("\u001b[31mA\u001b[38;2;205;49;49mB");
        var ansi = TerminalColor.Ansi.Select(value => new SKColor(value.R, value.G, value.B)).ToArray();
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White, ansi);
        var bounds = new SKRect(0, 0, 160, 80);
        using var bitmap = new SKBitmap(160, 80);
        using var canvas = new SKCanvas(bitmap);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        AssertPixel(view, bitmap, 0, 0, ansi[1]);
        AssertPixel(view, bitmap, 1, 0, ansi[1]);

        buffer.Write("\u001b]4;1;#10a0f0\u001b\\");
        view.Draw(canvas, buffer, bounds, palette, false, false);
        AssertPixel(view, bitmap, 0, 0, new SKColor(16, 160, 240));
        AssertPixel(view, bitmap, 1, 0, ansi[1]);

        buffer.Write("\u001b]104;1\u001b\\");
        view.Draw(canvas, buffer, bounds, palette, false, false);
        AssertPixel(view, bitmap, 0, 0, ansi[1]);
        AssertPixel(view, bitmap, 1, 0, ansi[1]);
    }

    [Fact]
    public void ApcaSkipsApplicationColorsAndDecorativeCharactersButAdjustsThemeColors()
    {
        using var view = new TerminalView(24, TerminalConfiguration.DefaultFontFamily) { FontLigatures = false, CustomBoxDrawing = true };
        var buffer = new TerminalBuffer(8, 1);
        buffer.Write("\u001b[31mA\u001b[38;2;20;20;20mB\u001b[38;5;16mC\u001b[31m█\u001b[0mD");
        var dim = new SKColor(20, 20, 20);
        var background = new SKColor(30, 30, 30);
        var ansi = new SKColor[16];
        ansi[1] = dim;
        var palette = new TerminalPalette(background, dim, SKColors.Blue, SKColors.White, ansi);
        using var bitmap = new SKBitmap(160, 50);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new SKRect(0, 0, 160, 50);
        view.Draw(canvas, buffer, bounds, palette, false, false);
        var adjusted = TerminalColorContrast.Enforce(dim, background, 45f);
        Assert.True(MathF.Abs(TerminalColorContrast.ApcaContrast(adjusted, background)) >= 45f);
        Assert.NotEqual(dim, adjusted);
        AssertPixel(view, bitmap, 0, 0, adjusted);
        AssertPixel(view, bitmap, 1, 0, dim);
        AssertPixel(view, bitmap, 2, 0, SKColors.Black);
        AssertPixel(view, bitmap, 3, 0, dim);
        AssertPixel(view, bitmap, 4, 0, adjusted);

        view.MinimumContrast = 0f;
        view.Draw(canvas, buffer, bounds, palette, false, false);
        AssertPixel(view, bitmap, 0, 0, dim);
        AssertPixel(view, bitmap, 4, 0, dim);
    }

    [Fact]
    public void ApcaUsesTheEffectiveForegroundForInverseText()
    {
        using var view = new TerminalView(24, TerminalConfiguration.DefaultFontFamily) { FontLigatures = false };
        var buffer = new TerminalBuffer(4, 1);
        buffer.Write("\u001b[48;2;20;20;20;7mA");
        var foreground = new SKColor(20, 20, 20);
        var palette = new TerminalPalette(new SKColor(40, 40, 40), new SKColor(30, 30, 30), SKColors.Blue, SKColors.White);
        using var bitmap = new SKBitmap(100, 50);
        using var canvas = new SKCanvas(bitmap);
        view.Draw(canvas, buffer, new SKRect(0, 0, 100, 50), palette, false, false);
        AssertPixel(view, bitmap, 0, 0, foreground);
    }

    [Fact]
    public async Task WindowsPowerShellConsoleColorsReachTheTerminalBuffer()
    {
        if (!OperatingSystem.IsWindows()) return;
        var shell = TerminalSession.DefaultShell();
        if (!Path.GetFileNameWithoutExtension(shell).Equals("pwsh", StringComparison.OrdinalIgnoreCase)) return;
        using var session = new TerminalSession(environment: new Dictionary<string, string> { ["TERM"] = "xterm-256color" });
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var output = new System.Text.StringBuilder();
        session.Output += data => { lock (output) output.Append(System.Text.Encoding.UTF8.GetString(data)); };
        session.Exited += _ => exited.TrySetResult();
        session.Start(shell, ["-NoLogo", "-NoProfile", "-Command", "$PSStyle.OutputRendering='ANSI'; $e=[char]27; [Console]::Write('BEGIN'); [Console]::Write($e+'[31mANSI'+$e+'[0m '); Write-Host -NoNewline -ForegroundColor Green 'HOST'; [Console]::Write(' END')"]);
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var text = session.Buffer.GetText(0, 0);
        var ansi = text.IndexOf("ANSI", StringComparison.Ordinal);
        var host = text.IndexOf("HOST", StringComparison.Ordinal);
        Assert.True(ansi >= 0, text);
        Assert.True(host >= 0, text);
        Assert.Equal(TerminalColor.Ansi[1], session.Buffer.GetCell(ansi, 0).Style.Foreground);
        var foreground = session.Buffer.GetCell(host, 0).Style.Foreground;
        Assert.True(foreground is not null, output.ToString().Replace("\u001b", "<ESC>"));
        Assert.True(foreground.Value.PaletteIndex is 2 or 10, foreground.ToString());
        Assert.Null(session.Buffer.GetCell(host + 4, 0).Style.Foreground);
    }

    private static void AssertPixel(TerminalView view, SKBitmap bitmap, int column, int row, SKColor color)
    {
        var left = (int)(10 + column * view.CellWidth);
        var top = (int)(6 + row * view.CellHeight);
        var right = (int)Math.Ceiling(10 + (column + 1) * view.CellWidth);
        var bottom = (int)Math.Ceiling(6 + (row + 1) * view.CellHeight);
        var found = false;
        for (var y = top; y < bottom && !found; y++)
        for (var x = left; x < right; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel != color) continue;
            found = true;
            break;
        }
        Assert.True(found, $"No pixel with color {color} in cell ({column}, {row}).");
    }
}
