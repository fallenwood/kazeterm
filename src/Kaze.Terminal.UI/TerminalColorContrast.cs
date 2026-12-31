namespace Kaze.Terminal.UI;

using SkiaSharp;

/// <summary>APCA perceptual contrast for terminal text, with WCAG luminance retained for the cursor.</summary>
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

    // APCA 0.0.98G-4g (W3-compatible): https://github.com/Myndex/apca-w3
    internal static float ApcaContrast(SKColor foreground, SKColor background)
    {
        var text = ApcaLuminance(foreground);
        var bg = ApcaLuminance(background);
        if (MathF.Abs(bg - text) < 0.0005f)
        {
            return 0f;
        }

        if (bg > text)
        {
            var contrast = (MathF.Pow(bg, 0.56f) - MathF.Pow(text, 0.57f)) * 1.14f;
            return contrast < 0.1f ? 0f : (contrast - 0.027f) * 100f;
        }
        else
        {
            var contrast = (MathF.Pow(bg, 0.65f) - MathF.Pow(text, 0.62f)) * 1.14f;
            return contrast > -0.1f ? 0f : (contrast + 0.027f) * 100f;
        }
    }

    internal static SKColor Enforce(SKColor foreground, SKColor background, float minimumContrast)
    {
        if (minimumContrast <= 0f || MathF.Abs(ApcaContrast(foreground, background)) >= minimumContrast)
        {
            return foreground;
        }

        var color = Hsl.From(foreground);
        var darker = ApcaLuminance(background) > 0.5f;
        var adjusted = AdjustLightness(color, background, minimumContrast, darker, foreground.Alpha);
        if (MathF.Abs(ApcaContrast(adjusted, background)) >= minimumContrast)
        {
            return adjusted;
        }

        // Reduce saturation only if changing lightness alone could not reach the target.
        ReadOnlySpan<float> saturationSteps = [0.8f, 0.6f, 0.4f, 0.2f, 0f];
        foreach (var factor in saturationSteps)
        {
            adjusted = AdjustLightness(color with { Saturation = color.Saturation * factor }, background, minimumContrast, darker, foreground.Alpha);
            if (MathF.Abs(ApcaContrast(adjusted, background)) >= minimumContrast)
            {
                return adjusted;
            }
        }

        var black = SKColors.Black.WithAlpha(foreground.Alpha);
        var white = SKColors.White.WithAlpha(foreground.Alpha);
        return MathF.Abs(ApcaContrast(white, background)) > MathF.Abs(ApcaContrast(black, background)) ? white : black;
    }

    internal static bool IsDecorative(int codepoint) => codepoint is
        (>= 0x2500 and <= 0x257F) or (>= 0x2580 and <= 0x259F) or (>= 0x25A0 and <= 0x25FF) or
        (>= 0x1FB00 and <= 0x1FB3B) or (>= 0xE0B0 and <= 0xE0B7) or (>= 0xE0B8 and <= 0xE0BF) or
        (>= 0xE0C0 and <= 0xE0CA) or (>= 0xE0CC and <= 0xE0D1) or (>= 0xE0D2 and <= 0xE0D7);

    private static float ApcaLuminance(SKColor color)
    {
        static float Linear(byte channel) => MathF.Pow(channel / 255f, 2.4f);
        static float Clamp(float luminance) => luminance > 0.022f ? luminance : luminance + MathF.Pow(0.022f - luminance, 1.414f);

        var luminance = 0.2126729f * Linear(color.Red) + 0.7151522f * Linear(color.Green) + 0.0721750f * Linear(color.Blue);
        return Clamp(luminance);
    }

    private static SKColor AdjustLightness(Hsl color, SKColor background, float minimumContrast, bool darker, byte alpha)
    {
        var low = darker ? 0f : color.Lightness;
        var high = darker ? color.Lightness : 1f;
        var best = color.ToColor(alpha);
        for (var iteration = 0; iteration < 20; iteration++)
        {
            var lightness = (low + high) * 0.5f;
            var candidate = (color with { Lightness = lightness }).ToColor(alpha);
            var contrast = MathF.Abs(ApcaContrast(candidate, background));
            if (contrast >= minimumContrast)
            {
                best = candidate;
                if (darker) { low = lightness; } else { high = lightness; }
                if (contrast - minimumContrast < 1f)
                {
                    break;
                }
            }
            else if (darker) { high = lightness; }
            else { low = lightness; }
        }
        return best;
    }

    private readonly record struct Hsl(float Hue, float Saturation, float Lightness)
    {
        internal static Hsl From(SKColor color)
        {
            var red = color.Red / 255f;
            var green = color.Green / 255f;
            var blue = color.Blue / 255f;
            var max = MathF.Max(red, MathF.Max(green, blue));
            var min = MathF.Min(red, MathF.Min(green, blue));
            var delta = max - min;
            var lightness = (max + min) * 0.5f;
            if (delta == 0f)
            {
                return new(0f, 0f, lightness);
            }

            var saturation = delta / (1f - MathF.Abs(2f * lightness - 1f));
            var hue = max == red ? (green - blue) / delta + (green < blue ? 6f : 0f)
                : max == green ? (blue - red) / delta + 2f : (red - green) / delta + 4f;
            return new(hue / 6f, saturation, lightness);
        }

        internal SKColor ToColor(byte alpha)
        {
            static byte Channel(float hue, float saturation, float lightness, float offset)
            {
                var k = (offset + hue * 12f) % 12f;
                var a = saturation * MathF.Min(lightness, 1f - lightness);
                var value = lightness - a * MathF.Max(-1f, MathF.Min(k - 3f, MathF.Min(9f - k, 1f)));
                return (byte)Math.Clamp(MathF.Round(value * 255f), 0f, 255f);
            }
            return new(Channel(this.Hue, this.Saturation, this.Lightness, 0f), Channel(this.Hue, this.Saturation, this.Lightness, 8f), Channel(this.Hue, this.Saturation, this.Lightness, 4f), alpha);
        }
    }
}
