namespace Kaze.Rendering;

using Silk.NET.WebGPU;

internal static class WgpuSurfaceColor
{
    internal static bool IsSrgb(TextureFormat format)
        => format is TextureFormat.Bgra8UnormSrgb or TextureFormat.Rgba8UnormSrgb;

    internal static TextureFormat SelectFormat(TextureFormat preferred, ReadOnlySpan<TextureFormat> formats)
    {
        if (!IsSrgb(preferred))
        {
            return preferred;
        }

        // Skia writes sRGB-encoded bytes; an sRGB surface would encode them a second time.
        var unorm = preferred == TextureFormat.Bgra8UnormSrgb ? TextureFormat.Bgra8Unorm : TextureFormat.Rgba8Unorm;
        foreach (var format in formats)
        {
            if (format == unorm)
            {
                return unorm;
            }
        }

        return preferred;
    }
}
