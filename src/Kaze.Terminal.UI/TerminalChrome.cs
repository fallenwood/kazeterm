namespace Kaze.Terminal.UI;

using Kaze.Terminal.VT;
using Kaze.UI.Framework.Icons;
using SkiaSharp;

public enum TerminalIcon
{
    None, Plus, Chevron, Panel, Settings, Search, Close, Pin, Shell, Terminal, ArrowLeft, ArrowRight,
    ArrowUp, ArrowDown, Copy, Paste, Folder, File, Pencil, SplitRight, SplitDown, Swap, Hide, Restore,
    Window, Minimize, Maximize, Check, Warning, Error, Bell, Spinner, Globe, Palette, Info, Key, ShowHidden, Font
}

public readonly record struct TerminalChromePalette(SKColor Background, SKColor Foreground, SKColor Muted, SKColor Chrome, SKColor Border, SKColor Hover, SKColor Active, SKColor Accent, SKColor Selection, SKColor Success, SKColor Warning, SKColor Error)
{
    public TerminalUiStyle Style { get; init; }
}

public readonly record struct TerminalButtonColors(SKColor Background, SKColor Border, SKColor Foreground);

public static class TerminalChrome
{
    public const float TitleHeight = 40;
    public const float TabHeight = 34;
    public const float ToolbarButton = 32;
    public const float ButtonHeight = 32;
    public const float ButtonGap = 8;
    public const float MenuRow = 30;
    public const float SidebarWidth = 200;
    public const float SettingsSidebarDefaultWidth = 240;
    public const float SettingsSearchTop = TitleHeight + 48;
    public const float SettingsSearchHeight = 32;
    public const float SettingsNavigationTop = SettingsSearchTop + SettingsSearchHeight + 28;
    public const float Radius = 6;

    public static TerminalChromePalette Palette(bool light = false, bool solarized = false)
        => TerminalThemes.Find(light ? TerminalThemeIds.Light : solarized ? TerminalThemeIds.Solarized : TerminalThemeIds.Dark).Palette;

    public static TerminalChromePalette StylePalette(TerminalChromePalette palette, TerminalUiStyle style, bool highContrast = false)
    {
        if (style == TerminalUiStyle.Default) return palette;
        if (highContrast || palette.Background == palette.Chrome && palette.Border == palette.Foreground) return palette with { Style = style };
        var dark = Luminance(palette.Background) < 0.4;
        var chrome = Mix(palette.Chrome, dark ? palette.Foreground : palette.Background, dark ? 0.035f : 0.3f);
        return palette with
        {
            Style = style, Chrome = chrome,
            Border = Mix(palette.Border, chrome, 0.35f),
            Hover = Mix(chrome, palette.Foreground, dark ? 0.10f : 0.065f),
            Active = Mix(chrome, palette.Foreground, dark ? 0.15f : 0.095f)
        };
    }

    public static TerminalChromePalette BackgroundOpacity(TerminalChromePalette palette, float opacity)
    {
        if (opacity >= 1) return palette;
        var alpha = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        static SKColor WithOpacity(SKColor color, byte alpha) => color.WithAlpha((byte)Math.Round(color.Alpha * alpha / 255f));
        return palette with
        {
            Background = WithOpacity(palette.Background, alpha), Chrome = WithOpacity(palette.Chrome, alpha),
            Border = WithOpacity(palette.Border, alpha), Hover = WithOpacity(palette.Hover, alpha),
            Active = WithOpacity(palette.Active, alpha), Selection = WithOpacity(palette.Selection, alpha)
        };
    }

    public static TerminalChromePalette PopupPalette(TerminalChromePalette palette)
        => palette with
        {
            Background = palette.Background.WithAlpha(255), Chrome = palette.Chrome.WithAlpha(255),
            Border = palette.Border.WithAlpha(255), Hover = palette.Hover.WithAlpha(255),
            Active = palette.Active.WithAlpha(255), Selection = palette.Selection.WithAlpha(255)
        };

    public static float StyleRadius(TerminalChromePalette palette, float radius)
        => palette.Style != TerminalUiStyle.WinUi3 || radius <= 0 ? radius : radius >= 5 ? 8 : radius >= 4 ? 6 : radius;

