namespace Kaze;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Silk.NET.GLFW;

internal sealed class LinuxWindowChrome : IDisposable
{
    private const string WaylandLibrary = "libwayland-client.so.0";
    private const int PointerButton = 272;
    private const int Pressed = 1;
    private const int ClientMessage = 33;
    private const int SubstructureRedirect = 1 << 20;
    private const int SubstructureNotify = 1 << 19;
    private static readonly Lazy<nint> Wayland = new(() => NativeLibrary.Load(WaylandLibrary));
    private static LinuxWindowChrome? waylandInput;
    private readonly nint display;
    private readonly nuint x11Window;
    private readonly nint toplevel;
    private readonly LinuxWindowChrome? input;
    private nint registry;
    private nint seat;
    private nint pointer;
    private uint? seatName;
    private nint registryListener;
    private nint seatListener;
    private nint pointerListener;
    private GCHandle callbackData;
    private uint? serial;
    private bool disposed;

    private LinuxWindowChrome(nint display, nuint x11Window, nint toplevel, LinuxWindowChrome? input = null)
    {
        this.display = display;
        this.x11Window = x11Window;
        this.toplevel = toplevel;
        this.input = input;
    }

    internal static LinuxWindowChrome? Create(nint glfwWindow, (nint Display, nuint Window)? x11, (nint Display, nint Surface)? wayland)
    {
        if (!OperatingSystem.IsLinux() || glfwWindow == 0)
        {
            return null;
        }

        if (x11 is { } x)
        {
            return new LinuxWindowChrome(x.Display, x.Window, 0);
        }

        if (wayland is { } w)
        {
            var toplevel = FindToplevel(glfwWindow, w.Surface);
            if (toplevel == 0)
            {
                return null;
            }

            if (waylandInput is null)
            {
                var input = new LinuxWindowChrome(w.Display, 0, 0);
                if (!input.Listen())
                {
                    input.Dispose();
                    return null;
                }

                waylandInput = input;
            }

            return waylandInput.display == w.Display ? new LinuxWindowChrome(w.Display, 0, toplevel, waylandInput) : null;
        }

        return null;
    }

    internal bool BeginMove(int x, int y) => this.BeginDrag(8, 0, x, y);

    internal bool BeginResize(NativeWindowChrome.ResizeEdge edge, int x, int y)
    {
        var direction = edge switch
        {
            NativeWindowChrome.ResizeEdge.TopLeft => 0,
            NativeWindowChrome.ResizeEdge.Top => 1,
            NativeWindowChrome.ResizeEdge.TopRight => 2,
            NativeWindowChrome.ResizeEdge.Right => 3,
            NativeWindowChrome.ResizeEdge.BottomRight => 4,
            NativeWindowChrome.ResizeEdge.Bottom => 5,
            NativeWindowChrome.ResizeEdge.BottomLeft => 6,
            NativeWindowChrome.ResizeEdge.Left => 7,
            _ => -1
        };
        return direction >= 0 && this.BeginDrag(direction, 1, x, y);
    }

    private unsafe bool BeginDrag(int direction, int action, int x, int y)
    {
        if (this.toplevel != 0)
        {
            var input = this.input;
            if (input is null || input.seat == 0 || input.serial is not { } current)
            {
                return false;
            }

            if (action == 0)
            {
                WaylandMove(this.toplevel, 5, input.seat, current);
            }
            else
            {
                WaylandResize(this.toplevel, 6, input.seat, current, (uint)WaylandEdge(direction));
            }

            WaylandFlush(this.display);
            return true;
        }

        if (this.display == 0 || this.x11Window == 0)
        {
            return false;
        }

        var atom = XInternAtom(this.display, "_NET_WM_MOVERESIZE", 0);
        if (atom == 0)
        {
            return false;
        }

        var root = XDefaultRootWindow(this.display);
        var message = Marshal.AllocHGlobal(192);
        try
        {
            new Span<byte>((void*)message, 192).Clear();
            Marshal.WriteInt32(message, ClientMessage);
            Marshal.WriteInt32(message, 16, 1);
            Marshal.WriteIntPtr(message, 24, this.display);
            Marshal.WriteIntPtr(message, 32, (nint)this.x11Window);
            Marshal.WriteIntPtr(message, 40, (nint)atom);
            Marshal.WriteInt32(message, 48, 32);
            Marshal.WriteIntPtr(message, 56, x);
            Marshal.WriteIntPtr(message, 64, y);
            Marshal.WriteIntPtr(message, 72, direction);
            Marshal.WriteIntPtr(message, 80, 1);
            Marshal.WriteIntPtr(message, 88, 1);
            var sent = XSendEvent(this.display, root, 0, SubstructureRedirect | SubstructureNotify, message) != 0;
            XFlush(this.display);
            return sent;
        }
        finally
        {
            Marshal.FreeHGlobal(message);
        }
    }

