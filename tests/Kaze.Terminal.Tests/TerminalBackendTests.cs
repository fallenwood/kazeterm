namespace Kaze.Terminal.Tests;

using Silk.NET.WebGPU;
using Silk.NET.Windowing;
using Kaze.Rendering;
using Kaze.Terminal.VT;
using SkiaSharp;

public sealed class TerminalBackendTests
{
    [Fact]
    public void KazeEnvironmentNamesWinOverLegacyNames()
    {
        var canonical = "KAZE_RENAME_TEST_" + Guid.NewGuid().ToString("N");
        var legacy = "SILKY_RENAME_TEST_" + Guid.NewGuid().ToString("N");
        try
        {
            Environment.SetEnvironmentVariable(legacy, "legacy");
            Assert.Equal("legacy", KazeEnvironment.Read(canonical, legacy));
            Environment.SetEnvironmentVariable(canonical, "canonical");
            Assert.Equal("canonical", KazeEnvironment.Read(canonical, legacy));
            Environment.SetEnvironmentVariable(canonical, "");
            Assert.Equal("legacy", KazeEnvironment.Read(canonical, legacy));
            Environment.SetEnvironmentVariable(legacy, null);
            Assert.Null(KazeEnvironment.Read(canonical, legacy));
        }
        finally
        {
            Environment.SetEnvironmentVariable(canonical, null);
            Environment.SetEnvironmentVariable(legacy, null);
        }
    }

    [Theory]
    [InlineData(null, true, true)]
    [InlineData("", true, true)]
    [InlineData("d3d12", true, true)]
    [InlineData("directx12", true, true)]
    [InlineData("Direct3D12", true, true)]
    [InlineData("WGpu", true, false)]
    [InlineData(null, false, false)]
    [InlineData("", false, false)]
    [InlineData("wgpu", false, false)]
    public void BackendDefaultsAndNamesAreConsistentAcrossHosts(string? value, bool windows, bool direct)
    {
        Assert.Equal(direct ? GraphicsBackend.D3D12 : GraphicsBackend.Wgpu, GraphicsBackendOptions.Resolve(value, windows));
    }

    [Theory]
    [InlineData("d3d12", false)]
    [InlineData("directx12", false)]
    [InlineData("direct3d12", false)]
    [InlineData("unknown", false)]
    [InlineData("unknown", true)]
    public void UnsupportedOrUnknownBackendsAreRejected(string value, bool windows)
    {
        Assert.Throws<ArgumentException>(() => GraphicsBackendOptions.Resolve(value, windows));
    }

    [Fact]
    public void StandaloneBackendArgumentOverridesTheEnvironment()
    {
        Assert.Equal(GraphicsBackend.Wgpu, new LaunchOptions().ResolveBackend("wgpu", true));
        Assert.Equal(GraphicsBackend.D3D12, new LaunchOptions { Backend = "directx12" }.ResolveBackend("wgpu", true));
        Assert.Equal(GraphicsBackend.Wgpu, new LaunchOptions { Backend = "wgpu" }.ResolveBackend("directx12", true));
        Assert.Equal(GraphicsBackend.Wgpu, new LaunchOptions().ResolveBackend(null, false));
        Assert.Throws<ArgumentException>(() => new LaunchOptions().ResolveBackend("directx12", false));
    }

    [Fact]
    public void StandaloneApplicationUsesTheExplicitBackendAndRejectsInvalidValues()
    {
        using var application = HeadlessWindow.Application(new LaunchOptions { Backend = "wgpu", Restore = false }, configuration: new TerminalConfiguration());
        Assert.Equal(GraphicsBackend.Wgpu, application.graphicsBackend);
        if (OperatingSystem.IsWindows())
        {
            using var direct = HeadlessWindow.Application(new LaunchOptions { Backend = "directx12", Restore = false }, configuration: new TerminalConfiguration());
            Assert.Equal(GraphicsBackend.D3D12, direct.graphicsBackend);
        }
        Assert.Throws<ArgumentException>(() => HeadlessWindow.Application(new LaunchOptions { Backend = "invalid", Restore = false }, configuration: new TerminalConfiguration()));
    }