    public static void StyleIndicator(SKCanvas canvas, SKRect rect, SKColor color)
        => Surface(canvas, rect, color, Math.Min(2, Math.Min(rect.Width, rect.Height) / 2));

    public static float TabWidth(float titleWidth, float minimum = 60, float maximum = 200) => Math.Clamp(titleWidth + 56, minimum, maximum);

    public static int TabSidebarWidth(int windowWidth) => (int)Math.Clamp(windowWidth * 0.175f, 84, 224);

    public static float ClampTabSidebarWidth(float width, float windowWidth) => Math.Clamp(width, 84, Math.Max(84, windowWidth - 160));

    public static float SettingsSidebarWidth(float windowWidth, float? preferredWidth = null)
        => Math.Clamp(preferredWidth ?? (windowWidth < 650 ? 150 : SettingsSidebarDefaultWidth), 120, Math.Max(120, Math.Min(360, windowWidth - 240)));

    public static int VisibleTabs(int count, float available, float item, int active, int offset)
    {
        if (count == 0 || available <= 0 || item <= 0) return 0;
        var visible = Math.Max(1, (int)(available / item));
        offset = Math.Clamp(offset, 0, Math.Max(0, count - visible));
        if (active < 0 || active >= count) return offset;
        return active >= offset + visible ? active - visible + 1 : active < offset ? active : offset;
    }

    public static int VerticalTabOffset(IReadOnlyList<float> heights, float available, int active, int offset)
        => HorizontalTabOffset(heights, available, active, offset);

    public static int HorizontalTabOffset(IReadOnlyList<float> widths, float available, int active, int offset)
    {
        if (widths.Count == 0) return 0;
        var end = widths.Count - 1;
        var total = 0f;
        while (end >= 0 && total + widths[end] <= available) total += widths[end--];
        var maximum = Math.Max(0, end + 1);
        offset = Math.Clamp(offset, 0, maximum);
        if (active < 0 || active >= widths.Count) return offset;
        if (active < offset) return active;
        total = 0;
        for (var index = offset; index <= active; index++)
        {
            total += widths[index];
            while (offset < active && total > available) total -= widths[offset++];
        }
        return offset;
    }

    public static int VisibleRows(float available, float row, int minimum = 1) => Math.Max(minimum, (int)(available / row));

    public static SKRect Inset(SKRect rect, float x, float y) => new(rect.Left + x, rect.Top + y, rect.Right - x, rect.Bottom - y);

