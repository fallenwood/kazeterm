namespace Kaze.Workbench.UI;

using SkiaSharp;

public readonly record struct WorkbenchPaneSplit(SKRect First, SKRect Second, SKRect Divider);

public static class WorkbenchPanes
{
    public static WorkbenchPaneSplit Split(SKRect bounds, bool vertical, float ratio, float gap)
    {
        ratio = Math.Clamp(ratio, 0, 1);
        var extent = vertical ? bounds.Width : bounds.Height;
        gap = Math.Clamp(gap / 2, 0, Math.Max(0, extent / 2));
        var boundary = vertical
            ? bounds.Left + Math.Clamp(extent * ratio, gap, extent - gap)
            : bounds.Top + Math.Clamp(extent * ratio, gap, extent - gap);
        return vertical
            ? new(
                new SKRect(bounds.Left, bounds.Top, boundary - gap, bounds.Bottom),
                new SKRect(boundary + gap, bounds.Top, bounds.Right, bounds.Bottom),
                new SKRect(boundary - gap, bounds.Top, boundary + gap, bounds.Bottom))
            : new(
                new SKRect(bounds.Left, bounds.Top, bounds.Right, boundary - gap),
                new SKRect(bounds.Left, boundary + gap, bounds.Right, bounds.Bottom),
                new SKRect(bounds.Left, boundary - gap, bounds.Right, boundary + gap));
    }
}
