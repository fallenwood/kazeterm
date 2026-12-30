namespace Kaze.Rendering;

using SkiaSharp;

public interface ISurfaceRenderer : IDisposable
{
    bool SupportsTransparency => false;
    SKColorType BitmapColorType => SKColorType.Rgba8888;
    void Draw(SKBitmap bitmap, int framebufferWidth, int framebufferHeight);
}