    public static void Surface(SKCanvas canvas, SKRect rect, SKColor color, float radius = Radius)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        if (radius <= 0) canvas.DrawRect(rect, paint);
        else canvas.DrawRoundRect(rect, radius, radius, paint);
    }

    public static void Line(SKCanvas canvas, float x, float y, float right, float bottom, SKColor color, float width = 1)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = color, StrokeWidth = width };
        canvas.DrawLine(x, y, right, bottom, paint);
    }

    public static void Outline(SKCanvas canvas, SKRect rect, SKColor color, float radius = Radius)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
        if (radius <= 0) canvas.DrawRect(rect, paint); else canvas.DrawRoundRect(rect, radius, radius, paint);
    }

    public static void InputText(SKCanvas canvas, SKRect rect, TerminalTextInput input, SKFont font, TerminalChromePalette palette, float rightInset = 7, float? baseline = null, bool caretWhenSelected = false)
    {
        var x = rect.Left + 7;
        var available = rect.Width - 7 - rightInset;
        var (start, visible) = input.Visible(value => font.MeasureText(value), available);
        if (input.HasSelection)
        {
            var left = Math.Clamp(input.SelectionStart - start, 0, visible.Length);
            var right = Math.Clamp(input.SelectionEnd - start, 0, visible.Length);
            Surface(canvas, new SKRect(x + font.MeasureText(visible[..left]), rect.Top + 4, x + font.MeasureText(visible[..right]), rect.Bottom - 4), palette.Selection, 2);
        }
        using var paint = new SKPaint { IsAntialias = true, Color = palette.Foreground };
        canvas.DrawText(visible, x, baseline ?? rect.MidY + font.Size / 3, SKTextAlign.Left, font, paint);
        if (!input.HasSelection || caretWhenSelected)
        {
            var caret = Math.Clamp(input.Caret - start, 0, visible.Length);
            var caretX = x + font.MeasureText(visible[..caret]);
            Line(canvas, caretX, rect.Top + 6, caretX, rect.Bottom - 6, SettingsFieldBorder(palette, focused: true));
        }
    }

    public static void Button(SKCanvas canvas, SKRect rect, TerminalButtonColors colors, float radius = Radius)
    {
        if (colors.Background.Alpha > 0) Surface(canvas, rect, colors.Background, radius);
        if (colors.Border.Alpha > 0) Outline(canvas, rect, colors.Border, radius);
    }

    public static float ButtonWidth(SKFont font, string label, float minimum = 70)
        => Math.Max(minimum, (float)Math.Ceiling(font.MeasureText(label)) + 24);

    public static void TextButton(SKCanvas canvas, SKRect rect, string label, SKFont font, TerminalChromePalette palette, bool primary = false, bool hovered = false, bool pressed = false, bool focused = false, bool subtle = false, SKColor? foreground = null, float radius = 5, float inset = 10)
    {
        var colors = subtle ? SubtleButtonColors(palette, hovered, pressed) : ButtonColors(palette, primary, hovered, pressed);
        radius = StyleRadius(palette, radius);
        Button(canvas, rect, colors, radius);
        if (palette.Style == TerminalUiStyle.WinUi3 && !subtle && !primary && colors.Background.Alpha > 0)
            Line(canvas, rect.Left + radius, rect.Bottom - 1, rect.Right - radius, rect.Bottom - 1, palette.Border);
        if (focused) Outline(canvas, Inset(rect, -2, -2), palette.Foreground, radius + 2);
        var available = rect.Width - inset * 2;
        if (available <= 0) return;
        var text = Ellipsis(font, label, available);
        canvas.Save();
        canvas.ClipRect(Inset(rect, inset, 0));
        using var paint = new SKPaint { IsAntialias = true, Color = foreground ?? colors.Foreground };
        canvas.DrawText(text, rect.MidX, rect.MidY + font.Size / 3, SKTextAlign.Center, font, paint);
        canvas.Restore();
    }

    public static TerminalButtonColors ButtonColors(TerminalChromePalette palette, bool primary = false, bool hovered = false, bool pressed = false)
    {
        if (primary)
        {
            var foreground = ButtonForeground(palette.Accent);
            var target = foreground == SKColors.White ? SKColors.Black : SKColors.White;
            var background = pressed ? Mix(palette.Accent, target, 0.16f) : hovered ? Mix(palette.Accent, target, 0.08f) : palette.Accent;
            return new(background, background, foreground);
        }

        var dark = Luminance(palette.Background) < 0.4;
        var surface = dark ? Mix(palette.Chrome, palette.Foreground, 0.065f) : Mix(palette.Chrome, palette.Background, 0.75f);
        if (hovered) surface = Mix(palette.Chrome, palette.Foreground, dark ? 0.13f : 0.05f);
        if (pressed) surface = Mix(palette.Chrome, palette.Foreground, dark ? 0.035f : 0.12f);
        var border = hovered || pressed ? Mix(palette.Border, palette.Foreground, 0.25f) : palette.Border;
        for (var index = 0; index < 4 && Contrast(surface, palette.Foreground) < 4.5; index++) surface = Mix(surface, palette.Background, 0.5f);
        var text = Contrast(surface, palette.Foreground) >= 4.5 ? palette.Foreground : ButtonForeground(surface);
        return new(surface, border, text);
    }

    public static TerminalButtonColors SubtleButtonColors(TerminalChromePalette palette, bool hovered = false, bool pressed = false)
    {
        if (!hovered && !pressed) return new(SKColors.Transparent, SKColors.Transparent, palette.Foreground);
        var colors = ButtonColors(palette, hovered: hovered, pressed: pressed);
        return new(colors.Background, SKColors.Transparent, colors.Foreground);
    }

    public static TerminalButtonColors DangerButtonColors(TerminalChromePalette palette, bool hovered = false, bool pressed = false)
    {
        if (!hovered && !pressed) return SubtleButtonColors(palette);
        var background = pressed ? Mix(palette.Error, SKColors.Black, 0.2f) : Mix(palette.Error, SKColors.Black, 0.08f);
        return new(background, background, ButtonForeground(background));
    }

    public static SKColor ButtonForeground(SKColor background)
        => Contrast(background, SKColors.White) >= 4.5 ? SKColors.White : SKColors.Black;

    public static float GroupHeaderWidth(SKFont font, string group, float maximum = 140)
        => Math.Clamp((float)Math.Ceiling(font.MeasureText(group)) + 16, 36, maximum);

    public static SKColor GroupLabelForeground(SKColor color) => ButtonForeground(color);

    public static SKColor GroupTint(TerminalChromePalette palette, SKColor color)
    {
        if (palette.Background == palette.Chrome && palette.Border == palette.Foreground) return palette.Chrome;
        var dark = Luminance(palette.Background) < 0.4;
        return Mix(palette.Chrome, color, dark ? 0.14f : 0.12f);
    }

    public static SKColor ControlForeground(TerminalChromePalette palette, SKColor surface, double minimum = 3)
    {
        if (Contrast(palette.Muted, surface) >= minimum) return palette.Muted;
        var color = palette.Foreground;
        if (Contrast(color, surface) >= minimum) return color;
        var target = ButtonForeground(surface);
        for (var index = 0; index < 4 && Contrast(color, surface) < minimum; index++) color = Mix(color, target, 0.25f);
        return color;
    }

    public static SKColor SettingsFieldBorder(TerminalChromePalette palette, bool focused = false, bool hovered = false)
    {
        if (focused) return Contrast(palette.Accent, palette.Chrome) >= 3 ? palette.Accent : ControlForeground(palette, palette.Chrome);
        if (hovered) return ControlForeground(palette, palette.Chrome);
        return Mix(palette.Border, palette.Muted, 0.2f);
    }

    public static double Contrast(SKColor first, SKColor second)
    {
        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(SKColor color)
    {
        static double Linear(byte value)
        {
            var channel = value / 255.0;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.Red) + 0.7152 * Linear(color.Green) + 0.0722 * Linear(color.Blue);
    }

    private static SKColor Mix(SKColor first, SKColor second, float amount)
        => new((byte)Math.Round(first.Red + (second.Red - first.Red) * amount),
            (byte)Math.Round(first.Green + (second.Green - first.Green) * amount),
            (byte)Math.Round(first.Blue + (second.Blue - first.Blue) * amount));

    public static string Ellipsis(SKFont font, string text, float available)
    {
        if (available <= 0 || text.Length == 0) return "";
        if (font.MeasureText(text) <= available) return text;
        while (text.Length > 1 && font.MeasureText(text + "…") > available) text = text[..^1];
        return text + "…";
    }

    public static void Icon(SKCanvas canvas, TerminalIcon icon, float x, float y, float size, SKColor color)
    {
        if (icon == TerminalIcon.None) return;
        var name = icon switch
        {
            TerminalIcon.Chevron => "chevron-down",
            TerminalIcon.Close => "x",
            TerminalIcon.Minimize => "minus",
            TerminalIcon.Maximize => "square",
            TerminalIcon.Restore => "copy",
            TerminalIcon.ShowHidden => "eye",
            TerminalIcon.Font => "file-text",
            TerminalIcon.Panel => "panel-left",
            TerminalIcon.Shell => "terminal",
            TerminalIcon.Terminal => "square-terminal",
            TerminalIcon.Paste => "clipboard-paste",
            TerminalIcon.SplitRight => "columns-2",
            TerminalIcon.SplitDown => "rows-2",
            TerminalIcon.Swap => "arrow-right-left",
            TerminalIcon.Hide => "eye-off",
            TerminalIcon.Window => "app-window",
            TerminalIcon.Warning => "triangle-alert",
            TerminalIcon.Error => "circle-x",
            TerminalIcon.Spinner => "loader-circle",
            TerminalIcon.Key => "key-round",
            _ => LucideIconSet.Name(icon.ToString())
        };
        LucideIconSet.Draw(canvas, name, x, y, size, color, Math.Max(1.2f, size / 11));
    }
}
