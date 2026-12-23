namespace Kaze.Rendering;

using SkiaSharp;

public interface ISurfaceRenderer : IDisposable
{
    void Draw(SKBitmap bitmap, int framebufferWidth, int framebufferHeight);
}
