namespace Kaze;

using System.Runtime.InteropServices;
using Silk.NET.GLFW;

internal static class NativeWindowChrome
{
    private const int GwlStyle = -16;
    private const nint WsCaption = 0x00C00000;
    private const nint WsThickFrame = 0x00040000;
    private const nint WsMinimizeBox = 0x00020000;
    private const nint WsMaximizeBox = 0x00010000;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpFrameChanged = 0x0020;
    private const int MonitorDefaultToNull = 0;
    private const int MonitorDefaultToNearest = 2;
    private const uint WmNcPaint = 0x0085;
    private const uint WmNcCalcSize = 0x0083;
    private const uint WmNclButtonDown = 0x00A1;
    private const int SmCxSizeFrame = 32;
    private const int SmCxPaddedBorder = 92;
    private const nint HtClient = 1;
    private const nint HtCaption = 2;
    // GLFW 3.4's GLFW_WAYLAND_LIBDECOR hint is absent from Silk.NET's InitHint enum.
    private const InitHint WaylandLibdecor = (InitHint)0x00053001;
    private const int WaylandAppId = 0x00026001;
    internal const string LinuxApplicationId = "kazeterm";

    internal enum ResizeEdge
    {
        None = 0, Left = 10, Right = 11, Top = 12, TopLeft = 13, TopRight = 14, Bottom = 15, BottomLeft = 16, BottomRight = 17
    }

    internal sealed class WindowMonitor
    {
        private nint maximized;

        internal void PositionChanged(nint hwnd)
        {
            if (IsIconic(hwnd) || !IsZoomed(hwnd))
            {
                return;
            }

            var visible = VisibleMonitor(hwnd);
            if (visible != 0)
            {
                this.maximized = visible;
            }
        }

        internal nint Find(nint hwnd, nint proposed = 0)
        {
            var minimized = IsIconic(hwnd);
            var visible = VisibleMonitor(hwnd);
            var restored = minimized && this.maximized == 0 ? RestoredMonitor(hwnd) : 0;
            return SelectMonitor(visible, this.maximized, restored, minimized, proposed);
        }

        internal static nint SelectMonitor(nint visible, nint maximized, nint restored, bool minimized, nint proposed = 0)
        {
            if (minimized)
            {
                // Windows moves an iconic window off-screen; its nearest monitor is not necessarily its original monitor.
                return maximized != 0 ? maximized : restored != 0 ? restored : visible;
            }

            if (visible != 0 && proposed != 0)
            {
                return proposed;
            }

            return visible != 0 ? visible : maximized != 0 ? maximized : restored;
        }
    }

    internal static nint WindowStyleForFramelessWindow(nint style)
        => style & ~WsCaption | WsThickFrame | WsMinimizeBox | WsMaximizeBox;

    internal static bool HandleFrameMessage(uint message, bool useEntireClientArea, out nint result)
    {
        result = 0;
        // Keeping the proposed rectangle unchanged makes the drawable client cover the entire window.
        return useEntireClientArea && message is WmNcCalcSize or WmNcPaint;
    }

    internal static bool HandleHitTest(nint hwnd, nint line, bool useEntireClientArea, out nint result)
    {
        result = 0;
        if (!useEntireClientArea || hwnd == 0 || !GetWindowRect(hwnd, out var bounds)) return false;
        var coordinates = line.ToInt64();
        var x = unchecked((short)(coordinates & 0xffff));
        var y = unchecked((short)((coordinates >> 16) & 0xffff));
        if (x < bounds.Left || x > bounds.Right || y < bounds.Top || y > bounds.Bottom) return false;
        var border = Math.Max(6, GetSystemMetrics(SmCxSizeFrame) + GetSystemMetrics(SmCxPaddedBorder));
        var edge = HitResize(x, y, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, IsZoomed(hwnd), border);
        result = edge == ResizeEdge.None ? HtClient : (nint)edge;
        return true;
    }

