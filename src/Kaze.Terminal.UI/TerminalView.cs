namespace Kaze.Terminal.UI;

using Kaze.Terminal.VT;
using SkiaSharp;

public readonly record struct TerminalPalette(SKColor Background, SKColor Foreground, SKColor Selection, SKColor Cursor, SKColor[]? Ansi = null);

public sealed class TerminalView : IDisposable
{
    private readonly SKPaint paint = new() { IsAntialias = true };
    private readonly SKPaint cellPaint = new() { IsAntialias = false };
    private SKFont font;
    private SKFont bold;
    private SKFont italic;
    private SKFont boldItalic;
    private readonly Dictionary<char, float> widths = [];
    private readonly Dictionary<int, (TerminalImage Image, SKBitmap Bitmap)> images = [];
    private TerminalBuffer? selectionBuffer;
    private (int Column, long Row)? anchor;
    private (int Column, long Row)? end;
    private IReadOnlyList<TerminalMatch> matches = [];
    private int matchIndex = -1;
    private string? fontFamily;
    public string CursorShape { get; set; } = "block";

    public TerminalView(float size = 15, string? fontFamily = null)
    {
        this.fontFamily = fontFamily;
        this.font = Font(fontFamily, size, SKFontStyle.Normal);
        this.bold = Font(fontFamily, size, SKFontStyle.Bold);
        this.italic = Font(fontFamily, size, SKFontStyle.Italic);
        this.boldItalic = Font(fontFamily, size, SKFontStyle.BoldItalic);
    }

    public float CellWidth => this.font.MeasureText("W");
    public float CellHeight => MathF.Ceiling(this.font.Size * 1.45f);

    public void SetFontFamily(string? family)
    {
        if (this.fontFamily == family) return;
        var size = this.font.Size;
        this.font.Dispose(); this.bold.Dispose(); this.italic.Dispose(); this.boldItalic.Dispose();
        this.fontFamily = family;
        this.font = Font(family, size, SKFontStyle.Normal);
        this.bold = Font(family, size, SKFontStyle.Bold);
        this.italic = Font(family, size, SKFontStyle.Italic);
        this.boldItalic = Font(family, size, SKFontStyle.BoldItalic);
        this.widths.Clear();
    }

    public void SetFontSize(float size)
    {
        if (this.font.Size == size) return;
        this.font.Size = this.bold.Size = this.italic.Size = this.boldItalic.Size = size;
        this.widths.Clear();
    }

    public (int Columns, int Rows) Size(float width, float height)
        => (Math.Clamp((int)((width - 20) / this.CellWidth), 2, 1000), Math.Clamp((int)((height - 12) / this.CellHeight), 1, 1000));

    public (int Column, int Row) CellAt(float x, float y, float originX, float originY, TerminalBuffer buffer)
    {
        this.UseBuffer(buffer);
        return (Math.Clamp((int)((x - originX - 10) / this.CellWidth), 0, buffer.Columns - 1), Math.Clamp((int)((y - originY - 6) / this.CellHeight), 0, buffer.Rows - 1));
    }

    public void Select((int Column, int Row) position, bool extend = false)
    {
        if (this.selectionBuffer is { } buffer) { this.Select(buffer, position, extend); return; }
        if (!extend || this.anchor is null) this.anchor = position;
        this.end = position;
    }

    public void Select(TerminalBuffer buffer, (int Column, int Row) position, bool extend = false)
    {
        this.UseBuffer(buffer);
        var origin = SelectionOrigin(buffer);
        if (!extend || this.anchor is null) this.anchor = (position.Column, position.Row + origin);
        this.end = (position.Column, position.Row + origin);
    }

    public void ClearSelection() { this.anchor = this.end = null; }

    public void SetMatches(IReadOnlyList<TerminalMatch> values, int selected)
    {
        this.matches = values;
        this.matchIndex = selected;
    }

    public void SelectAll(TerminalBuffer buffer)
    {
        this.Select(buffer, (0, 0));
        this.Select(buffer, (buffer.Columns, buffer.Rows - 1), true);
    }

    public string? HyperlinkAt(TerminalBuffer buffer, (int Column, int Row) point) => TerminalLinks.Find(buffer, point.Column, point.Row)?.Target;

