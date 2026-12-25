namespace Kaze.Terminal.Tests;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Icons;
using SkiaSharp;

public sealed class TerminalChromeTests
{
    [Fact]
    public void EveryTerminalIconRendersFromTheEmbeddedLucideAssets()
    {
        foreach (var icon in Enum.GetValues<TerminalIcon>())
        {
            using var bitmap = new SKBitmap(32, 32);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            TerminalChrome.Icon(canvas, icon, 4, 4, 24, SKColors.White);
            canvas.Flush();
            var pixels = Enumerable.Range(0, 32).SelectMany(y => Enumerable.Range(0, 32).Select(x => bitmap.GetPixel(x, y))).ToArray();
            if (icon == TerminalIcon.None) Assert.All(pixels, color => Assert.Equal(0, color.Alpha));
            else Assert.True(pixels.Any(color => color.Alpha > 0), icon + " did not render");
        }
    }

    [Fact]
    public void LucideFilesAreEmbeddedAndDrawnAtTheRequestedPositionAndSize()
    {
        Assert.Equal("arrow-right-left", LucideIconSet.Name("ArrowRightLeft"));
        Assert.Equal("rotate-ccw", LucideIconSet.Name("RotateCcw"));
        Assert.Equal("panel-left", LucideIconSet.Name("PanelLeft"));
        Assert.Equal("columns-2", LucideIconSet.Name("Columns2"));
        using var license = typeof(LucideIconSet).Assembly.GetManifestResourceStream("Kaze.UI.Framework.Icons.LICENSE");
        Assert.NotNull(license);
        using var reader = new StreamReader(license);
        Assert.Contains("Lucide Contributors", reader.ReadToEnd());

        using var bitmap = new SKBitmap(48, 48);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        LucideIconSet.Draw(canvas, "plus", 4, 6, 24, SKColors.Red);
        canvas.Flush();
        Assert.True(bitmap.GetPixel(16, 18).Alpha > 0);
        Assert.Equal(0, bitmap.GetPixel(40, 40).Alpha);

        canvas.Clear(SKColors.Transparent);
        LucideIconSet.Draw(canvas, "x", 4, 6, 24, SKColors.Blue);
        canvas.Flush();
        Assert.True(bitmap.GetPixel(10, 12).Alpha > 0);
        Assert.Equal(0, bitmap.GetPixel(4, 18).Alpha);
    }

    [Fact]
    public void TabWidthsFollowReferenceBounds()
    {
        Assert.Equal(66, TerminalChrome.TabWidth(10));
        Assert.Equal(156, TerminalChrome.TabWidth(100));
        Assert.Equal(200, TerminalChrome.TabWidth(400));
        Assert.Equal(60, TerminalChrome.TabWidth(0));
        Assert.Equal(120, TerminalChrome.TabWidth(10, 120, 200));
        Assert.Equal(200, TerminalChrome.TabWidth(400, 120, 200));
        Assert.Equal(84, TerminalChrome.TabSidebarWidth(400));
        Assert.Equal(175, TerminalChrome.TabSidebarWidth(1000));
        Assert.Equal(224, TerminalChrome.TabSidebarWidth(2000));
        Assert.Equal(84, TerminalChrome.ClampTabSidebarWidth(20, 1000));
        Assert.Equal(240, TerminalChrome.ClampTabSidebarWidth(500, 400));
        Assert.Equal(84, TerminalChrome.ClampTabSidebarWidth(200, 200));
    }

    [Fact]
    public void VerticalTabScrollKeepsActiveVisibleAndCanExploreOtherTabs()
    {
        Assert.Equal(0, TerminalChrome.VisibleTabs(0, 100, 38, 0, 0));
        Assert.Equal(0, TerminalChrome.VisibleTabs(3, 0, 38, 2, 0));
        Assert.Equal(0, TerminalChrome.VisibleTabs(3, 114, 38, 2, 0));
        Assert.Equal(3, TerminalChrome.VisibleTabs(8, 114, 38, 5, 0));
        Assert.Equal(2, TerminalChrome.VisibleTabs(8, 114, 38, 2, 4));
        Assert.Equal(4, TerminalChrome.VisibleTabs(8, 114, 38, -1, 4));
        Assert.Equal(5, TerminalChrome.VisibleTabs(8, 114, 38, -1, 99));
    }

