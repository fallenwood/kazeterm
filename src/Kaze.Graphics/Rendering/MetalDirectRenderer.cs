namespace Kaze.Rendering;

using System.Runtime.InteropServices;
using SkiaSharp;

/// <summary>
/// macOS Metal direct GPU presentation using Skia's GRContext.CreateMetal on a CAMetalLayer.
/// Eliminates CPU SKBitmap rasterization and pixel uploads on macOS.
/// </summary>
internal sealed unsafe class MetalDirectRenderer : IDisposable
{
    private const nuint PixelFormatBgra8Unorm = 80;
    private readonly nint metalLayer;
    private nint metalDevice;
    private nint commandQueue;
    private GRContext? grContext;
    private int width;
    private int height;
    private bool disposed;

    internal bool IsAvailable => this.grContext is not null && !this.grContext.IsAbandoned;

    internal static MetalDirectRenderer? TryCreate(nint metalLayer)
    {
        if (!OperatingSystem.IsMacOS() || metalLayer == 0) return null;
        try
        {
            var renderer = new MetalDirectRenderer(metalLayer);
            if (renderer.IsAvailable) return renderer;
            renderer.Dispose();
        }
        catch
        {
        }
        return null;
    }

    private MetalDirectRenderer(nint metalLayer)
    {
        this.metalLayer = metalLayer;
        this.metalDevice = MTLCreateSystemDefaultDevice();
        if (this.metalDevice == 0) return;

        this.commandQueue = objc_msgSend(this.metalDevice, sel_registerName("newCommandQueue"));
        if (this.commandQueue == 0) return;

        objc_msgSend_ptr(this.metalLayer, sel_registerName("setDevice:"), this.metalDevice);
        objc_msgSend_nuint(this.metalLayer, sel_registerName("setPixelFormat:"), PixelFormatBgra8Unorm);
        objc_msgSend_bool(this.metalLayer, sel_registerName("setFramebufferOnly:"), 0);
        objc_msgSend_bool(this.metalLayer, sel_registerName("setOpaque:"), 0);

        var backend = new GRMtlBackendContext
        {
            DeviceHandle = this.metalDevice,
            QueueHandle = this.commandQueue,
        };
        this.grContext = GRContext.CreateMetal(backend);
    }

    internal bool Draw(int framebufferWidth, int framebufferHeight, Action<SKCanvas> draw)
    {
        if (this.disposed || !this.IsAvailable) return false;
        framebufferWidth = Math.Max(1, framebufferWidth);
        framebufferHeight = Math.Max(1, framebufferHeight);
        if (this.width != framebufferWidth || this.height != framebufferHeight)
        {
            objc_msgSend_cgsize(this.metalLayer, sel_registerName("setDrawableSize:"), new CGSize(framebufferWidth, framebufferHeight));
            this.width = framebufferWidth;
            this.height = framebufferHeight;
        }

        var pool = objc_autoreleasePoolPush();
        try
        {
            var drawable = objc_msgSend(this.metalLayer, sel_registerName("nextDrawable"));
            if (drawable == 0) return false;
            var texture = objc_msgSend(drawable, sel_registerName("texture"));
            if (texture == 0) return false;

            using var target = new GRBackendRenderTarget(framebufferWidth, framebufferHeight, new GRMtlTextureInfo(texture));
            using var surface = SKSurface.Create(this.grContext!, target, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888);
            if (surface is null) return false;

            draw(surface.Canvas);
            surface.Flush(submit: true, synchronous: false);
            this.grContext!.Submit(synchronous: false);

            var commandBuffer = objc_msgSend(this.commandQueue, sel_registerName("commandBuffer"));
            if (commandBuffer == 0) return false;
            objc_msgSend_ptr(commandBuffer, sel_registerName("presentDrawable:"), drawable);
            objc_msgSend_void(commandBuffer, sel_registerName("commit"));
            return true;
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    public void Dispose()
    {
        if (this.disposed) return;
        this.disposed = true;
        this.grContext?.Flush(submit: true, synchronous: true);
        this.grContext?.Dispose();
        this.grContext = null;
        if (this.commandQueue != 0)
        {
            objc_msgSend_void(this.commandQueue, sel_registerName("release"));
            this.commandQueue = 0;
        }
        if (this.metalDevice != 0)
        {
            objc_msgSend_void(this.metalDevice, sel_registerName("release"));
            this.metalDevice = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct CGSize(double width, double height)
    {
        public readonly double Width = width;
        public readonly double Height = height;
    }

    [DllImport("/System/Library/Frameworks/Metal.framework/Metal")]
    private static extern nint MTLCreateSystemDefaultDevice();

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern nint objc_autoreleasePoolPush();

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern void objc_autoreleasePoolPop(nint pool);

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern nint sel_registerName([MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern nint objc_msgSend(nint receiver, nint selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_void(nint receiver, nint selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_ptr(nint receiver, nint selector, nint argument);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_nuint(nint receiver, nint selector, nuint argument);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_bool(nint receiver, nint selector, byte value);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_cgsize(nint receiver, nint selector, CGSize size);
}
