namespace Kaze.Terminal.UI;

using System.Runtime.CompilerServices;
using Kaze.Terminal.VT;
using SkiaSharp;

public readonly record struct TerminalScrollBarGeometry(SKRect Track, SKRect Thumb, int History, int Rows, int Offset, bool Minimap)
{
    private static readonly ConditionalWeakTable<TerminalBuffer, MinimapCache> MinimapCaches = new();

    private sealed class MinimapCache
    {
        public int Version = int.MinValue;
        public int Columns;
        public int[] Ends = [];
    }
    public static float Width(float available, bool minimap) => available >= 120 && minimap ? 70 : available >= 36 ? 12 : 0;

    public static SKRect Content(SKRect rect, bool minimap)
        => new(rect.Left, rect.Top, rect.Right - Width(rect.Width, minimap), rect.Bottom);

    public static TerminalScrollBarGeometry Measure(TerminalBuffer buffer, SKRect rect, bool minimap)
    {
        var width = Width(rect.Width, minimap);
        var track = width > 0 && rect.Height > 0 ? new SKRect(rect.Right - width, rect.Top, rect.Right, rect.Bottom) : default;
        return MeasureTrack(buffer, track, width == 70);
    }

    private static TerminalScrollBarGeometry MeasureTrack(TerminalBuffer buffer, SKRect track, bool minimap)
    {
        if (track.Width <= 0 || track.Height <= 0) return default;
        var history = buffer.ScrollbackCount;
        var rows = buffer.Rows;
        var offset = buffer.ScrollOffset;
        var available = Math.Max(0, track.Height - 6);
        var thumbHeight = Math.Min(available, Math.Max(minimap ? 8 : 24, available * rows / (float)(history + rows)));
        var travel = available - thumbHeight;
        var y = track.Top + 3 + (history == 0 ? travel : travel * (1 - offset / (float)history));
        var thumb = history == 0 && !minimap ? default : minimap
            ? new SKRect(track.Left + 1, y, track.Right - 1, y + thumbHeight)
            : new SKRect(track.Right - 11, y, track.Right - 6, y + thumbHeight);
        return new(track, thumb, history, rows, offset, minimap);
    }

    public bool Contains(SKPoint point) => this.Track.Width > 0 && point.X < this.Track.Right - 6 && this.Track.Contains(point);

    public int OffsetAt(float y)
    {
        var travel = Math.Max(0, this.Track.Height - 6 - this.Thumb.Height);
        return travel <= 0 || this.History == 0 ? 0 : (int)Math.Clamp(Math.Round((this.Track.Top + 3 + travel - y + this.Thumb.Height / 2) * this.History / travel), 0, this.History);
    }

    public TerminalScrollBarDrag? Begin(TerminalBuffer buffer, float y)
    {
        if (this.History == 0 || this.Track.Width <= 0) return null;
        if (this.Minimap && !this.Thumb.Contains(this.Thumb.MidX, y)) buffer.ScrollTo(this.OffsetAt(y));
        if (!this.Minimap && !this.Thumb.Contains(this.Thumb.MidX, y))
        {
            var page = Math.Max(1, this.Rows - 1);
            buffer.Scroll(y < this.Thumb.Top ? page : -page);
        }
        return new(buffer, this, y, buffer.ScrollOffset);
    }

    internal TerminalScrollBarGeometry Refresh(TerminalBuffer buffer) => MeasureTrack(buffer, this.Track, this.Minimap);

    public static void Draw(SKCanvas canvas, TerminalBuffer buffer, TerminalScrollBarGeometry geometry, SKColor track, SKColor foreground, SKColor border, SKColor accent, bool hovered, bool pressed, SKColor? background = null)
    {
        if (geometry.Track.Width <= 0) return;
        using var paint = new SKPaint { IsAntialias = true };
        var rect = geometry.Track;
        if (!geometry.Minimap)
        {
            paint.Color = background ?? track;
            canvas.DrawRect(rect, paint);
        }
        if (geometry.Minimap)
        {
            paint.IsAntialias = false;
            paint.Color = track;
            canvas.DrawRect(rect, paint);
            paint.Color = border.WithAlpha((byte)Math.Round(border.Alpha * 100 / 255f));
            canvas.DrawRect(rect.Left, rect.Top, 1, rect.Height, paint);
            var count = Math.Max(1, (int)((rect.Height - 6) / 3));
            var columns = Math.Min(120, buffer.Columns);
            var available = rect.Width - 10;
            var cache = MinimapCaches.GetOrCreateValue(buffer);
            var version = buffer.Version;
            if (cache.Version != version || cache.Columns != columns || cache.Ends.Length != count)
            {
                if (cache.Ends.Length != count) cache.Ends = new int[count];
                cache.Version = buffer.SampleLineEnds(cache.Ends, columns);
                cache.Columns = columns;
            }
            paint.Color = foreground.WithAlpha(110);
            for (var index = 0; index < count; index++)
            {
                var end = cache.Ends[index];
                if (end > 0)
                {
                    var width = Math.Max(2, available * end / columns);
                    canvas.DrawRect(rect.Left + 5, rect.Top + 3 + index * 3, width, 1, paint);
                }
            }
            if (geometry.History > 0)
            {
                paint.Color = accent.WithAlpha(pressed ? (byte)65 : hovered ? (byte)45 : (byte)28);
                canvas.DrawRect(geometry.Thumb, paint);
                paint.Color = accent.WithAlpha(pressed ? (byte)200 : hovered ? (byte)150 : (byte)90);
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 1;
                canvas.DrawRect(geometry.Thumb, paint);
            }
        }
        else if (geometry.History > 0)
        {
            if (hovered || pressed)
            {
                paint.Color = track.WithAlpha((byte)Math.Round(track.Alpha * 90 / 255f));
                canvas.DrawRect(rect, paint);
            }
            paint.Color = foreground.WithAlpha(pressed ? (byte)210 : hovered ? (byte)160 : (byte)95);
            canvas.DrawRoundRect(geometry.Thumb, 3, 3, paint);
        }
    }
}

public readonly record struct TerminalScrollBarDrag
{
    private readonly TerminalBuffer buffer;
    private readonly TerminalScrollBarGeometry geometry;
    private readonly float originY;
    private readonly int originOffset;

    internal TerminalScrollBarDrag(TerminalBuffer buffer, TerminalScrollBarGeometry geometry, float originY, int originOffset)
    {
        this.buffer = buffer;
        this.geometry = geometry;
        this.originY = originY;
        this.originOffset = originOffset;
    }

    public void Move(float y)
    {
        if (this.buffer is null) return;
        var current = this.geometry.Refresh(this.buffer);
        var travel = Math.Max(0, current.Track.Height - 6 - current.Thumb.Height);
        if (travel <= 0 || current.History == 0) return;
        var offset = this.originOffset + (int)Math.Round((this.originY - y) * current.History / travel);
        this.buffer.ScrollTo(offset);
    }
}
