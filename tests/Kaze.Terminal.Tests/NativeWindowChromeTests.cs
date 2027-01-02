namespace Kaze.Terminal.Tests;

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kaze.Rendering;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Silk.NET.GLFW;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Silk.NET.Windowing.Glfw;

public sealed class NativeWindowChromeTests
{
    [Fact]
    public unsafe void LinuxWindowKeepsHiddenDecorationsAndResizingEnabled()
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            return;
        }

        GlfwWindowing.RegisterPlatform();
        NativeWindowChrome.ConfigureLinuxPlatform();
        using var window = Window.Create(WindowOptions.Default with
        {
            Title = "Kazeterm Linux window chrome test", Size = new Vector2D<int>(320, 240), API = GraphicsAPI.None,
            WindowBorder = WindowBorder.Hidden, IsVisible = false
        });
        window.Initialize();
        var handle = window.Native?.Glfw ?? 0;
        Assert.NotEqual(0, handle);
        var glfw = Glfw.GetApi();
        Assert.False(glfw.GetWindowAttrib((WindowHandle*)handle, WindowAttributeGetter.Decorated));
        Assert.False(glfw.GetWindowAttrib((WindowHandle*)handle, WindowAttributeGetter.Resizable));
        Assert.Equal(WindowBorder.Hidden, window.WindowBorder);
        NativeWindowChrome.ConfigureLinuxWindow(handle);

        Assert.False(glfw.GetWindowAttrib((WindowHandle*)handle, WindowAttributeGetter.Decorated));
        Assert.True(glfw.GetWindowAttrib((WindowHandle*)handle, WindowAttributeGetter.Resizable));
        if (WaylandWindowMove.IsWayland(handle))
        {
            Assert.True(WaylandWindowMove.HasSeat);
            Assert.True(WaylandWindowMove.HasPointerCallbacks);
            window.IsVisible = true;
            Assert.NotEqual(0, WaylandWindowMove.Toplevel(handle));
            Assert.False(WaylandWindowMove.BeginMove(handle));
        }
    }

    [Fact]
    public async Task LinuxWaylandRequestsClientDecorationsAndApplicationIdentity()
    {
        var display = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(display) || string.IsNullOrEmpty(runtime) && !Path.IsPathRooted(display))
        {
            return;
        }

        var socket = Path.IsPathRooted(display) ? display : Path.Combine(runtime!, display);
        if (!File.Exists(socket))
        {
            return;
        }

        var start = new ProcessStartInfo("dotnet") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(Application).Assembly.Location);
        start.ArgumentList.Add("--no-restore");
        start.ArgumentList.Add("--execute");
        start.ArgumentList.Add("/bin/sleep");
        start.ArgumentList.Add("30");
        start.Environment["WAYLAND_DEBUG"] = "1";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var manager = false;
            var toplevel = false;
            var identity = false;
            var decoration = false;
            string? last = null;
            while (await process.StandardError.ReadLineAsync(timeout.Token) is { } line)
            {
                last = line;
                if (line.Contains("\"zxdg_decoration_manager_v1\"", StringComparison.Ordinal)) manager = true;
                if (line.Contains(".get_toplevel(", StringComparison.Ordinal)) toplevel = true;
                if (line.Contains(".set_app_id(\"kazeterm\")", StringComparison.Ordinal)) identity = true;
                if (line.Contains(".set_mode(2)", StringComparison.Ordinal)) Assert.Fail($"The compositor was asked to draw a system title bar: {line}");
                if (line.Contains(".set_mode(1)", StringComparison.Ordinal)) decoration = true;
                if (identity && (decoration || toplevel && !manager)) return;
            }
            Assert.Fail($"The native window exited without requesting client decorations and application identity: {last}");
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
            await process.WaitForExitAsync();
            await stdout;
        }
    }

    [Fact]
    public void MaximizedBoundsUseTheWorkAreaRelativeToItsOwnMonitor()
    {
        var primary = new NativeWindowChrome.NativeRect(0, 0, 1920, 1080);
        var left = new NativeWindowChrome.NativeRect(-2560, 0, 0, 1440);
        var right = new NativeWindowChrome.NativeRect(1920, 100, 4480, 1540);
        var primaryWork = new NativeWindowChrome.NativeRect(0, 0, 1920, 1040);
        var leftWork = new NativeWindowChrome.NativeRect(-2560, 48, 0, 1440);
        var rightWork = new NativeWindowChrome.NativeRect(1920, 100, 4480, 1500);

        AssertBounds(primary, primaryWork, 0, 0, 1920, 1040);
        AssertBounds(left, leftWork, 0, 48, 2560, 1392);
        AssertBounds(right, rightWork, 0, 0, 2560, 1400);
    }

    [Fact]
    public void MinimizedWindowKeepsItsMaximizedMonitorInsteadOfTheNearestOffscreenMonitor()
    {
        const nint primary = 1;
        const nint left = 2;
        const nint restored = 3;
        Assert.Equal(primary, NativeWindowChrome.WindowMonitor.SelectMonitor(primary, 0, 0, false));
        Assert.Equal(primary, NativeWindowChrome.WindowMonitor.SelectMonitor(primary, primary, 0, false));
        Assert.Equal(primary, NativeWindowChrome.WindowMonitor.SelectMonitor(left, primary, restored, true));
        Assert.Equal(primary, NativeWindowChrome.WindowMonitor.SelectMonitor(0, primary, restored, true));
        Assert.Equal(primary, NativeWindowChrome.WindowMonitor.SelectMonitor(0, primary, 0, false));
        Assert.Equal(restored, NativeWindowChrome.WindowMonitor.SelectMonitor(left, 0, restored, true));
        Assert.Equal(left, NativeWindowChrome.WindowMonitor.SelectMonitor(left, 0, 0, true));
        Assert.Equal(left, NativeWindowChrome.WindowMonitor.SelectMonitor(left, primary, 0, false));
        Assert.Equal(left, NativeWindowChrome.WindowMonitor.SelectMonitor(primary, primary, 0, false, left));
        Assert.Equal(primary, NativeWindowChrome.WindowMonitor.SelectMonitor(primary, primary, 0, true, left));
        Assert.Equal(primary, NativeWindowChrome.WindowMonitor.SelectMonitor(0, primary, 0, false, left));
    }

    [Fact]
    public void PositionChangesDoNotForceTheWorkAreaWhileMinimizedOrOffscreen()
    {
        const uint noMove = 0x0002;
        const uint noSize = 0x0001;
        const uint frameChanged = 0x0020;
        Assert.True(NativeWindowChrome.ShouldEnforceMaximizedWorkArea(false, true, frameChanged, true));
        Assert.True(NativeWindowChrome.ShouldEnforceMaximizedWorkArea(false, true, noMove, true));
        Assert.True(NativeWindowChrome.ShouldEnforceMaximizedWorkArea(false, true, noSize, true));
        Assert.False(NativeWindowChrome.ShouldEnforceMaximizedWorkArea(true, true, frameChanged, true));
        Assert.False(NativeWindowChrome.ShouldEnforceMaximizedWorkArea(true, true, frameChanged, false));
        Assert.False(NativeWindowChrome.ShouldEnforceMaximizedWorkArea(false, false, frameChanged, true));
        Assert.False(NativeWindowChrome.ShouldEnforceMaximizedWorkArea(false, true, noMove | noSize, true));
        Assert.False(NativeWindowChrome.ShouldEnforceMaximizedWorkArea(false, true, frameChanged, false));
    }

    [WindowsNativeTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void WindowsTaskbarRestoreReturnsAMaximizedWindowToItsOriginalMonitor(bool glfw)
    {
        var monitors = new List<(nint Handle, NativeWindowChrome.NativeRect Work, bool Primary)>();
        MonitorCallback callback = (handle, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(handle, ref info))
            {
                monitors.Add((handle, info.Work, (info.Flags & 1) != 0));
            }
            return true;
        };
        Assert.True(EnumDisplayMonitors(0, 0, callback, 0), "Could not enumerate Windows monitors.");
        Assert.NotEmpty(monitors);

        IWindow? window = null;
        nint hwnd;
        if (glfw)
        {
            GlfwWindowing.RegisterPlatform();
            window = Window.Create(WindowOptions.Default with
            {
                Title = "Kazeterm window chrome test", Size = new Vector2D<int>(500, 400), API = GraphicsAPI.None,
                WindowBorder = WindowBorder.Resizable, IsVisible = false
            });
            window.Initialize();
            hwnd = window.Native?.Win32.GetValueOrDefault().Hwnd ?? 0;
        }
        else
        {
            hwnd = CreateWindowEx(0, "STATIC", "Kazeterm window chrome test", 0x00CF0000, 0, 0, 500, 400, 0, 0, 0, 0);
        }

        Assert.NotEqual(0, hwnd);
        try
        {
            using var hook = WindowsInputMethod.TryCreate(hwnd, true);
            Assert.NotNull(hook);
            NativeWindowChrome.HideSystemCaption(hwnd);
            _ = ShowWindow(hwnd, 4);
            foreach (var monitor in monitors.OrderByDescending(value => value.Primary))
            {
                var work = monitor.Work;
                var x = work.Left + 80;
                var y = work.Top + 80;
                Assert.True(SetWindowPos(hwnd, 0, x, y, 500, 400, 0x0014));
                NativeWindowChrome.ToggleMaximize(hwnd);
                Assert.True(IsZoomed(hwnd));
                AssertMonitor(hwnd, monitor.Handle, work);

                NativeWindowChrome.Minimize(hwnd);
                Assert.True(IsIconic(hwnd));
                _ = ShowWindow(hwnd, 9);
                Assert.False(IsIconic(hwnd));
                Assert.True(IsZoomed(hwnd));
                AssertMonitor(hwnd, monitor.Handle, work);

                NativeWindowChrome.ToggleMaximize(hwnd);
                Assert.False(IsZoomed(hwnd));
            }
        }
        finally
        {
            if (window is not null)
            {
                window.Dispose();
            }
            else
            {
                _ = DestroyWindow(hwnd);
            }
        }
        GC.KeepAlive(callback);
    }

    [WindowsNativeFact]
    public void WindowsDirect3DWindowCanPresentTransparentAndOpaqueFrames()
    {
        Assert.True(GetSystemMetrics(80) > 0, "A Windows desktop is required for native presentation tests.");
        GlfwWindowing.RegisterPlatform();
        using var window = Window.Create(WindowOptions.Default with
        {
            Title = "Kazeterm transparency test", Size = new Vector2D<int>(320, 240), API = GraphicsAPI.None,
            WindowBorder = WindowBorder.Resizable, IsVisible = false, TransparentFramebuffer = true
        });
        window.Initialize();
        var hwnd = window.Native?.Win32.GetValueOrDefault().Hwnd ?? 0;
        Assert.NotEqual(0, hwnd);
        NativeWindowChrome.HideSystemCaption(hwnd);
        var transparency = new NativeWindowTransparency();
        transparency.PrepareWindows(hwnd);
        using var renderer = new Kaze.Rendering.D3D12SurfaceRenderer(hwnd, 320, 240);
        Assert.True(renderer.SupportsTransparency);
        Assert.True(renderer.SupportsDirectCanvas);
        transparency.Apply(hwnd, true, true);
        Assert.True(renderer.Draw(320, 240, gpuCanvas =>
        {
            gpuCanvas.Clear(SkiaSharp.SKColors.Transparent);
            using var paint = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.CornflowerBlue };
            gpuCanvas.DrawRect(10, 10, 100, 40, paint);
        }));
        Assert.True(renderer.Draw(400, 280, gpuCanvas => gpuCanvas.Clear(SkiaSharp.SKColors.Black)));
        Assert.True(renderer.Draw(320, 240, gpuCanvas => gpuCanvas.Clear(SkiaSharp.SKColors.Black)));
        using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(320, 240, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Premul));
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        canvas.Clear(SkiaSharp.SKColors.Transparent);
        renderer.Draw(bitmap, 320, 240);
        canvas.Clear(SkiaSharp.SKColors.Black);
        renderer.Draw(bitmap, 320, 240);
        renderer.Draw(bitmap, 320, 240);
        window.IsVisible = true;
        Assert.True(window.IsVisible);
        transparency.Apply(hwnd, false, false);
    }

    [WindowsNativeFact]
    public void WindowsDirect3DSelectionStaysVisibleAcrossRepeatedFrames()
    {
        Assert.True(GetSystemMetrics(80) > 0, "A Windows desktop is required for native presentation tests.");
        GlfwWindowing.RegisterPlatform();
        using var window = Window.Create(WindowOptions.Default with
        {
            Title = "Kazeterm selection presentation test", Size = new Vector2D<int>(320, 240), API = GraphicsAPI.None,
            WindowBorder = WindowBorder.Resizable, IsVisible = false, TransparentFramebuffer = true
        });
        window.Initialize();
        var hwnd = window.Native?.Win32.GetValueOrDefault().Hwnd ?? 0;
        Assert.NotEqual(0, hwnd);
        NativeWindowChrome.HideSystemCaption(hwnd);
        var framebuffer = window.FramebufferSize;
        using var renderer = new D3D12SurfaceRenderer(hwnd, framebuffer.X, framebuffer.Y);
        Assert.True(renderer.SupportsDirectCanvas);
        var buffer = new TerminalBuffer(40, 10);
        buffer.Write("commit abcdef1234 message\r\nAuthor: fallenwood\r\nDate: today\r\n\r\n    visible output");
        using var view = new TerminalView(15);
        Assert.Equal("abcdef1234", view.WordAt(buffer, (9, 0)));
        var palette = new TerminalPalette(SkiaSharp.SKColors.White, SkiaSharp.SKColors.Black, SkiaSharp.SKColors.Blue, SkiaSharp.SKColors.Black);
        void Draw()
        {
            view.SetHints([], string.Empty);
            view.SetMatches([], -1);
            view.SetCustomShader(null);
            Assert.True(renderer.Draw(framebuffer.X, framebuffer.Y, canvas =>
            {
                var save = canvas.Save();
                canvas.Clear(SkiaSharp.SKColors.White);
                canvas.Scale(framebuffer.X / 320f, framebuffer.Y / 240f);
                // A nested component must not leave a scaled state on a reusable GPU surface.
                canvas.Save();
                view.Draw(canvas, buffer, new SkiaSharp.SKRect(12, 50, 308, 228), palette, true, false);
                canvas.RestoreToCount(save);
            }));
        }
        Draw();
        window.IsVisible = true;
        for (var frame = 0; frame < 4; frame++)
        {
            window.DoEvents();
            Draw();
            Thread.Sleep(100);
        }
        var first = CaptureWindow(hwnd);
        Assert.True(first.Dark > 100, $"Expected terminal text in the native frame; got {first.Dark} dark pixels.");
        Assert.True(first.Blue > 30, $"Expected selected text in the native frame; got {first.Blue} blue pixels.");
        for (var frame = 0; frame < 8; frame++)
        {
            window.DoEvents();
            Draw();
            Thread.Sleep(65);
            var current = CaptureWindow(hwnd);
            Assert.Equal(first.Dark, current.Dark);
            Assert.Equal(first.Blue, current.Blue);
            Assert.Equal(first.Pixels, current.Pixels);
        }
    }

    private static (int Dark, int Blue, byte[] Pixels) CaptureWindow(nint hwnd)
    {
        Assert.True(GetWindowRect(hwnd, out var bounds));
        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        var dc = GetDC(hwnd);
        Assert.NotEqual(0, dc);
        var memory = CreateCompatibleDC(dc);
        var bitmap = CreateCompatibleBitmap(dc, width, height);
        var previous = SelectObject(memory, bitmap);
        try
        {
            Assert.True(PrintWindow(hwnd, memory, 2));
            var pixels = new byte[width * height * 4];
            var header = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            Assert.Equal(height, GetDIBits(memory, bitmap, 0, (uint)height, pixels, ref header, 0));
            var dark = 0;
            var blue = 0;
            var region = new List<byte>();
            for (var y = 45; y < height - 10; y++)
            for (var x = 10; x < width - 10; x++)
            {
                var index = (y * width + x) * 4;
                if (pixels[index] < 100 && pixels[index + 1] < 100 && pixels[index + 2] < 100) dark++;
                if (pixels[index] > 150 && pixels[index + 1] < 180 && pixels[index + 2] < 180) blue++;
                region.AddRange(pixels.AsSpan(index, 4));
            }
            return (dark, blue, region.ToArray());
        }
        finally
        {
            SelectObject(memory, previous);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(hwnd, dc);
        }
    }

    [WindowsNativeFact(wgpu: true)]
    public void WindowsWgpuUsesDirectCompositionWhenItCannotPresentAlpha()
    {
        Assert.True(GetSystemMetrics(80) > 0, "A Windows desktop is required for native presentation tests.");
        GlfwWindowing.RegisterPlatform();
        using var window = Window.Create(WindowOptions.Default with
        {
            Title = "Kazeterm wgpu transparency test", Size = new Vector2D<int>(320, 240), API = GraphicsAPI.None,
            WindowBorder = WindowBorder.Resizable, IsVisible = false, TransparentFramebuffer = true
        });
        window.Initialize();
        var hwnd = window.Native?.Win32.GetValueOrDefault().Hwnd ?? 0;
        Assert.NotEqual(0, hwnd);
        NativeWindowChrome.HideSystemCaption(hwnd);
        new NativeWindowTransparency().PrepareWindows(hwnd);
        using var wgpu = new WgpuSurfaceRenderer(window);
        var supportsTransparency = wgpu.SupportsTransparency;
        if (string.Equals(Environment.GetEnvironmentVariable("KAZE_TEST_NATIVE_WGPU"), "1", StringComparison.Ordinal))
        {
            using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(320, 240, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Premul));
            wgpu.Draw(bitmap, 320, 240);
        }
        using var actual = Application.EnsureWindowsTransparencyRenderer(wgpu, hwnd, 320, 240);
        if (!supportsTransparency) Assert.IsType<D3D12SurfaceRenderer>(actual);
        else Assert.Same(wgpu, actual);
        Assert.True(actual.SupportsTransparency);
    }

    [Theory]
    [InlineData(false, "1", "1", false, "Native Windows integration tests require Windows.")]
    [InlineData(true, null, null, false, "Set KAZE_TEST_NATIVE_WINDOWS=1 to run native Windows integration tests.")]
    [InlineData(true, "0", null, false, "Set KAZE_TEST_NATIVE_WINDOWS=1 to run native Windows integration tests.")]
    [InlineData(true, "1", null, false, null)]
    [InlineData(true, null, "1", true, null)]
    [InlineData(true, null, "1", false, "Set KAZE_TEST_NATIVE_WINDOWS=1 to run native Windows integration tests.")]
    [InlineData(true, "1", "0", true, null)]
    public void NativeWindowsIntegrationTestsAreOptIn(bool windows, string? native, string? wgpu, bool wgpuTest, string? skipReason)
    {
        Assert.Equal(skipReason, WindowsNativeTest.SkipReason(windows, native, wgpu, wgpuTest));
    }

    private static void AssertBounds(NativeWindowChrome.NativeRect monitor, NativeWindowChrome.NativeRect work, int x, int y, int width, int height)
    {
        var (position, size) = NativeWindowChrome.MaximizeBounds(monitor, work);
        Assert.Equal((x, y), (position.X, position.Y));
        Assert.Equal((width, height), (size.X, size.Y));
    }

    private static void AssertMonitor(nint hwnd, nint monitor, NativeWindowChrome.NativeRect work)
    {
        Assert.Equal(monitor, MonitorFromWindow(hwnd, 2));
        Assert.True(GetWindowRect(hwnd, out var bounds));
        Assert.Equal((work.Left, work.Top, work.Right, work.Bottom), (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, ImageSize;
        public int XPixelsPerMeter, YPixelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeWindowChrome.NativeRect Monitor;
        public NativeWindowChrome.NativeRect Work;
        public int Flags;
    }

    private delegate bool MonitorCallback(nint monitor, nint dc, nint rect, nint data);

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint extendedStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out NativeWindowChrome.NativeRect rect);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint dc);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(nint hwnd, nint dc, uint flags);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint value);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint value);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, [Out] byte[] pixels, ref BitmapInfo info, uint usage);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, int flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
}
