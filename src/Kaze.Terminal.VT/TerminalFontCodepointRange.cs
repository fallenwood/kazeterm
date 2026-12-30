namespace Kaze.Terminal.VT;

using System.Globalization;

/// <summary>
/// Maps a Unicode codepoint range (Ghostty <c>font-codepoint-map</c> style, e.g. <c>U+4E00-U+9FFF</c> or <c>U+E000-U+F8FF</c>)
/// to a specific font family and optional metric scale factor.
/// </summary>
public sealed record TerminalFontCodepointRange(int Start, int End, string Family, float Scale = 1f)
{
    public bool Contains(int codepoint) => codepoint >= this.Start && codepoint <= this.End;

    public static bool TryParseRange(string spec, out int start, out int end)
    {
        start = end = 0;
        if (string.IsNullOrWhiteSpace(spec)) return false;
        var trimmed = spec.Trim();
        var dash = trimmed.IndexOf('-');
        if (dash < 0)
        {
            if (!TryParseCodepoint(trimmed, out start)) return false;
            end = start;
            return true;
        }
        if (!TryParseCodepoint(trimmed[..dash], out start) || !TryParseCodepoint(trimmed[(dash + 1)..], out end))
            return false;
        if (end < start) (start, end) = (end, start);
        return true;
    }

    private static bool TryParseCodepoint(string token, out int value)
    {
        value = 0;
        var t = token.Trim();
        if (t.StartsWith("U+", StringComparison.OrdinalIgnoreCase) || t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            t = t[2..];
        if (!int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed)) return false;
        if (parsed < 0 || parsed > 0x10FFFF) return false;
        value = parsed;
        return true;
    }
}
