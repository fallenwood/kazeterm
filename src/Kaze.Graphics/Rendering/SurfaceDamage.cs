namespace Kaze.Rendering;

using SkiaSharp;

internal sealed class SurfaceDamage
{
    private byte[] previous = [];
    private int width;
    private int height;
    private int stride;
    private SKColorType color;
    private readonly List<(int Top, int Bottom)> bands = [];

    internal IReadOnlyList<(int Top, int Bottom)> Bands => this.bands;

    internal void Reset()
    {
        this.width = this.height = 0;
        this.bands.Clear();
    }

    internal void Update(SKBitmap bitmap)
    {
        this.bands.Clear();
        var pixels = bitmap.GetPixelSpan();
        var length = checked(bitmap.RowBytes * bitmap.Height);
        var changed = this.width != bitmap.Width || this.height != bitmap.Height || this.stride != bitmap.RowBytes || this.color != bitmap.ColorType;
        if (changed)
        {
            if (this.previous.Length != length) this.previous = new byte[length];
            this.width = bitmap.Width;
            this.height = bitmap.Height;
            this.stride = bitmap.RowBytes;
            this.color = bitmap.ColorType;
        }
        var start = -1;
        for (var row = 0; row < bitmap.Height; row++)
        {
            var offset = row * bitmap.RowBytes;
            var source = pixels.Slice(offset, bitmap.RowBytes);
            var target = this.previous.AsSpan(offset, bitmap.RowBytes);
            var different = changed || !source.SequenceEqual(target);
            if (different)
            {
                source.CopyTo(target);
                if (start < 0) start = row;
            }
            else if (start >= 0)
            {
                this.bands.Add((start, row));
                start = -1;
            }
        }
        if (start >= 0) this.bands.Add((start, bitmap.Height));
    }
}
