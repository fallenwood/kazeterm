namespace Kaze;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Silk.NET.GLFW;

internal static unsafe class WaylandWindowMove
{
    private static readonly object Gate = new();
    private static nint library;
    private static nint display;
    private static nint registry;
    private static nint seat;
    private static nint pointer;
    private static uint seatName;
    private static nint registryListener;
    private static nint seatListener;
    private static nint pointerListener;
    private static nint registryInterface;
    private static nint seatInterface;
    private static nint pointerInterface;
    private static nint getPlatform;
    private static nint getWindow;
    private static nint getDisplay;
    private static nint marshal;
    private static nint addListener;
    private static nint getInterface;
    private static nint roundtrip;
    private static nint flush;
    private static uint serial;
    private static uint movedSerial;
    private static bool pressed;

    internal static bool IsWayland(nint window) => window != 0 && IsBackendWayland() && GetWindow(window) != 0;

    internal static bool HasSeat => seat != 0 && pointer != 0;

    internal static bool HasPointerCallbacks
    {
        get
        {
            if (pointerListener == 0) return false;
            for (var index = 0; index < 11; index++)
                if (*(nint*)(pointerListener + index * nint.Size) == 0) return false;
            return true;
        }
    }

    internal static void Initialize(nint window)
    {
        if (!OperatingSystem.IsLinux() || window == 0 || nint.Size != 8 || !IsBackendWayland()) return;
        lock (Gate)
        {
            if (registry != 0) return;
            var api = Glfw.GetApi();
            if (!api.Context.TryGetProcAddress("glfwGetWaylandWindow", out getWindow)
                || !api.Context.TryGetProcAddress("glfwGetWaylandDisplay", out getDisplay)
                || GetWindow(window) == 0
                || !NativeLibrary.TryLoad("libwayland-client.so.0", out library)) return;
            display = ((delegate* unmanaged[Cdecl]<nint>)getDisplay)();
            if (display == 0) return;
            marshal = NativeLibrary.GetExport(library, "wl_proxy_marshal_flags");
            addListener = NativeLibrary.GetExport(library, "wl_proxy_add_listener");
            getInterface = NativeLibrary.GetExport(library, "wl_proxy_get_interface");
            roundtrip = NativeLibrary.GetExport(library, "wl_display_roundtrip");
            flush = NativeLibrary.GetExport(library, "wl_display_flush");
            registryInterface = NativeLibrary.GetExport(library, "wl_registry_interface");
            seatInterface = NativeLibrary.GetExport(library, "wl_seat_interface");
            pointerInterface = NativeLibrary.GetExport(library, "wl_pointer_interface");
            registryListener = AllocateCallbacks(&RegistryGlobal, &RegistryRemove);
            seatListener = AllocateCallbacks(&SeatCapabilities, &SeatName);
            pointerListener = AllocatePointerCallbacks();
            registry = MarshalProxy(display, 1, registryInterface, 1, 0);
            if (registry == 0 || Listen(registry, registryListener) != 0) return;
            ((delegate* unmanaged[Cdecl]<nint, int>)roundtrip)(display);
            ((delegate* unmanaged[Cdecl]<nint, int>)roundtrip)(display);
            ((delegate* unmanaged[Cdecl]<nint, int>)roundtrip)(display);
        }
    }

    internal static bool BeginMove(nint window)
        => BeginInteraction(window, 5, 0);

    internal static bool BeginResize(nint window, NativeWindowChrome.ResizeEdge edge)
        => edge switch
        {
            NativeWindowChrome.ResizeEdge.Top => BeginInteraction(window, 4, 1),
            NativeWindowChrome.ResizeEdge.Bottom => BeginInteraction(window, 4, 2),
            NativeWindowChrome.ResizeEdge.Left => BeginInteraction(window, 4, 4),
            NativeWindowChrome.ResizeEdge.TopLeft => BeginInteraction(window, 4, 5),
            NativeWindowChrome.ResizeEdge.BottomLeft => BeginInteraction(window, 4, 6),
            NativeWindowChrome.ResizeEdge.Right => BeginInteraction(window, 4, 8),
            NativeWindowChrome.ResizeEdge.TopRight => BeginInteraction(window, 4, 9),
            NativeWindowChrome.ResizeEdge.BottomRight => BeginInteraction(window, 4, 10),
            _ => false
        };

    private static bool BeginInteraction(nint window, uint opcode, uint edge)
    {
        if (window == 0 || nint.Size != 8 || !IsWayland(window)) return false;
        lock (Gate)
        {
            if (seat == 0 || !pressed || serial == 0 || serial == movedSerial) return false;
            var toplevel = Toplevel(window);
            if (toplevel == 0) return false;
            if (opcode == 5) MarshalProxy(toplevel, opcode, 0, 0, 0, seat, (nint)serial);
            else MarshalProxy(toplevel, opcode, 0, 0, 0, seat, (nint)serial, (nint)edge);
            movedSerial = serial;
            ((delegate* unmanaged[Cdecl]<nint, int>)flush)(display);
            return true;
        }
    }

