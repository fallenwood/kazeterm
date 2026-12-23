namespace Kaze.Terminal.UI;

using Kaze.Terminal.VT;
using SkiaSharp;

public static class TerminalFontOptions
{
    private static readonly Lazy<SKTypeface> Bundled = new(() =>
    {
        using var stream = typeof(TerminalFontOptions).Assembly.GetManifestResourceStream("Kaze.Terminal.UI.Fonts.CascadiaCodeNF.ttf")
            ?? throw new InvalidOperationException("The bundled Cascadia Code NF font is missing.");
        return SKTypeface.FromStream(stream) ?? throw new InvalidOperationException("The bundled Cascadia Code NF font could not be loaded.");
    });

    public static bool IsBundled(string? family) => string.IsNullOrWhiteSpace(family) || family.Equals(TerminalConfiguration.DefaultFontFamily, StringComparison.OrdinalIgnoreCase) || family.Equals("CascadiaCodeNF", StringComparison.OrdinalIgnoreCase);

    public static SKTypeface? Match(string? family, SKFontStyle style)
    {
        if (string.IsNullOrWhiteSpace(family) || IsBundled(family))
        {
            return Bundled.Value;
        }
        if (family.Equals(TerminalIds.System, StringComparison.OrdinalIgnoreCase) || family.Equals(TerminalStrings.System, StringComparison.OrdinalIgnoreCase))
        {
            family = OperatingSystem.IsWindows() ? "Consolas" : OperatingSystem.IsMacOS() ? "Menlo" : "DejaVu Sans Mono";
        }
        return SKFontManager.Default.MatchFamily(family, style);
    }

    public static IReadOnlyList<string> Installed()
        => [TerminalIds.System, TerminalConfiguration.DefaultFontFamily, .. SKFontManager.Default.FontFamilies
            .Where(name => !string.IsNullOrWhiteSpace(name) && !name.Equals(TerminalIds.System, StringComparison.OrdinalIgnoreCase) && !name.Equals(TerminalStrings.System, StringComparison.OrdinalIgnoreCase) && !name.Equals(TerminalConfiguration.DefaultFontFamily, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)];

    public static IReadOnlyList<string> Filter(IEnumerable<string> fonts, string query)
    {
        var value = query.Trim();
        string Display(string font) => font == TerminalIds.System ? TerminalStrings.System : font;
        return fonts.Where(font => value.Length == 0 || Display(font).Contains(value, StringComparison.OrdinalIgnoreCase) || font.Contains(value, StringComparison.OrdinalIgnoreCase))
            .OrderBy(font => !Display(font).Equals(value, StringComparison.OrdinalIgnoreCase))
            .ThenBy(font => !Display(font).StartsWith(value, StringComparison.OrdinalIgnoreCase))
            .ThenBy(font => !font.Equals(TerminalIds.System, StringComparison.OrdinalIgnoreCase))
            .ThenBy(font => font, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string? ConfigurationValue(string value)
    {
        var name = value.Trim();
        return name.Length == 0 || name.Equals(TerminalIds.System, StringComparison.OrdinalIgnoreCase) || name.Equals(TerminalStrings.System, StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    public static string? TerminalConfigurationValue(string value)
    {
        var name = value.Trim();
        if (name.Length == 0) return TerminalConfiguration.DefaultFontFamily;
        return name.Equals(TerminalStrings.System, StringComparison.OrdinalIgnoreCase) ? TerminalIds.System : name;
    }

    public static int ScrollTo(int selected, int offset, int visible, int count)
    {
        if (count == 0 || visible <= 0) return 0;
        offset = Math.Clamp(offset, 0, Math.Max(0, count - visible));
        if (selected < 0) return offset;
        return selected < offset ? selected : selected >= offset + visible ? selected - visible + 1 : offset;
    }
}
