namespace Kaze;

using System.Globalization;
using Silk.NET.GLFW;

internal static class LinuxDisplayScale
{
    public static float LayoutScale(
        int windowWidth,
        int windowHeight,
        int framebufferWidth,
        int framebufferHeight,
        float configuredScale = 0)
    {
        var overrideScale = ReadOverride(KazeEnvironment.UiScale());
        if (overrideScale is { } value)
        {
            return Math.Clamp(value, 0.75f, 3f);
        }

        if (float.IsFinite(configuredScale) && configuredScale > 0)
        {
            return Math.Clamp(configuredScale, 0.75f, 3f);
        }

        if (!OperatingSystem.IsLinux() || windowWidth <= 0 || windowHeight <= 0)
        {
            return 1;
        }

        var framebufferScale = MathF.Min(
            framebufferWidth / (float)Math.Max(1, windowWidth),
            framebufferHeight / (float)Math.Max(1, windowHeight));
        var displayScale = MathF.Max(GetMonitorScale(), EnvironmentScale());
        return CalculateLayoutScale(displayScale, framebufferScale);
    }

    public static float CalculateLayoutScale(float displayScale, float framebufferScale)
    {
        displayScale = float.IsFinite(displayScale) && displayScale > 0 ? displayScale : 1;
        framebufferScale = float.IsFinite(framebufferScale) && framebufferScale > 0 ? framebufferScale : 1;
        return Math.Clamp(displayScale / framebufferScale, 0.5f, 4f);
    }

    public static float? ParseScale(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale)
            && float.IsFinite(scale)
            && scale > 0)
        {
            return scale;
        }

        return null;
    }

    internal static float EnvironmentScale()
    {
        var scale = ParseScale(Environment.GetEnvironmentVariable("GDK_SCALE")) ?? 1;
        scale *= ParseScale(Environment.GetEnvironmentVariable("GDK_DPI_SCALE")) ?? 1;
        scale = MathF.Max(scale, ParseScale(Environment.GetEnvironmentVariable("QT_SCALE_FACTOR")) ?? 1);
        var dpi = ParseScale(Environment.GetEnvironmentVariable("QT_FONT_DPI"));
        if (dpi is { } value)
        {
            scale = MathF.Max(scale, value / 96);
        }

        return scale;
    }

    private static float? ReadOverride(string? value) => ParseScale(value);

    private static unsafe float GetMonitorScale()
    {
        try
        {
            var monitor = Glfw.GetApi().GetPrimaryMonitor();
            if (monitor is null)
            {
                return 1;
            }

            var scaleX = 1f;
            var scaleY = 1f;
            Glfw.GetApi().GetMonitorContentScale(monitor, out scaleX, out scaleY);
            return MathF.Max(scaleX, scaleY);
        }
        catch (Exception)
        {
            return 1;
        }
    }
}
