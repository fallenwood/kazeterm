namespace Kaze.Terminal.UI;

using SkiaSharp;

/// <summary>
/// WCAG 2.1 relative luminance and contrast ratio enforcement (Ghostty minimum-contrast style).
/// Adjusts foreground lightness away from background when the measured contrast ratio is below target.
/// </summary>
internal static class TerminalColorContrast
{
    internal static float RelativeLuminance(SKColor color)
    {
        static float Linearize(byte channel)
        {
            var s = channel / 255f;
            return s <= 0.03928f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);
        }
        return 0.2126f * Linearize(color.Red) + 0.7152f * Linearize(color.Green) + 0.0722f * Linearize(color.Blue);
    }

    internal static float ContrastRatio(SKColor a, SKColor b)
    {
        var l1 = RelativeLuminance(a);
        var l2 = RelativeLuminance(b);
        return l1 > l2 ? (l1 + 0.05f) / (l2 + 0.05f) : (l2 + 0.05f) / (l1 + 0.05f);
    }

    internal static SKColor Enforce(SKColor foreground, SKColor background, float minimumContrast)
    {
        if (minimumContrast <= 1.01f) return foreground;
        if (ContrastRatio(foreground, background) >= minimumContrast) return foreground;

        var bgLum = RelativeLuminance(background);
        var whiteContrast = (1f + 0.05f) / (bgLum + 0.05f);
        var blackContrast = (bgLum + 0.05f) / 0.05f;
        var target = whiteContrast >= blackContrast ? SKColors.White : SKColors.Black;
        var alpha = foreground.Alpha;

        // Binary search blend factor t in [0, 1] towards white or black.
        var lo = 0f;
        var hi = 1f;
        var best = target.WithAlpha(alpha);
        for (var iter = 0; iter < 10; iter++)
        {
            var mid = (lo + hi) * 0.5f;
            var candidate = Lerp(foreground, target, mid, alpha);
            if (ContrastRatio(candidate, background) >= minimumContrast)
            {
                best = candidate;
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }
        return best;
    }

    private static SKColor Lerp(SKColor a, SKColor b, float t, byte alpha)
        => new(
            (byte)Math.Clamp(MathF.Round(a.Red + (b.Red - a.Red) * t), 0, 255),
            (byte)Math.Clamp(MathF.Round(a.Green + (b.Green - a.Green) * t), 0, 255),
            (byte)Math.Clamp(MathF.Round(a.Blue + (b.Blue - a.Blue) * t), 0, 255),
            alpha);
}