    [Fact]
    public void HorizontalTabScrollUsesActualWidthsAndClampsAtTheEnd()
    {
        float[] widths = [100, 180, 80, 240, 80];
        Assert.Equal(0, TerminalChrome.HorizontalTabOffset(widths, 300, 0, 0));
        Assert.Equal(1, TerminalChrome.HorizontalTabOffset(widths, 300, 2, 0));
        Assert.Equal(3, TerminalChrome.HorizontalTabOffset(widths, 300, 3, 0));
        Assert.Equal(4, TerminalChrome.HorizontalTabOffset(widths, 300, 4, 0));
        Assert.Equal(2, TerminalChrome.HorizontalTabOffset(widths, 300, -1, 2));
        Assert.Equal(4, TerminalChrome.HorizontalTabOffset(widths, 300, -1, 99));
        Assert.Equal(3, TerminalChrome.HorizontalTabOffset(widths, 320, 4, 0));
        Assert.Equal(4, TerminalChrome.HorizontalTabOffset(widths, 20, 4, 0));
        Assert.Equal(0, TerminalChrome.HorizontalTabOffset([], 300, 1, 8));
    }

    [Fact]
    public void SettingsRowsAndDefaultTerminalAppearanceAreStable()
    {
        Assert.Equal(1, TerminalChrome.VisibleRows(0, 42));
        Assert.Equal(3, TerminalChrome.VisibleRows(130, 42));
        Assert.Equal(0, TerminalChrome.VisibleRows(0, 42, 0));
        var configuration = new TerminalConfiguration();
        Assert.Equal(18, configuration.FontSize);
        Assert.True(configuration.TabBarVisible);
        Assert.False(configuration.VerticalTabs);
        Assert.NotEqual(TerminalChrome.Palette().Chrome, TerminalChrome.Palette(true).Chrome);
        Assert.NotEqual(TerminalChrome.Palette().Chrome, TerminalChrome.Palette(false, true).Chrome);
    }

    [Fact]
    public void ButtonsKeepAccessibleForegroundsAndDistinctInteractionColorsAcrossThemes()
    {
        foreach (var theme in TerminalThemes.All)
        {
            var palette = theme.Palette;
            var normal = TerminalChrome.ButtonColors(palette);
            var hovered = TerminalChrome.ButtonColors(palette, hovered: true);
            var pressed = TerminalChrome.ButtonColors(palette, pressed: true);
            Assert.NotEqual(normal.Background, hovered.Background);
            Assert.NotEqual(hovered.Background, pressed.Background);
            Assert.True(TerminalChrome.Contrast(normal.Foreground, normal.Background) >= 4.5, theme.Id);
            Assert.True(TerminalChrome.Contrast(hovered.Foreground, hovered.Background) >= 4.5, theme.Id);
            Assert.True(TerminalChrome.Contrast(pressed.Foreground, pressed.Background) >= 4.5, theme.Id);

            var primary = TerminalChrome.ButtonColors(palette, primary: true);
            var primaryHover = TerminalChrome.ButtonColors(palette, primary: true, hovered: true);
            var primaryPressed = TerminalChrome.ButtonColors(palette, primary: true, pressed: true);
            Assert.NotEqual(primary.Background, primaryHover.Background);
            Assert.NotEqual(primaryHover.Background, primaryPressed.Background);
            Assert.Equal(primary.Foreground, primaryHover.Foreground);
            Assert.Equal(primary.Foreground, primaryPressed.Foreground);
            Assert.True(TerminalChrome.Contrast(primary.Foreground, primary.Background) >= 4.5, theme.Id);
            Assert.True(TerminalChrome.Contrast(primaryHover.Foreground, primaryHover.Background) >= 4.5, theme.Id);
            Assert.True(TerminalChrome.Contrast(primaryPressed.Foreground, primaryPressed.Background) >= 4.5, theme.Id);

            var subtle = TerminalChrome.SubtleButtonColors(palette);
            Assert.Equal(SKColors.Transparent, subtle.Background);
            Assert.Equal(hovered.Background, TerminalChrome.SubtleButtonColors(palette, hovered: true).Background);
            Assert.Equal(pressed.Background, TerminalChrome.SubtleButtonColors(palette, pressed: true).Background);
            var danger = TerminalChrome.DangerButtonColors(palette, hovered: true);
            var dangerPressed = TerminalChrome.DangerButtonColors(palette, pressed: true);
            Assert.NotEqual(danger.Background, dangerPressed.Background);
            Assert.True(TerminalChrome.Contrast(danger.Foreground, danger.Background) >= 4.5, theme.Id);
            Assert.True(TerminalChrome.Contrast(dangerPressed.Foreground, dangerPressed.Background) >= 4.5, theme.Id);
        }
    }