    internal static nint Toplevel(nint window)
    {
        if (window == 0 || nint.Size != 8) return 0;
        var surface = GetWindow(window);
        if (surface == 0) return 0;
        // GLFW 3.4 exposes wl_surface but not xdg_toplevel. Locate the surface in its window struct;
        // xdg_surface, xdg_toplevel and decoration follow the pending state and egl handle on 64-bit platforms.
        for (var offset = 0x280; offset <= 0x400; offset += nint.Size)
        {
            if (*(nint*)(window + offset) != surface) continue;
            var candidate = *(nint*)(window + offset + 0x38);
            return candidate != 0 && InterfaceName(candidate) == "xdg_toplevel" ? candidate : 0;
        }
        return 0;
    }

    private static nint GetWindow(nint window)
    {
        if (getWindow == 0 && (!OperatingSystem.IsLinux() || !Glfw.GetApi().Context.TryGetProcAddress("glfwGetWaylandWindow", out getWindow))) return 0;
        return ((delegate* unmanaged[Cdecl]<nint, nint>)getWindow)(window);
    }

    private static bool IsBackendWayland()
    {
        if (getPlatform == 0 && (!OperatingSystem.IsLinux() || !Glfw.GetApi().Context.TryGetProcAddress("glfwGetPlatform", out getPlatform))) return false;
        return ((delegate* unmanaged[Cdecl]<int>)getPlatform)() == 0x00060003;
    }

    private static string? InterfaceName(nint proxy)
    {
        if (getInterface == 0 && NativeLibrary.TryLoad("libwayland-client.so.0", out var handle))
            getInterface = NativeLibrary.GetExport(handle, "wl_proxy_get_interface");
        if (getInterface == 0) return null;
        var value = ((delegate* unmanaged[Cdecl]<nint, nint>)getInterface)(proxy);
        return value == 0 ? null : Marshal.PtrToStringUTF8(*(nint*)value);
    }

    private static nint AllocateCallbacks(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, uint, void> global, delegate* unmanaged[Cdecl]<nint, nint, uint, void> remove)
    {
        var callbacks = Marshal.AllocHGlobal(2 * nint.Size);
        *(nint*)callbacks = (nint)global;
        *(nint*)(callbacks + nint.Size) = (nint)remove;
        return callbacks;
    }

    private static nint AllocateCallbacks(delegate* unmanaged[Cdecl]<nint, nint, uint, void> capabilities, delegate* unmanaged[Cdecl]<nint, nint, nint, void> name)
    {
        var callbacks = Marshal.AllocHGlobal(2 * nint.Size);
        *(nint*)callbacks = (nint)capabilities;
        *(nint*)(callbacks + nint.Size) = (nint)name;
        return callbacks;
    }

    private static nint AllocatePointerCallbacks()
    {
        var callbacks = Marshal.AllocHGlobal(11 * nint.Size);
        var table = new Span<nint>((void*)callbacks, 11);
        table.Fill((nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, nint, nint, void>)&IgnorePointerEvent);
        table[3] = (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, uint, uint, void>)&PointerButton;
        return callbacks;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RegistryGlobal(nint data, nint current, uint name, nint interfaceName, uint version)
    {
        if (seat != 0 || Marshal.PtrToStringUTF8(interfaceName) != "wl_seat") return;
        seatName = name;
        seat = MarshalProxy(current, 0, seatInterface, Math.Min(7u, version), 0, (nint)name, interfaceName, (nint)Math.Min(7u, version));
        if (seat != 0) Listen(seat, seatListener);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RegistryRemove(nint data, nint current, uint name)
    {
        if (seat == 0 || name != seatName) return;
        seat = pointer = 0;
        pressed = false;
        serial = movedSerial = 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SeatCapabilities(nint data, nint current, uint capabilities)
    {
        if (pointer != 0 || (capabilities & 1) == 0) return;
        pointer = MarshalProxy(current, 0, pointerInterface, 1, 0);
        if (pointer != 0) Listen(pointer, pointerListener);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SeatName(nint data, nint current, nint name) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void IgnorePointerEvent(nint data, nint current, nint first, nint second, nint third, nint fourth) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerButton(nint data, nint current, uint eventSerial, uint time, uint button, uint state)
    {
        if (button != 0x110) return;
        serial = eventSerial;
        pressed = state == 1;
    }

    private static int Listen(nint proxy, nint listener)
        => ((delegate* unmanaged[Cdecl]<nint, nint, nint, int>)addListener)(proxy, listener, 0);

    private static nint MarshalProxy(nint proxy, uint opcode, nint type, uint version, uint flags, nint first = 0, nint second = 0, nint third = 0)
        => ((delegate* unmanaged[Cdecl]<nint, uint, nint, uint, uint, nint, nint, nint, nint>)marshal)(proxy, opcode, type, version, flags, first, second, third);
}
