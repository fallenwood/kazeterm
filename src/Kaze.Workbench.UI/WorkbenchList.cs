namespace Kaze.Workbench.UI;

using SkiaSharp;

public readonly record struct WorkbenchListRow(int Index, SKRect Bounds);

public readonly record struct WorkbenchListColors(SKColor Selected, SKColor Track, SKColor Thumb);

public sealed class WorkbenchList
{
    public int Selection { get; private set; }

    public int Scroll { get; private set; }

    public int VisibleCount(float height, float rowHeight) => Math.Max(1, (int)(height / rowHeight));

    public void Reset()
    {
        this.Selection = 0;
        this.Scroll = 0;
    }

    public void Move(int delta, int count, int visibleCount)
    {
        if (count <= 0)
        {
            this.Reset();
            return;
        }

        var target = delta == int.MaxValue ? count - 1 : delta == int.MinValue ? 0 : this.Selection + delta;
        this.Selection = Math.Clamp(target, 0, count - 1);
        this.Reveal(count, visibleCount);
    }

    public void Select(int index, int count)
    {
        this.Selection = Math.Clamp(index, 0, Math.Max(0, count - 1));
    }

    public void ScrollBy(int delta, int count, int visibleCount)
    {
        var maximum = Math.Max(0, count - Math.Max(1, visibleCount));
        this.Scroll = Math.Clamp(this.Scroll + delta, 0, maximum);
    }

    public void Reveal(int count, int visibleCount)
    {
        visibleCount = Math.Max(1, visibleCount);
        if (this.Selection < this.Scroll)
        {
            this.Scroll = this.Selection;
        }
        else if (this.Selection >= this.Scroll + visibleCount)
        {
            this.Scroll = this.Selection - visibleCount + 1;
        }

        this.Scroll = Math.Clamp(this.Scroll, 0, Math.Max(0, count - visibleCount));
    }

    public void Clamp(int count, int visibleCount)
    {
        this.Selection = Math.Clamp(this.Selection, 0, Math.Max(0, count - 1));
        this.Scroll = Math.Clamp(this.Scroll, 0, Math.Max(0, count - Math.Max(1, visibleCount)));
    }

    public IReadOnlyList<WorkbenchListRow> Rows(int count, SKRect bounds, float rowHeight, int visibleCount)
    {
        this.Clamp(count, visibleCount);
        var rows = new List<WorkbenchListRow>();
        for (var offset = 0; offset < Math.Min(visibleCount, count - this.Scroll); offset++)
        {
            var index = this.Scroll + offset;
            rows.Add(new(index, new SKRect(bounds.Left, bounds.Top + offset * rowHeight, bounds.Right, bounds.Top + (offset + 1) * rowHeight)));
        }

        return rows;
    }

    public void DrawScrollbar(SKCanvas canvas, SKRect bounds, int count, int visibleCount, WorkbenchListColors colors)
    {
        if (count <= visibleCount || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var thumbHeight = Math.Max(24, bounds.Height * visibleCount / count);
        var maximum = count - visibleCount;
        var thumbY = bounds.Top + (bounds.Height - thumbHeight) * this.Scroll / Math.Max(1, maximum);
        using var paint = new SKPaint { IsAntialias = true, Color = colors.Track };
        canvas.DrawRoundRect(bounds, 2.5f, 2.5f, paint);
        paint.Color = colors.Thumb;
        canvas.DrawRoundRect(new SKRect(bounds.Left, thumbY, bounds.Right, thumbY + thumbHeight), 2.5f, 2.5f, paint);
    }

    public static void DrawSelection(SKCanvas canvas, SKRect bounds, WorkbenchListColors colors)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = colors.Selected };
        canvas.DrawRoundRect(bounds, 6, 6, paint);
    }
}
