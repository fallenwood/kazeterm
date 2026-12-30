namespace Kaze.Rendering;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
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
            pixels[..length].CopyTo(this.previous);
            if (bitmap.Height > 0) this.bands.Add((0, bitmap.Height));
            return;
        }
        var rowBytes = bitmap.RowBytes;
        var start = -1;
        for (var row = 0; row < bitmap.Height; row++)
        {
            var offset = row * rowBytes;
            var source = pixels.Slice(offset, rowBytes);
            var target = this.previous.AsSpan(offset, rowBytes);
            if (!RowsEqual(source, target))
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool RowsEqual(ReadOnlySpan<byte> source, ReadOnlySpan<byte> target)
    {
        var length = source.Length;
        ref var src = ref MemoryMarshal.GetReference(source);
        ref var dst = ref MemoryMarshal.GetReference(target);
        var offset = 0;
        if (Vector256.IsHardwareAccelerated)
        {
            while (offset + Vector256<byte>.Count <= length)
            {
                if (Vector256.LoadUnsafe(ref src, (nuint)offset) != Vector256.LoadUnsafe(ref dst, (nuint)offset)) return false;
                offset += Vector256<byte>.Count;
            }
        }
        if (Vector128.IsHardwareAccelerated)
        {
            while (offset + Vector128<byte>.Count <= length)
            {
                if (Vector128.LoadUnsafe(ref src, (nuint)offset) != Vector128.LoadUnsafe(ref dst, (nuint)offset)) return false;
                offset += Vector128<byte>.Count;
            }
        }
        return source[offset..].SequenceEqual(target[offset..]);
    }
}