    [Fact]
    public void BrightCustomAccentsUseDarkButtonTextAndButtonFillsRender()
    {
        var dark = TerminalChrome.Palette();
        var bright = dark with { Accent = new SKColor(0x70, 0xD0, 0xFF) };
        var colors = TerminalChrome.ButtonColors(bright, primary: true);
        Assert.Equal(SKColors.Black, colors.Foreground);
        Assert.Equal(SKColors.White, TerminalChrome.ButtonColors(dark, primary: true).Foreground);

        using var bitmap = new SKBitmap(80, 40);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        TerminalChrome.Button(canvas, new SKRect(5, 5, 75, 35), colors);
        Assert.Equal(colors.Background, bitmap.GetPixel(40, 20));
        Assert.Equal(colors.Border, bitmap.GetPixel(40, 5));
        Assert.Equal(SKColors.Transparent.Alpha, bitmap.GetPixel(0, 0).Alpha);
    }

    [Fact]
    public void TextButtonsMeasureLabelsAndUseTheSameHeightAndSpacing()
    {
        using var font = new SKFont(SKTypeface.FromFamilyName("sans-serif"), 18);
        Assert.Equal(70, TerminalChrome.ButtonWidth(font, "OK"));
        Assert.Equal((float)Math.Ceiling(font.MeasureText("A longer button label")) + 24, TerminalChrome.ButtonWidth(font, "A longer button label"));
        Assert.Equal(110, TerminalChrome.ButtonWidth(font, "OK", 110));
        Assert.Equal(32, TerminalChrome.ButtonHeight);
        Assert.Equal(8, TerminalChrome.ButtonGap);
    }

    [Fact]
    public void TerminalFontCanChangeWithoutRecreatingTheViewport()
    {
        using var view = new TerminalView(18);
        view.SetFontFamily(OperatingSystem.IsWindows() ? "Consolas" : "monospace");
        view.SetFontSize(20);
        Assert.True(view.CellWidth > 0);
        Assert.Equal(29, view.CellHeight);
        view.SetFontFamily("System");
        Assert.True(view.CellWidth > 0);
    }

    [Fact]
    public void TerminalColoredCellsHaveNoGridLinesAtFractionalBoundaries()
    {
        using var view = new TerminalView(18);
        var buffer = new TerminalBuffer(8, 3);
        var color = new SKColor(20, 22, 27);
        buffer.Write("\u001b[48;2;20;22;27m" + new string(' ', buffer.Columns * buffer.Rows));
        using var bitmap = new SKBitmap(160, 120);
        using var canvas = new SKCanvas(bitmap);
        view.Draw(canvas, buffer, new SKRect(0, 0, 160, 120), new(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White), false, false);

        for (var y = 6; y < 6 + buffer.Rows * view.CellHeight; y++)
        for (var x = 10; x < (int)(10 + buffer.Columns * view.CellWidth); x++)
            Assert.True(color == bitmap.GetPixel(x, y), $"unexpected grid at ({x}, {y}): {bitmap.GetPixel(x, y)}");
    }

    [Fact]
    public void TerminalAdjacentCellColorsKeepCrispBoundariesAndWideCells()
    {
        using var view = new TerminalView(18);
        var buffer = new TerminalBuffer(8, 2);
        var first = new SKColor(20, 22, 27);
        var second = new SKColor(70, 80, 90);
        buffer.Write("\u001b[48;2;20;22;27m  \u001b[48;2;70;80;90m  ");
        buffer.Write("\u001b[2;1H\u001b[48;2;20;22;27m界\u001b[48;2;70;80;90m ");
        using var bitmap = new SKBitmap(160, 100);
        using var canvas = new SKCanvas(bitmap);
        view.Draw(canvas, buffer, new SKRect(0, 0, 160, 100), new(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White), false, false);

        var boundary = (int)MathF.Round(10 + 2 * view.CellWidth);
        for (var y = 6; y < 6 + (int)view.CellHeight; y++)
        {
            Assert.Equal(first, bitmap.GetPixel(boundary - 1, y));
            Assert.Equal(second, bitmap.GetPixel(boundary, y));
        }
        Assert.Equal(first, bitmap.GetPixel((int)(10 + 1.5f * view.CellWidth), 6 + (int)view.CellHeight + 1));
    }

