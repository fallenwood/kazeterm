namespace Kaze.Workbench.UI;

using SkiaSharp;

public readonly record struct WorkbenchPanelTab(string Label, int Count = 0);

public sealed class WorkbenchPanel
{
    public int Tab { get; private set; }

    public void Activate(int tab, int count) => this.Tab = Math.Clamp(tab, 0, Math.Max(0, count - 1));

    public static float Draw(
        SKCanvas canvas, SKFont font, SKRect bounds, IReadOnlyList<WorkbenchPanelTab> tabs, int active,
        SKColor foreground, SKColor muted, SKColor accent, SKColor badge, Action<int, SKRect> register)
    {
        using var paint = new SKPaint { IsAntialias = true };
        var x = bounds.Left;
        for (var index = 0; index < tabs.Count; index++)
        {
            var tab = tabs[index];
            var textWidth = font.MeasureText(tab.Label);
            var width = Math.Max(70, textWidth + (tab.Count > 0 ? 42 : 24));
            if (x + width > bounds.Right)
            {
                break;
            }

            var rect = new SKRect(x, bounds.Top, x + width, bounds.Bottom);
            register(index, rect);
            if (index == active)
            {
                paint.Color = accent;
                canvas.DrawRect(x, bounds.Bottom - 2, width, 2, paint);
            }

            paint.Color = index == active ? foreground : muted;
            canvas.DrawText(tab.Label, x + 12, bounds.Top + 23, SKTextAlign.Left, font, paint);
            if (tab.Count > 0)
            {
                var label = tab.Count > 99 ? "99+" : tab.Count.ToString();
                paint.Color = badge;
                canvas.DrawText(label, x + width - font.MeasureText(label) - 8, bounds.Top + 23, SKTextAlign.Left, font, paint);
            }

            x += width;
        }

        return x;
    }
}