    internal static ResizeEdge HitResize(float x, float y, int left, int top, int right, int bottom, bool maximized = false, int border = 6)
    {
        if (maximized || x < left || x > right || y < top || y > bottom) return ResizeEdge.None;
        border = Math.Clamp(border, 0, Math.Min((right - left) / 2, (bottom - top) / 2));
        var atLeft = x < left + border;
        var atRight = x >= right - border;
        var atTop = y < top + border;
        var atBottom = y >= bottom - border;
        return (atLeft, atRight, atTop, atBottom) switch
        {
            (true, false, true, false) => ResizeEdge.TopLeft,
            (false, true, true, false) => ResizeEdge.TopRight,
            (true, false, false, true) => ResizeEdge.BottomLeft,
            (false, true, false, true) => ResizeEdge.BottomRight,
            (true, false, false, false) => ResizeEdge.Left,
            (false, true, false, false) => ResizeEdge.Right,
            (false, false, true, false) => ResizeEdge.Top,
            (false, false, false, true) => ResizeEdge.Bottom,
            _ => ResizeEdge.None
        };
    }

    public static void HideSystemCaption(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0)
        {
            return;
        }

        var style = WindowStyleForFramelessWindow(GetWindowLongPtr(hwnd, GwlStyle));
        _ = SetWindowLongPtr(hwnd, GwlStyle, style);
        var margins = new DwmMargins(-1);
        _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);
        _ = SetWindowPos(hwnd, 0, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpFrameChanged);
    }

    internal static void ConfigureLinuxPlatform()
    {
        if (OperatingSystem.IsLinux())
        {
            // Use the compositor's decoration protocol instead of libdecor drawing its own title bar.
            Glfw.GetApi().InitHint(WaylandLibdecor, false);
        }
    }

    internal static void ConfigureLinuxWindowHints()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var glfw = Glfw.GetApi();
        glfw.Init();
        glfw.WindowHintString(WaylandAppId, LinuxApplicationId);
        glfw.WindowHintString((int)WindowHintString.X11InstanceName, LinuxApplicationId);
    }

    internal static unsafe void ConfigureLinuxWindow(nint window)
    {
        if (!OperatingSystem.IsLinux() || window == 0)
        {
            return;
        }

        var glfw = Glfw.GetApi();
        // GLFW's hidden border also disables resizing; keep it for Kazeterm's own edge controls and size limits.
        glfw.SetWindowAttrib((WindowHandle*)window, WindowAttributeSetter.Resizable, true);
        // Reapply after creation so native backends that initialize decoration lazily also honor it.
        glfw.SetWindowAttrib((WindowHandle*)window, WindowAttributeSetter.Decorated, false);
    }

    public static void Minimize(nint hwnd)
    {
        if (OperatingSystem.IsWindows() && hwnd != 0)
        {
            _ = ShowWindow(hwnd, 6);
        }
    }

    public static void ToggleMaximize(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0)
        {
            return;
        }

        if (IsZoomed(hwnd))
        {
            _ = ShowWindow(hwnd, 9);
            return;
        }

        _ = ShowWindow(hwnd, 3);
        ApplyMaximizedWorkArea(hwnd);
    }

    public static void ApplyMaximizedBounds(nint hwnd, nint minMaxInfo, WindowMonitor windowMonitor)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0 || minMaxInfo == 0)
        {
            return;
        }

        var monitorInfo = GetMonitorInfoForWindow(hwnd, windowMonitor);
        var bounds = MaximizeBounds(monitorInfo.Monitor, monitorInfo.Work);
        var info = Marshal.PtrToStructure<MinMaxInfo>(minMaxInfo);
        info.MaxPosition = bounds.Position;
        info.MaxSize = bounds.Size;
        Marshal.StructureToPtr(info, minMaxInfo, false);
    }

    internal static (NativePoint Position, NativePoint Size) MaximizeBounds(NativeRect monitor, NativeRect work)
        => (new NativePoint(work.Left - monitor.Left, work.Top - monitor.Top),
            new NativePoint(work.Right - work.Left, work.Bottom - work.Top));

    public static void EnforceMaximizedWorkArea(nint hwnd, nint windowPosition, WindowMonitor windowMonitor)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0 || windowPosition == 0 || !IsZoomed(hwnd))
        {
            return;
        }

        var position = Marshal.PtrToStructure<WindowPosition>(windowPosition);
        var bounds = new NativeRect(position.X, position.Y, position.X + position.Width, position.Y + position.Height);
        // The off-screen minimize position can arrive before Windows sets the iconic style.
        var proposed = (position.Flags & SwpNoMove) == 0 && position.Width > 0 && position.Height > 0 ? MonitorFromRect(ref bounds, MonitorDefaultToNull) : 0;
        var visible = (position.Flags & SwpNoMove) != 0 || proposed != 0;
        if (!ShouldEnforceMaximizedWorkArea(IsIconic(hwnd), IsZoomed(hwnd), position.Flags, visible))
        {
            return;
        }

        var monitorInfo = GetMonitorInfoForWindow(hwnd, windowMonitor, proposed);
        if (monitorInfo.Work.Right <= monitorInfo.Work.Left || monitorInfo.Work.Bottom <= monitorInfo.Work.Top)
        {
            return;
        }

        position.X = monitorInfo.Work.Left;
        position.Y = monitorInfo.Work.Top;
        position.Width = monitorInfo.Work.Right - monitorInfo.Work.Left;
        position.Height = monitorInfo.Work.Bottom - monitorInfo.Work.Top;
        Marshal.StructureToPtr(position, windowPosition, false);
    }

    internal static bool ShouldEnforceMaximizedWorkArea(bool minimized, bool maximized, uint flags, bool visible)
        => !minimized && maximized && (flags & (SwpNoMove | SwpNoSize)) != (SwpNoMove | SwpNoSize) && visible;

    private static nint VisibleMonitor(nint hwnd)
        => GetWindowRect(hwnd, out var bounds) ? MonitorFromRect(ref bounds, MonitorDefaultToNull) : 0;

    private static nint RestoredMonitor(nint hwnd)
    {
        var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        return GetWindowPlacement(hwnd, ref placement) ? MonitorFromRect(ref placement.NormalPosition, MonitorDefaultToNull) : 0;
    }

    private static MonitorInfo GetMonitorInfoForWindow(nint hwnd, WindowMonitor? windowMonitor = null, nint proposed = 0)
    {
        var monitor = windowMonitor?.Find(hwnd, proposed) ?? 0;
        if (monitor == 0)
        {
            monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        }

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor != 0 && GetMonitorInfo(monitor, ref info))
        {
            return info;
        }

        monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        return monitor != 0 && GetMonitorInfo(monitor, ref info) ? info : new MonitorInfo
        {
            Monitor = new NativeRect(),
            Work = new NativeRect()
        };
    }

    private static void ApplyMaximizedWorkArea(nint hwnd)
    {
        var info = GetMonitorInfoForWindow(hwnd);
        if (info.Work.Right <= info.Work.Left || info.Work.Bottom <= info.Work.Top)
        {
            return;
        }

        _ = SetWindowPos(
            hwnd,
            0,
            info.Work.Left,
            info.Work.Top,
            info.Work.Right - info.Work.Left,
            info.Work.Bottom - info.Work.Top,
            SwpNoZOrder | 0x0010);
    }

    public static void BeginMove(nint hwnd)
    {
        BeginNonClientDrag(hwnd, HtCaption);
    }

    public static void BeginResize(nint hwnd, nint hitTest)
    {
        BeginNonClientDrag(hwnd, hitTest);
    }

    private static void BeginNonClientDrag(nint hwnd, nint hitTest)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0)
        {
            return;
        }

        _ = ReleaseCapture();
        _ = SendMessage(hwnd, WmNclButtonDown, hitTest, 0);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint hwnd, ref DwmMargins margins);

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePoint
    {
        public NativePoint(int x, int y)
        {
            this.X = x;
            this.Y = y;
        }

        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        public NativeRect(int left, int top, int right, int bottom)
        {
            this.Left = left;
            this.Top = top;
            this.Right = right;
            this.Bottom = bottom;
        }

        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        public nint Window;
        public nint InsertAfter;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length;
        public int Flags;
        public int ShowCommand;
        public NativePoint MinPosition;
        public NativePoint MaxPosition;
        public NativeRect NormalPosition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DwmMargins
    {
        public DwmMargins(int value)
        {
            this.Left = value;
            this.Right = value;
            this.Top = value;
            this.Bottom = value;
        }

        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowPlacement")]
    private static extern bool GetWindowPlacement(nint hwnd, ref WindowPlacement placement);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, int flags);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromRect(ref NativeRect rect, int flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, uint message, nint word, nint line);
}