    [Fact]
    public void KittyImageFromPowerShellSampleRendersAllFourColors()
    {
        using var view = new TerminalView(18);
        var buffer = new TerminalBuffer(80, 24);
        var data = Convert.ToBase64String([255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 0, 255]);
        buffer.Write("\u001b_Ga=T,f=32,s=2,v=2,c=20,r=10,i=42,q=2;" + data + "\u001b\\");
        using var bitmap = new SKBitmap(400, 300);
        using var canvas = new SKCanvas(bitmap);

        view.Draw(canvas, buffer, new SKRect(0, 0, 400, 300), new(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White), true, false);

        Assert.Single(buffer.Graphics.Placements);
        Assert.Equal((20, 10), (buffer.CursorX, buffer.CursorY));
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 0, 255 }, buffer.Graphics.Image(42)!.Pixels);
        var x = 10 + (int)(5 * view.CellWidth);
        var y = 6 + (int)(2.5f * view.CellHeight);
        AssertColor(SKColors.Red, bitmap.GetPixel(x, y));
        AssertColor(SKColors.Lime, bitmap.GetPixel(x + (int)(10 * view.CellWidth), y));
        AssertColor(SKColors.Blue, bitmap.GetPixel(x, y + (int)(5 * view.CellHeight)));
        AssertColor(SKColors.Yellow, bitmap.GetPixel(x + (int)(10 * view.CellWidth), y + (int)(5 * view.CellHeight)));

        static void AssertColor(SKColor expected, SKColor actual)
        {
            Assert.Equal(255, actual.Alpha);
            Assert.True(Math.Abs(expected.Red - actual.Red) <= 8 && Math.Abs(expected.Green - actual.Green) <= 8 && Math.Abs(expected.Blue - actual.Blue) <= 8, $"Expected {expected}, got {actual}");
        }
    }

    [Fact]
    public void KittyImageLeavesTheNextPromptVisibleWithoutCursorSuppression()
    {
        using var view = new TerminalView(18);
        var buffer = new TerminalBuffer(80, 24);
        var data = Convert.ToBase64String([255, 0, 0, 255]);
        buffer.Write("command\r\n");
        buffer.Write("\u001b_Ga=T,f=32,s=1,v=1,c=8,r=3,i=42,q=2;" + data + "\u001b\\");
        buffer.Write("\r\nPS>");
        using var bitmap = new SKBitmap(400, 300);
        using var canvas = new SKCanvas(bitmap);

        view.Draw(canvas, buffer, new SKRect(0, 0, 400, 300), new(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White), false, false);

        var placement = Assert.Single(buffer.Graphics.Placements);
        Assert.Equal(1, placement.Row);
        Assert.Equal(5, buffer.CursorY);
        Assert.StartsWith("PS>", buffer.GetText(5, 5));
        var visible = false;
        for (var x = 10; x < 10 + (int)view.CellWidth && !visible; x++)
        for (var y = 6 + (int)(5 * view.CellHeight); y < 6 + (int)(6 * view.CellHeight) && !visible; y++)
        {
            var pixel = bitmap.GetPixel(x, y);
            visible = pixel.Red > 200 && pixel.Green > 200 && pixel.Blue > 200;
        }
        Assert.True(visible, "The prompt foreground was covered by the image");
    }

    [Fact]
    public void KittyRepeatedAnonymousImagesRemainVisible()
    {
        using var view = new TerminalView(18);
        var buffer = new TerminalBuffer(80, 24);
        var data = Convert.ToBase64String([255, 0, 0, 255]);
        var command = "\u001b_Ga=T,f=32,s=1,v=1,c=8,r=3,q=2;" + data + "\u001b\\";
        buffer.Write(command + "\r\n" + command);
        using var bitmap = new SKBitmap(400, 300);
        using var canvas = new SKCanvas(bitmap);

        view.Draw(canvas, buffer, new SKRect(0, 0, 400, 300), new(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White), false, false);

        Assert.Equal(2, buffer.Graphics.Placements.Count);
        var x = 10 + (int)(4 * view.CellWidth);
        Assert.Equal(SKColors.Red, bitmap.GetPixel(x, 6 + (int)(1.5f * view.CellHeight)));
        Assert.Equal(SKColors.Red, bitmap.GetPixel(x, 6 + (int)(5.5f * view.CellHeight)));
    }

    [Fact]
    public void BundledTerminalFontIsDefaultAndAvailableWithoutInstallation()
    {
        var typeface = TerminalFontOptions.Match(null, SKFontStyle.Normal);
        Assert.NotNull(typeface);
        Assert.Equal(TerminalConfiguration.DefaultFontFamily, typeface.FamilyName);
        Assert.Same(typeface, TerminalFontOptions.Match("cascadia code nf", SKFontStyle.Bold));
        Assert.Same(typeface, TerminalFontOptions.Match("CascadiaCodeNF", SKFontStyle.Normal));
        Assert.Contains(TerminalConfiguration.DefaultFontFamily, TerminalFontOptions.Installed());
        using var glyphs = new SKFont(typeface, 18);
        Assert.NotEqual(0, glyphs.GetGlyph(0xE0B0));
        using var defaultView = new TerminalView(18);
        using var explicitView = new TerminalView(18, TerminalConfiguration.DefaultFontFamily);
        Assert.Equal(explicitView.CellWidth, defaultView.CellWidth);
        defaultView.SetFontFamily(TerminalIds.System);
        Assert.True(defaultView.CellWidth > 0);
        defaultView.SetFontFamily(null);
        Assert.Equal(explicitView.CellWidth, defaultView.CellWidth);
        Assert.Equal(TerminalConfiguration.DefaultFontFamily, TerminalFontOptions.TerminalConfigurationValue(" "));
        Assert.Equal(TerminalIds.System, TerminalFontOptions.TerminalConfigurationValue("System"));
        using var license = typeof(TerminalFontOptions).Assembly.GetManifestResourceStream("Kaze.Terminal.UI.Fonts.LICENSE");
        Assert.NotNull(license);
        using var reader = new StreamReader(license);
        Assert.Contains("SIL OPEN FONT LICENSE", reader.ReadToEnd());
    }

    [Fact]
    public void FontOptionsFilterInstalledNamesAndAllowCustomValues()
    {
        string[] fonts = ["System", "Consolas", "Cascadia Code", "Cascadia Mono", "Noto Sans Mono"];
        Assert.Equal(new[] { "System", "Cascadia Code", "Cascadia Mono", "Consolas", "Noto Sans Mono" }, TerminalFontOptions.Filter(fonts, ""));
        Assert.Equal(new[] { "Consolas" }, TerminalFontOptions.Filter(fonts, " con "));
        Assert.Equal(new[] { "Cascadia Code", "Cascadia Mono" }, TerminalFontOptions.Filter(fonts, "casc"));
        Assert.Empty(TerminalFontOptions.Filter(fonts, "ls"));
        Assert.Null(TerminalFontOptions.ConfigurationValue(" system "));
        Assert.Null(TerminalFontOptions.ConfigurationValue(" "));
        Assert.Equal("Custom Mono", TerminalFontOptions.ConfigurationValue(" Custom Mono "));
        Assert.Equal(0, TerminalFontOptions.ScrollTo(0, 5, 8, 20));
        Assert.Equal(12, TerminalFontOptions.ScrollTo(19, 0, 8, 20));
        Assert.Equal(12, TerminalFontOptions.ScrollTo(-1, 99, 8, 20));
    }

    [Fact]
    public void FontInputReplacesTheSelectionAndSupportsEditingAndPasting()
    {
        var input = new TerminalTextInput("System", true);
        Assert.True(input.HasSelection);
        input.Insert("Con");
        Assert.Equal("Con", input.Value);
        Assert.False(input.HasSelection);
        input.Insert("solas");
        Assert.Equal("Consolas", input.Value);
        input.Home();
        input.Move(true, true);
        input.Delete();
        Assert.Equal("onsolas", input.Value);
        input.End();
        input.Backspace();
        Assert.Equal("onsola", input.Value);
        input.SelectAll();
        input.Insert("Custom Mono");
        Assert.Equal("Custom Mono", input.Value);
        input.Home();
        input.Backspace();
        Assert.Equal("Custom Mono", input.Value);
        input.End();
        input.Delete();
        Assert.Equal("Custom Mono", input.Value);
        input.SetCaretAt(3, value => value.Length, 20);
        Assert.Equal(3, input.Caret);
        input.Insert("X");
        Assert.Equal("CusXtom Mono", input.Value);
        Assert.Equal((0, "CusXtom Mono"), input.Visible(value => value.Length, 20));
        input.SetCaret(6);
        Assert.Equal((4, "tom M"), input.Visible(value => value.Length, 5));
    }

    [Fact]
    public void TextInputSupportsMouseDraggingAndWordSelectionWithoutSplittingSurrogates()
    {
        var input = new TerminalTextInput("Alpha beta");
        input.SetCaretAt(2, value => value.Length, 20);
        input.SetCaretAt(7, value => value.Length, 20, true);
        Assert.Equal((2, 7), (input.SelectionStart, input.SelectionEnd));
        input.SetCaretAt(8, value => value.Length, 20);
        input.SelectWord();
        Assert.Equal((6, 10), (input.SelectionStart, input.SelectionEnd));
        input = new TerminalTextInput("A\U0001F600B");
        input.SetCaretAt(2, value => value.Length, 20);
        Assert.Equal(1, input.Caret);
        input.Move(true);
        Assert.Equal(3, input.Caret);
        input.SelectWord();
        Assert.Equal((0, 4), (input.SelectionStart, input.SelectionEnd));
    }
}
