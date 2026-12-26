namespace Kaze.Terminal;

using Silk.NET.Core;
using Silk.NET.Windowing;
using SkiaSharp;

internal static class TerminalWindowIcon
{
    private static readonly Lazy<RawImage[]> Icons = new(Load);

    internal static RawImage[] Images => Icons.Value;

    internal static void Set(IWindow window)
    {
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() && window.Native?.Wayland is null)
        {
            window.SetWindowIcon(Images);
        }
    }

    private static RawImage[] Load()
    {
        using var stream = typeof(TerminalWindowIcon).Assembly.GetManifestResourceStream("Kaze.Terminal.Icon.png")
            ?? throw new InvalidOperationException("The Kazeterm application icon is missing.");
        using var codec = SKCodec.Create(stream) ?? throw new InvalidOperationException("The Kazeterm application icon could not be decoded.");
        using var source = SKBitmap.Decode(codec) ?? throw new InvalidOperationException("The Kazeterm application icon could not be loaded.");
        return new[] { 16, 32, 48, 64, 128, 256 }.Select(size =>
        {
            using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            using var canvas = new SKCanvas(bitmap);
            using var paint = new SKPaint { IsAntialias = true };
            canvas.DrawBitmap(source, new SKRect(0, 0, size, size), new SKSamplingOptions(SKFilterMode.Linear), paint);
            return new RawImage(size, size, bitmap.GetPixelSpan().ToArray());
        }).ToArray();
    }
}