    [Fact]
    public void HeadlessWindowsUseTheApplicationOptionsAndReuseTheFactoryForNewWindows()
    {
        var options = new List<WindowOptions>();
        IWindow Create(WindowOptions windowOptions)
        {
            options.Add(windowOptions);
            return HeadlessWindow.Create(windowOptions);
        }

        using var application = new Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration { Width = 900, Height = 600 }, windowFactory: Create);
        using var next = application.NewWindow(initialize: false);
        Assert.Equal(2, options.Count);
        Assert.All(options, value =>
        {
            Assert.Equal(TerminalStrings.ApplicationName, value.Title);
            Assert.Equal(new Silk.NET.Maths.Vector2D<int>(900, 600), value.Size);
            Assert.Equal(GraphicsAPI.None, value.API);
            Assert.Equal(OperatingSystem.IsLinux() ? WindowBorder.Hidden : WindowBorder.Resizable, value.WindowBorder);
            Assert.Equal(OperatingSystem.IsLinux() ? "kazeterm" : null, value.WindowClass);
            Assert.False(value.IsVisible);
            Assert.False(value.IsEventDriven);
            Assert.False(value.ShouldSwapAutomatically);
        });
        Assert.False(application.IsInitialized);
        Assert.False(next.IsInitialized);
        Assert.Same(application.manager, next.manager);
    }

    [Theory]
    [InlineData(TextureFormat.Bgra8UnormSrgb, TextureFormat.Bgra8Unorm)]
    [InlineData(TextureFormat.Rgba8UnormSrgb, TextureFormat.Rgba8Unorm)]
    public void WgpuPrefersTheMatchingUnormFormatToPreserveSkiaColors(TextureFormat preferred, TextureFormat unorm)
    {
        Assert.Equal(unorm, WgpuSurfaceColor.SelectFormat(preferred, [preferred, unorm]));
        Assert.Equal(unorm, WgpuSurfaceColor.SelectFormat(preferred, [unorm, preferred]));
        Assert.Equal(preferred, WgpuSurfaceColor.SelectFormat(preferred, [preferred]));
        Assert.Equal(preferred, WgpuSurfaceColor.SelectFormat(preferred, []));
    }

    [Fact]
    public void WgpuDoesNotChangeAUnormPreferenceOrSwitchChannelOrder()
    {
        Assert.Equal(TextureFormat.Bgra8Unorm, WgpuSurfaceColor.SelectFormat(TextureFormat.Bgra8Unorm, [TextureFormat.Rgba8Unorm, TextureFormat.Bgra8UnormSrgb]));
        Assert.Equal(TextureFormat.Rgba8Unorm, WgpuSurfaceColor.SelectFormat(TextureFormat.Rgba8Unorm, [TextureFormat.Bgra8Unorm]));
        Assert.Equal(TextureFormat.Bgra8UnormSrgb, WgpuSurfaceColor.SelectFormat(TextureFormat.Bgra8UnormSrgb, [TextureFormat.Rgba8Unorm]));
        Assert.Equal(TextureFormat.Rgba8UnormSrgb, WgpuSurfaceColor.SelectFormat(TextureFormat.Rgba8UnormSrgb, [TextureFormat.Bgra8Unorm]));
    }

    [Theory]
    [InlineData(TextureFormat.Bgra8Unorm, false)]
    [InlineData(TextureFormat.Rgba8Unorm, false)]
    [InlineData(TextureFormat.Bgra8UnormSrgb, true)]
    [InlineData(TextureFormat.Rgba8UnormSrgb, true)]
    public void WgpuDecodesSkiaColorsOnlyWhenTheSurfaceEncodesSrgb(TextureFormat format, bool srgb)
    {
        Assert.Equal(srgb, WgpuSurfaceColor.IsSrgb(format));
        var shader = WgpuSurfaceRenderer.ShaderFor(format);
        Assert.Equal(srgb, shader.Contains("return vec4f(select(vec3f(0.0), srgb_to_linear(color.rgb / color.a) * color.a, color.a > 0.0), color.a);", StringComparison.Ordinal));
        Assert.Equal(!srgb, shader.Contains("return color;", StringComparison.Ordinal));
        Assert.Contains("rgb <= vec3f(0.04045)", shader, StringComparison.Ordinal);
        Assert.Contains("rgb / 12.92", shader, StringComparison.Ordinal);
        Assert.Contains("pow((rgb + vec3f(0.055)) / 1.055, vec3f(2.4))", shader, StringComparison.Ordinal);
    }

    [Fact]
    public void WgpuUsesPremultipliedAlphaWhenAvailableAndOtherwiseFallsBackToOpaque()
    {
        Assert.Equal(CompositeAlphaMode.Premultiplied, WgpuSurfaceRenderer.SelectAlphaMode([CompositeAlphaMode.Opaque, CompositeAlphaMode.Premultiplied]));
        Assert.Equal(CompositeAlphaMode.Opaque, WgpuSurfaceRenderer.SelectAlphaMode([CompositeAlphaMode.Opaque]));
        Assert.Equal(CompositeAlphaMode.Opaque, WgpuSurfaceRenderer.SelectAlphaMode([]));
    }

    [Theory]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, false, true)]
    public void WindowsTransparencyFallbackIsCreatedOnlyForOpaqueWgpu(bool windows, bool wgpu, bool supportsTransparency, bool fallbackExpected)
    {
        using var renderer = new TestRenderer(supportsTransparency);
        using var fallback = new TestRenderer(true);
        var calls = 0;
        ISurfaceRenderer CreateFallback()
        {
            calls++;
            return fallback;
        }

        var actual = Application.EnsureWindowsTransparencyRenderer(renderer, windows, wgpu, CreateFallback);

        Assert.Same(fallbackExpected ? fallback : renderer, actual);
        Assert.Equal(fallbackExpected ? 1 : 0, calls);
        Assert.Equal(fallbackExpected, renderer.Disposed);
        Assert.False(fallback.Disposed);
    }

    [Fact]
    public void WindowsTransparencyKeepsWgpuWhenFallbackCreationFails()
    {
        using var renderer = new TestRenderer(false);
        var error = new InvalidOperationException("fallback unavailable");
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() =>
            Application.EnsureWindowsTransparencyRenderer(renderer, true, true, () => throw error)));
        Assert.False(renderer.Disposed);
    }

    [Fact]
    public void D3D12SwizzlesSkiaRgbaToBgraWithoutChangingAlpha()
    {
        byte[] source = [10, 20, 30, 40, 50, 60, 70, 80];
        var destination = new byte[source.Length];
        D3D12SurfaceRenderer.CopyBitmapRow(source, destination, SKColorType.Rgba8888);
        Assert.Equal(new byte[] { 30, 20, 10, 40, 70, 60, 50, 80 }, destination);
        D3D12SurfaceRenderer.CopyBitmapRow(source, destination, SKColorType.Bgra8888);
        Assert.Equal(source, destination);
    }

    private sealed class TestRenderer(bool supportsTransparency) : ISurfaceRenderer
    {
        public bool SupportsTransparency => supportsTransparency;
        public bool Disposed { get; private set; }
        public void Draw(SKBitmap bitmap, int framebufferWidth, int framebufferHeight) { }
        public void Dispose() => this.Disposed = true;
    }
}