    public string WordAt(TerminalBuffer buffer, (int Column, int Row) point)
    {
        this.UseBuffer(buffer);
        var line = new System.Text.StringBuilder();
        for (var column = 0; column < buffer.Columns; column++) line.Append(buffer.GetCell(column, point.Row).Text ?? " ");
        var text = line.ToString();
        if (point.Column >= text.Length || !char.IsLetterOrDigit(text[point.Column]) && text[point.Column] != '_') return string.Empty;
        var start = point.Column;
        var end = point.Column + 1;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_')) start--;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_')) end++;
        this.Select(buffer, (start, point.Row));
        this.Select(buffer, (end, point.Row), true);
        return text[start..end];
    }

    public string SelectedText(TerminalBuffer buffer)
    {
        this.UseBuffer(buffer);
        if (this.anchor is not { } start || this.end is not { } end) return string.Empty;
        if (end.Row < start.Row || end.Row == start.Row && end.Column < start.Column) (start, end) = (end, start);
        if (start == end) return string.Empty;
        var (sequence, _, count) = buffer.ScrollbackPosition;
        var first = Math.Max(start.Row, sequence - count);
        var last = Math.Min(end.Row, sequence + buffer.Rows - 1);
        var text = new System.Text.StringBuilder();
        for (var row = first; row <= last; row++)
        {
            if (row != first && !buffer.GetLineWrap((int)(row - sequence - 1)).Wrapped) text.Append('\n');
            var left = row == start.Row ? start.Column : 0;
            var right = row == end.Row ? end.Column : buffer.Columns;
            var wrap = buffer.GetLineWrap((int)(row - sequence));
            var wrapped = row != end.Row && wrap.Wrapped;
            if (wrapped || wrap.Wrapped && right == buffer.Columns)
            {
                if (wrap.Padding) right = Math.Min(right, buffer.Columns - 1);
                while (right > left && buffer.GetCellAt(right - 1, (int)(row - sequence)).Text is { Length: 0 }) right--;
            }
            var line = new System.Text.StringBuilder();
            for (var column = left; column < Math.Min(right, buffer.Columns); column++)
            {
                var cell = buffer.GetCellAt(column, (int)(row - sequence));
                if (cell.Text is { Length: > 0 }) line.Append(cell.Text);
                else if (cell.Width != 0) line.Append(' ');
            }

            text.Append(row == end.Row || wrapped ? line.ToString() : line.ToString().TrimEnd());
        }

        return text.ToString();
    }

    public void Draw(SKCanvas canvas, TerminalBuffer buffer, SKRect rect, TerminalPalette palette, bool focused, bool caret)
        => this.Draw(canvas, buffer, rect, palette, focused, caret, null);

    public void Draw(SKCanvas canvas, TerminalBuffer buffer, SKRect rect, TerminalPalette palette, bool focused, bool caret, (int Column, int Row)? hyperlinkHover)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        this.UseBuffer(buffer);
        var link = hyperlinkHover is { } hover ? TerminalLinks.Find(buffer, hover.Column, hover.Row) : null;
        buffer.Graphics.SetCellSize(this.CellWidth, this.CellHeight);
        var placements = buffer.Graphics.Placements.OrderBy(value => value.Z).ToArray();
        this.PruneImages(buffer.Graphics, placements);
        canvas.Save();
        canvas.ClipRect(rect);
        this.cellPaint.Color = palette.Background;
        canvas.DrawRect(rect, this.cellPaint);
        var originX = rect.Left + 10;
        var originY = rect.Top + 6;
        var columns = Math.Min(buffer.Columns, (int)((rect.Width - 10) / this.CellWidth));
        var rows = Math.Min(buffer.Rows, (int)MathF.Ceiling((rect.Height - 6) / this.CellHeight));
        var (sequence, scrollOffset, _) = buffer.ScrollbackPosition;
        var selectionOrigin = sequence - scrollOffset;
        var middleGraphics = placements.Any(value => value.Z >= -1073741824 && value.Z < 0);
        this.DrawGraphics(canvas, buffer, placements, originX, originY, false);
        for (var row = 0; row < rows; row++)
        {
            var y = originY + row * this.CellHeight;
            var range = link?.Ranges.FirstOrDefault(value => value.Row == row);
            for (var column = 0; column < columns; column++)
            {
                var cell = buffer.GetCell(column, row);
                if (cell.Width == 0) continue;
                var x = originX + column * this.CellWidth;
                var foreground = cell.Style.Foreground is { } fg ? Color(fg, palette.Ansi) : palette.Foreground;
                var background = cell.Style.Background is { } bg ? Color(bg, palette.Ansi) : palette.Background;
                if ((cell.Style.Attributes & TerminalAttributes.Inverse) != 0) (foreground, background) = (background, foreground);
                if (this.IsSelected(column, row, selectionOrigin)) background = palette.Selection;
                var absolute = row - scrollOffset;
                for (var index = 0; index < this.matches.Count; index++)
                {
                    var match = this.matches[index];
                    if (match.Row == absolute && column >= match.Start && column < match.End)
                    {
                        background = index == this.matchIndex ? new SKColor(180, 120, 30) : new SKColor(100, 80, 35);
                        break;
                    }
                }
                if (background != palette.Background)
                {
                    var cellRect = this.CellRect(originX, originY, column, row, Math.Max(1, cell.Width));
                    this.cellPaint.Color = background;
                    canvas.DrawRect(cellRect, this.cellPaint);
                    if (middleGraphics)
                    {
                        canvas.Save();
                        canvas.ClipRect(cellRect);
                        this.DrawGraphics(canvas, buffer, placements, originX, originY, false, -1073741824);
                        canvas.Restore();
                    }
                }

                if (cell.Text is not { Length: > 0 } || (cell.Style.Attributes & TerminalAttributes.Hidden) != 0) continue;
                var attributes = cell.Style.Attributes;
                if ((attributes & TerminalAttributes.Bold) != 0 && cell.Style.Foreground is null) foreground = new SKColor((byte)Math.Min(255, foreground.Red + 35), (byte)Math.Min(255, foreground.Green + 35), (byte)Math.Min(255, foreground.Blue + 35));
                var font = (attributes & TerminalAttributes.Bold) != 0
                    ? (attributes & TerminalAttributes.Italic) != 0 ? this.boldItalic : this.bold
                    : (attributes & TerminalAttributes.Italic) != 0 ? this.italic : this.font;
                this.paint.Color = foreground;
                canvas.DrawText(cell.Text, x, y + this.CellHeight - (this.CellHeight - font.Size) / 2 - 1, SKTextAlign.Left, font, this.paint);
                if ((attributes & TerminalAttributes.Underline) != 0 || range is { } span && column >= span.Start && column < span.End)
                {
                    canvas.DrawLine(x, y + this.CellHeight - 2, x + this.CellWidth * Math.Max(1, cell.Width), y + this.CellHeight - 2, this.paint);
                }

                if ((attributes & TerminalAttributes.Strike) != 0)
                {
                    canvas.DrawLine(x, y + this.CellHeight / 2, x + this.CellWidth * Math.Max(1, cell.Width), y + this.CellHeight / 2, this.paint);
                }
            }
        }

        this.DrawGraphics(canvas, buffer, placements, originX, originY, true);
        if (focused && caret && buffer.CursorVisible && scrollOffset == 0 && buffer.CursorX < columns && buffer.CursorY < rows)
        {
            this.paint.Color = palette.Cursor;
            var x = originX + buffer.CursorX * this.CellWidth;
            var y = originY + buffer.CursorY * this.CellHeight;
            if (this.CursorShape == "underline") canvas.DrawRect(x, y + this.CellHeight - 2, this.CellWidth, 2, this.paint);
            else if (this.CursorShape == "beam") canvas.DrawRect(x, y, 2, this.CellHeight, this.paint);
            else
            {
                this.paint.Color = palette.Cursor.WithAlpha(150);
                canvas.DrawRect(x, y, this.CellWidth, this.CellHeight, this.paint);
            }
        }

        canvas.Restore();
    }

    // Adjacent backgrounds must share pixel edges instead of blending into each other.
    private SKRect CellRect(float originX, float originY, int column, int row, int width)
        => new(MathF.Round(originX + column * this.CellWidth), MathF.Round(originY + row * this.CellHeight),
            MathF.Round(originX + (column + width) * this.CellWidth), MathF.Round(originY + (row + 1) * this.CellHeight));

    private void PruneImages(TerminalGraphics graphics, IReadOnlyList<TerminalImagePlacement> placements)
    {
        if (this.images.Count == 0) return;
        var ids = placements.Select(value => value.Id).ToHashSet();
        List<int>? removed = null;
        foreach (var (id, cache) in this.images)
        {
            if (ids.Contains(id) && ReferenceEquals(graphics.Image(id), cache.Image)) continue;
            cache.Bitmap.Dispose();
            (removed ??= []).Add(id);
        }
        if (removed is not null) foreach (var id in removed) this.images.Remove(id);
    }

    private void DrawGraphics(SKCanvas canvas, TerminalBuffer buffer, IReadOnlyList<TerminalImagePlacement> placements, float x, float y, bool above, int? minimumZ = null)
    {
        foreach (var placement in placements)
        {
            if ((placement.Z >= 0) != above) continue;
            if (minimumZ is { } minimum && placement.Z < minimum) continue;
            var image = buffer.Graphics.Image(placement.Id);
            if (image is null) continue;
            if (!this.images.TryGetValue(image.Id, out var cache) || !ReferenceEquals(cache.Image, image))
            {
                if (cache.Bitmap is not null) cache.Bitmap.Dispose();
                var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
                var pixels = image.Pixels;
                for (var row = 0; row < image.Height; row++)
                for (var column = 0; column < image.Width; column++)
                {
                    var index = (row * image.Width + column) * 4;
                    bitmap.SetPixel(column, row, new SKColor(pixels[index], pixels[index + 1], pixels[index + 2], pixels[index + 3]));
                }
                this.images[image.Id] = (image, bitmap);
            }
            var bitmapValue = this.images[image.Id].Bitmap;
            var source = new SKRect(Math.Clamp(placement.X, 0, image.Width), Math.Clamp(placement.Y, 0, image.Height), Math.Clamp(placement.Width > 0 ? placement.X + placement.Width : image.Width, 0, image.Width), Math.Clamp(placement.Height > 0 ? placement.Y + placement.Height : image.Height, 0, image.Height));
            var width = placement.Columns > 0 ? placement.Columns * this.CellWidth : placement.Rows > 0 ? source.Width * placement.Rows * this.CellHeight / Math.Max(1, source.Height) : source.Width;
            var height = placement.Rows > 0 ? placement.Rows * this.CellHeight : placement.Columns > 0 ? source.Height * placement.Columns * this.CellWidth / Math.Max(1, source.Width) : source.Height;
            var offsetX = Math.Min(placement.OffsetX, this.CellWidth - 1); var offsetY = Math.Min(placement.OffsetY, this.CellHeight - 1);
            var target = new SKRect(x + placement.Column * this.CellWidth + offsetX, y + (placement.Row + buffer.ScrollOffset) * this.CellHeight + offsetY, x + placement.Column * this.CellWidth + width + (placement.Columns > 0 ? 0 : offsetX), y + (placement.Row + buffer.ScrollOffset) * this.CellHeight + height + (placement.Rows > 0 ? 0 : offsetY));
            if (source.Width > 0 && source.Height > 0) canvas.DrawBitmap(bitmapValue, source, target, new SKSamplingOptions(SKFilterMode.Linear), this.paint);
        }
    }

    private void UseBuffer(TerminalBuffer buffer)
    {
        if (ReferenceEquals(this.selectionBuffer, buffer)) return;
        if (this.selectionBuffer is not null)
        {
            this.ClearSelection();
            foreach (var cache in this.images.Values) cache.Bitmap.Dispose();
            this.images.Clear();
        }
        else if (this.anchor is { } start && this.end is { } finish)
        {
            var origin = SelectionOrigin(buffer);
            this.anchor = (start.Column, start.Row + origin);
            this.end = (finish.Column, finish.Row + origin);
        }
        this.selectionBuffer = buffer;
    }

    // The sequence keeps selections on their lines when new output pushes them into history.
    private static long SelectionOrigin(TerminalBuffer buffer)
    {
        var (sequence, offset, _) = buffer.ScrollbackPosition;
        return sequence - offset;
    }

    private bool IsSelected(int column, int row, long origin)
    {
        if (this.anchor is not { } start || this.end is not { } end) return false;
        if (end.Row < start.Row || end.Row == start.Row && end.Column < start.Column) (start, end) = (end, start);
        var stableRow = row + origin;
        return stableRow > start.Row && stableRow < end.Row
            || stableRow == start.Row && stableRow == end.Row && column >= start.Column && column < end.Column
            || stableRow == start.Row && stableRow < end.Row && column >= start.Column
            || stableRow == end.Row && stableRow > start.Row && column < end.Column;
    }

    private static SKColor Color(TerminalColor color, SKColor[]? ansi)
    {
        if (ansi is not null) for (var index = 0; index < Math.Min(16, ansi.Length); index++) if (TerminalColor.Ansi[index] == color) return ansi[index];
        return new(color.R, color.G, color.B);
    }

    private static SKFont Font(string? family, float size, SKFontStyle style)
    {
        var typeface = TerminalFontOptions.Match(family, style) ?? SKTypeface.Default;
        var font = new SKFont(typeface, size) { Subpixel = true, Edging = SKFontEdging.Antialias };
        if (TerminalFontOptions.IsBundled(family))
        {
            font.Embolden = style.Weight >= (int)SKFontStyleWeight.Bold;
            font.SkewX = style.Slant == SKFontStyleSlant.Upright ? 0 : -0.2f;
        }
        return font;
    }

    public void Dispose()
    {
        this.paint.Dispose();
        this.cellPaint.Dispose();
        this.font.Dispose();
        this.bold.Dispose();
        this.italic.Dispose();
        this.boldItalic.Dispose();
        foreach (var value in this.images.Values) value.Bitmap.Dispose();
        this.images.Clear();
    }
}
