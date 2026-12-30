namespace Kaze.Rendering;

using SkiaSharp;

public interface ISurfaceRenderer : IDisposable
{
    bool SupportsTransparency => false;
    bool SupportsDirectCanvas => false;
    SKColorType BitmapColorType => SKColorType.Rgba8888;
    void Draw(SKBitmap bitmap, int framebufferWidth, int framebufferHeight);
    bool Draw(int framebufferWidth, int framebufferHeight, Action<SKCanvas> draw) => false;
}
