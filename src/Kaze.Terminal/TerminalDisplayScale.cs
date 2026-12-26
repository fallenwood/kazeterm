namespace Kaze.Terminal;

using System.Runtime.InteropServices;
using Silk.NET.GLFW;
using Silk.NET.Windowing;

internal sealed class TerminalDisplayScale
{
    internal readonly record struct Monitor(int X, int Y, int Width, int Height, float Scale);

    private (int X, int Y, int Width, int Height, int FrameWidth, int FrameHeight)? geometry;
    internal float Scale { get; private set; } = 1;

    internal static int Dimension(int value, float scale) => Math.Max(1, (int)MathF.Ceiling(value / scale));

    internal static int Pixels(float value, float scale) => (int)MathF.Round(value * scale);

    internal static (float X, float Y) CanvasScale(int framebufferWidth, int framebufferHeight, int layoutWidth, int layoutHeight)
        => (framebufferWidth / (float)layoutWidth, framebufferHeight / (float)layoutHeight);

    private static float? ParseScale(string? value)
    {
        if (value?.EndsWith('%') == true)
        {
            return LinuxDisplayScale.ParseScale(value[..^1]) / 100;
        }

        return LinuxDisplayScale.ParseScale(value);
    }

    internal static float Calculate(int windowWidth, int windowHeight, int framebufferWidth, int framebufferHeight, float displayScale, string? configured = null)
    {
        if (ParseScale(configured) is { } value)
        {
            return Math.Clamp(value, 0.75f, 3f);
        }

        if (windowWidth <= 0 || windowHeight <= 0 || framebufferWidth <= 0 || framebufferHeight <= 0)
        {
            return 1;
        }

        var framebufferScale = MathF.Min(framebufferWidth / (float)windowWidth, framebufferHeight / (float)windowHeight);
        return LinuxDisplayScale.CalculateLayoutScale(displayScale, framebufferScale);
    }

    internal static float SelectMonitor(int x, int y, int width, int height, IReadOnlyList<Monitor> monitors)
    {
        if (monitors.Count == 0)
        {
            return 1;
        }

        var centerX = x + width / 2;
        var centerY = y + height / 2;
        var selected = monitors[0];
        var best = double.MaxValue;
        foreach (var monitor in monitors)
        {
            if (monitor.Width <= 0 || monitor.Height <= 0)
            {
                continue;
            }

            var dx = Math.Max(Math.Max(monitor.X - centerX, 0), centerX - (monitor.X + monitor.Width - 1));
            var dy = Math.Max(Math.Max(monitor.Y - centerY, 0), centerY - (monitor.Y + monitor.Height - 1));
            var distance = (double)dx * dx + (double)dy * dy;
            if (distance < best)
            {
                selected = monitor;
                best = distance;
            }
        }

        return selected.Scale;
    }

    internal void Update(int windowWidth, int windowHeight, int framebufferWidth, int framebufferHeight, float displayScale, string? configured = null)
    {
        this.Scale = Calculate(windowWidth, windowHeight, framebufferWidth, framebufferHeight, displayScale, configured);
    }

    internal void Update(IWindow window)
    {
        if (!window.IsInitialized)
        {
            return;
        }

        var position = OperatingSystem.IsLinux() && window.Native?.Wayland is not null ? (X: 0, Y: 0) : (window.Position.X, window.Position.Y);
        var size = window.Size;
        var framebuffer = window.FramebufferSize;
        var current = (position.X, position.Y, size.X, size.Y, framebuffer.X, framebuffer.Y);
        if (this.geometry == current)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            var handle = window.Native?.Win32.GetValueOrDefault().Hwnd ?? 0;
            var dpi = handle != 0 ? GetDpiForWindow(handle) : 0;
            if (dpi == 0)
            {
                return;
            }

            this.Update(size.X, size.Y, framebuffer.X, framebuffer.Y, dpi / 96f, KazeEnvironment.UiScale());
            return;
        }

        this.geometry = current;
        var displayScale = GetDisplayScale(window, position.X, position.Y, size.X, size.Y);
        if (OperatingSystem.IsLinux())
        {
            displayScale = MathF.Max(displayScale, LinuxDisplayScale.EnvironmentScale());
        }

        this.Update(size.X, size.Y, framebuffer.X, framebuffer.Y, displayScale, KazeEnvironment.UiScale());
    }

    private static unsafe float GetDisplayScale(IWindow window, int x, int y, int width, int height)
    {
        if (OperatingSystem.IsWindows())
        {
            var handle = window.Native?.Win32.GetValueOrDefault().Hwnd ?? 0;
            var dpi = handle != 0 ? GetDpiForWindow(handle) : 0;
            if (dpi > 0)
            {
                return dpi / 96f;
            }
        }

        var glfw = Glfw.GetApi();
        var monitors = glfw.GetMonitors(out var count);
        if (monitors is null || count == 0)
        {
            return 1;
        }

        var values = new List<Monitor>(count);
        for (var index = 0; index < count; index++)
        {
            var monitor = monitors[index];
            glfw.GetMonitorPos(monitor, out var left, out var top);
            var mode = glfw.GetVideoMode(monitor);
            var monitorWidth = mode is null ? 0 : mode->Width;
            var monitorHeight = mode is null ? 0 : mode->Height;
            if (monitorWidth <= 0 || monitorHeight <= 0)
            {
                glfw.GetMonitorWorkarea(monitor, out _, out _, out monitorWidth, out monitorHeight);
            }

            glfw.GetMonitorContentScale(monitor, out var scaleX, out var scaleY);
            values.Add(new Monitor(left, top, monitorWidth, monitorHeight, MathF.Max(scaleX, scaleY)));
        }

        return SelectMonitor(x, y, width, height, values);
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);
}