    private static nint FindToplevel(nint window, nint surface)
    {
        Glfw.GetApi().GetVersion(out var major, out var minor, out _);
        if (major != 3 || minor != 4 || surface == 0 || WaylandUserData(surface) != window)
        {
            return 0;
        }

        // GLFW 3.4 exposes wl_surface but not xdg_toplevel. Its surface listener's user data is the GLFW window;
        // the xdg struct follows the surface, callback, egl and pending structs (56 bytes on 64-bit Linux).
        // Locate the public surface within the window and validate the toplevel interface before using it.
        for (var offset = 0; offset <= 0x400; offset += nint.Size)
        {
            if (Marshal.ReadIntPtr(window, offset) != surface)
            {
                continue;
            }

            var toplevel = Marshal.ReadIntPtr(window, offset + 7 * nint.Size);
            if (toplevel != 0 && WaylandInterface(toplevel) is var interfaceType && interfaceType != 0 &&
                Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(interfaceType)) == "xdg_toplevel")
            {
                return toplevel;
            }
        }

        return 0;
    }

    internal static int WaylandEdge(int x11Direction) => x11Direction switch
    {
        0 => 5, 1 => 1, 2 => 9, 3 => 8, 4 => 10, 5 => 2, 6 => 6, 7 => 4, _ => 0
    };

    private unsafe bool Listen()
    {
        var registryInterface = NativeLibrary.GetExport(Wayland.Value, "wl_registry_interface");
        this.callbackData = GCHandle.Alloc(this);
        this.registry = WaylandRegistry(this.display, 1, registryInterface, 1, 0, 0);
        if (this.registry == 0)
        {
            return false;
        }

        this.registryListener = AllocateListener(2, (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, uint, void>)&Global, (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&GlobalRemove);
        this.seatListener = AllocateListener(2, (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&Capabilities, 0);
        this.pointerListener = AllocateListener(9, 0, 0, 0, (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, uint, uint, void>)&Button);
        if (WaylandListener(this.registry, this.registryListener, GCHandle.ToIntPtr(this.callbackData)) != 0)
        {
            return false;
        }

        WaylandRoundtrip(this.display);
        WaylandRoundtrip(this.display);
        WaylandFlush(this.display);
        return true;
    }

    private static nint AllocateListener(int count, params nint[] callbacks)
    {
        var listener = Marshal.AllocHGlobal(count * nint.Size);
        for (var index = 0; index < count; index++)
        {
            Marshal.WriteIntPtr(listener, index * nint.Size, index < callbacks.Length ? callbacks[index] : 0);
        }

        return listener;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Global(nint data, nint registry, uint name, nint interfaceName, uint version)
    {
        if (Marshal.PtrToStringUTF8(interfaceName) != "wl_seat")
        {
            return;
        }

        var chrome = (LinuxWindowChrome)GCHandle.FromIntPtr(data).Target!;
        if (chrome.seat != 0)
        {
            return;
        }

        var seatInterface = NativeLibrary.GetExport(Wayland.Value, "wl_seat_interface");
        chrome.seat = WaylandSeat(registry, 0, seatInterface, 1, 0, name, "wl_seat", 1, 0);
        if (chrome.seat != 0)
        {
            chrome.seatName = name;
            WaylandListener(chrome.seat, chrome.seatListener, data);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void GlobalRemove(nint data, nint registry, uint name)
    {
        var chrome = (LinuxWindowChrome)GCHandle.FromIntPtr(data).Target!;
        if (chrome.seatName == name)
        {
            if (chrome.pointer != 0)
            {
                WaylandDestroy(chrome.pointer);
            }
            if (chrome.seat != 0)
            {
                WaylandDestroy(chrome.seat);
            }
            chrome.pointer = chrome.seat = 0;
            chrome.seatName = null;
            chrome.serial = null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Capabilities(nint data, nint seat, uint capabilities)
    {
        var chrome = (LinuxWindowChrome)GCHandle.FromIntPtr(data).Target!;
        if ((capabilities & 1) != 0 && chrome.pointer == 0)
        {
            var pointerInterface = NativeLibrary.GetExport(Wayland.Value, "wl_pointer_interface");
            chrome.pointer = WaylandPointer(seat, 0, pointerInterface, 1, 0, 0);
            if (chrome.pointer != 0)
            {
                WaylandListener(chrome.pointer, chrome.pointerListener, data);
            }
        }
        else if ((capabilities & 1) == 0 && chrome.pointer != 0)
        {
            WaylandDestroy(chrome.pointer);
            chrome.pointer = 0;
            chrome.serial = null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Button(nint data, nint pointer, uint serial, uint time, uint button, uint state)
    {
        if (button == PointerButton)
        {
            var chrome = (LinuxWindowChrome)GCHandle.FromIntPtr(data).Target!;
            chrome.serial = state == Pressed ? serial : null;
        }
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        if (this.pointer != 0)
        {
            WaylandDestroy(this.pointer);
        }
        if (this.seat != 0)
        {
            WaylandDestroy(this.seat);
        }
        if (this.registry != 0)
        {
            WaylandDestroy(this.registry);
        }
        if (this.pointerListener != 0)
        {
            Marshal.FreeHGlobal(this.pointerListener);
        }
        if (this.seatListener != 0)
        {
            Marshal.FreeHGlobal(this.seatListener);
        }
        if (this.registryListener != 0)
        {
            Marshal.FreeHGlobal(this.registryListener);
        }
        if (this.callbackData.IsAllocated)
        {
            this.callbackData.Free();
        }
    }

    [DllImport(WaylandLibrary, EntryPoint = "wl_proxy_get_user_data")]
    private static extern nint WaylandUserData(nint proxy);

    [DllImport(WaylandLibrary, EntryPoint = "wl_proxy_get_interface")]
    private static extern nint WaylandInterface(nint proxy);

    [DllImport(WaylandLibrary, EntryPoint = "wl_proxy_marshal_flags")]
    private static extern nint WaylandRegistry(nint proxy, uint opcode, nint interfaceType, uint version, uint flags, nint newId);

    [DllImport(WaylandLibrary, EntryPoint = "wl_proxy_marshal_flags")]
    private static extern nint WaylandSeat(nint proxy, uint opcode, nint interfaceType, uint version, uint flags, uint name, [MarshalAs(UnmanagedType.LPUTF8Str)] string interfaceName, uint requestedVersion, nint newId);

    [DllImport(WaylandLibrary, EntryPoint = "wl_proxy_marshal_flags")]
    private static extern nint WaylandPointer(nint proxy, uint opcode, nint interfaceType, uint version, uint flags, nint newId);

    [DllImport(WaylandLibrary, EntryPoint = "wl_proxy_add_listener")]
    private static extern int WaylandListener(nint proxy, nint listener, nint data);

    [DllImport(WaylandLibrary, EntryPoint = "wl_proxy_marshal")]
    private static extern void WaylandMove(nint proxy, uint opcode, nint seat, uint serial);

    [DllImport(WaylandLibrary, EntryPoint = "wl_proxy_marshal")]
    private static extern void WaylandResize(nint proxy, uint opcode, nint seat, uint serial, uint edge);

    [DllImport(WaylandLibrary, EntryPoint = "wl_proxy_destroy")]
    private static extern void WaylandDestroy(nint proxy);

    [DllImport(WaylandLibrary, EntryPoint = "wl_display_roundtrip")]
    private static extern int WaylandRoundtrip(nint display);

    [DllImport(WaylandLibrary, EntryPoint = "wl_display_flush")]
    private static extern int WaylandFlush(nint display);

    [DllImport("libX11.so.6", EntryPoint = "XInternAtom")]
    private static extern nuint XInternAtom(nint display, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int onlyIfExists);

    [DllImport("libX11.so.6", EntryPoint = "XDefaultRootWindow")]
    private static extern nuint XDefaultRootWindow(nint display);

    [DllImport("libX11.so.6", EntryPoint = "XSendEvent")]
    private static extern int XSendEvent(nint display, nuint window, int propagate, nint mask, nint message);

    [DllImport("libX11.so.6", EntryPoint = "XFlush")]
    private static extern int XFlush(nint display);
}
