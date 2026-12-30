namespace Kaze;

using System.Runtime.InteropServices;
using Microsoft.Win32;

internal sealed class NativeWindowTransparency
{
    private const int GwlExStyle = -20;
    private const nint WsExNoRedirectionBitmap = 0x00200000;
    private const int AccentDisabled = 0;
    private const int AccentTransparent = 2;
    private const int AccentAcrylic = 4;
    private const int AccentGradient = 2;
    private const uint AcrylicAlpha = 0x01000000;
    private nint macWindow;
    private nint macBlur;
    private bool? appliedTransparency;
    private bool? appliedBlur;
    private bool windowsAccentUnavailable;
    private bool windowsTransparencyEnabled = true;
    private long windowsTransparencyChecked = long.MinValue;
    private (int State, int Flags, uint Color)? appliedWindowsPolicy;
    private (nint Display, nint Window, bool Blur)? appliedX11Blur;

    internal bool WindowsBlurDisabled => OperatingSystem.IsWindows() && !this.WindowsTransparencyEnabled();

    internal void PrepareWindows(nint window)
    {
        if (!OperatingSystem.IsWindows() || window == 0) return;
        var style = GetWindowLongPtr(window, GwlExStyle);
        _ = SetWindowLongPtr(window, GwlExStyle, style | WsExNoRedirectionBitmap);
    }

    internal void Apply(nint window, bool transparent, bool blur)
    {
        if (window == 0) return;
        if (OperatingSystem.IsWindows())
        {
            var policy = WindowsPolicy(transparent, blur, !this.WindowsBlurDisabled);
            if (this.appliedWindowsPolicy == policy) return;
            this.appliedWindowsPolicy = policy;
            if (SetWindowsAccent(window, policy))
            {
                if (policy.State == AccentAcrylic) this.windowsAccentUnavailable = false;
            }
            else if (policy.State == AccentAcrylic)
            {
                this.windowsAccentUnavailable = true;
                var fallback = WindowsPolicy(transparent, false, true);
                _ = SetWindowsAccent(window, fallback);
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            if (this.appliedTransparency == transparent && this.appliedBlur == blur) return;
            this.ApplyMac(window, transparent, blur && transparent);
        }
        this.appliedTransparency = transparent;
        this.appliedBlur = blur && transparent;
    }

    /// <summary>
    /// Applies X11 compositor background blur hints (<c>_KDE_NET_WM_BLUR_BEHIND_REGION</c>) on Linux X11 windows
    /// (supported by KWin, picom, Compton, and compatible compositors).
    /// </summary>
    internal void ApplyLinuxX11(nint x11Display, nint x11Window, bool transparent, bool blur)
    {
        if (!OperatingSystem.IsLinux() || x11Display == 0 || x11Window == 0) return;
        var enableBlur = transparent && blur;
        var next = (x11Display, x11Window, enableBlur);
        if (this.appliedX11Blur == next) return;
        this.appliedX11Blur = next;
        try
        {
            var atom = XInternAtom(x11Display, "_KDE_NET_WM_BLUR_BEHIND_REGION", false);
            if (atom == 0) return;
            if (enableBlur)
            {
                var region = 0u;
                _ = XChangeProperty(x11Display, x11Window, atom, 6 /* XA_CARDINAL */, 32, 0 /* PropModeReplace */, ref region, 1);
            }
            else
            {
                _ = XDeleteProperty(x11Display, x11Window, atom);
            }
            _ = XFlush(x11Display);
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    internal bool WindowsBlurUnavailable => this.WindowsBlurDisabled || this.windowsAccentUnavailable;

    internal static (int State, int Flags, uint Color) WindowsPolicy(bool transparent, bool blur, bool systemTransparency)
    {
        if (!transparent) return (AccentDisabled, 0, 0);
        if (blur && systemTransparency) return (AccentAcrylic, 0, AcrylicAlpha);
        return (AccentTransparent, AccentGradient, 0);
    }

    private bool WindowsTransparencyEnabled()
    {
        if (!OperatingSystem.IsWindows()) return true;
        var now = Environment.TickCount64;
        if (this.windowsTransparencyChecked != long.MinValue && now - this.windowsTransparencyChecked < 1000) return this.windowsTransparencyEnabled;
        this.windowsTransparencyChecked = now;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            this.windowsTransparencyEnabled = key?.GetValue("EnableTransparency") is not int enabled || enabled != 0;
        }
        catch (System.Security.SecurityException) { return this.windowsTransparencyEnabled; }
        catch (IOException) { return this.windowsTransparencyEnabled; }
        return this.windowsTransparencyEnabled;
    }

    private static bool SetWindowsAccent(nint window, (int State, int Flags, uint Color) policy)
    {
        try
        {
            var accent = new AccentPolicy { State = policy.State, Flags = policy.Flags, GradientColor = policy.Color };
            var size = Marshal.SizeOf<AccentPolicy>();
            var data = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, data, false);
                var attribute = new WindowCompositionAttribute { Attribute = 19, Data = data, Size = (nuint)size };
                return SetWindowCompositionAttribute(window, ref attribute);
            }
            finally { Marshal.FreeHGlobal(data); }
        }
        catch (EntryPointNotFoundException) { return false; }
    }

    private void ApplyMac(nint window, bool transparent, bool blur)
    {
        if (this.macWindow != window)
        {
            this.macWindow = window;
            this.macBlur = 0;
        }
        var color = ObjcMessage(Class("NSColor"), Sel(transparent ? "clearColor" : "windowBackgroundColor"));
        ObjcMessage(window, Sel("setBackgroundColor:"), color);
        ObjcMessageByte(window, Sel("setOpaque:"), (byte)(transparent ? 0 : 1));
        if (blur && this.macBlur == 0) this.macBlur = CreateMacBlur(window);
        if (this.macBlur != 0) ObjcMessageByte(this.macBlur, Sel("setHidden:"), (byte)(blur ? 0 : 1));
    }

    private static nint CreateMacBlur(nint window)
    {
        var effectClass = Class("NSVisualEffectView");
        if (effectClass == 0) return 0;
        var view = ObjcMessage(window, Sel("contentView"));
        if (view == 0) return 0;
        var wrapper = ObjcMessage(ObjcMessage(Class("NSView"), Sel("alloc")), Sel("init"));
        var effect = ObjcMessage(ObjcMessage(effectClass, Sel("alloc")), Sel("init"));
        if (wrapper == 0 || effect == 0) return 0;
        var bounds = RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? ObjcMessageRectX64(view, Sel("bounds"))
            : ObjcMessageRect(view, Sel("bounds"));
        ObjcMessageRect(wrapper, Sel("setFrame:"), bounds);
        ObjcMessageRect(effect, Sel("setFrame:"), bounds);
        ObjcMessageRect(view, Sel("setFrame:"), bounds);
        ObjcMessageInt(wrapper, Sel("setAutoresizingMask:"), 18);
        ObjcMessageInt(effect, Sel("setAutoresizingMask:"), 18);
        ObjcMessageInt(view, Sel("setAutoresizingMask:"), 18);
        ObjcMessageInt(effect, Sel("setBlendingMode:"), 0);
        ObjcMessageInt(effect, Sel("setMaterial:"), 21);
        ObjcMessageInt(effect, Sel("setState:"), 1);
        ObjcMessageByte(effect, Sel("setWantsLayer:"), 1);
        ObjcMessage(wrapper, Sel("addSubview:"), effect);
        ObjcMessageView(wrapper, Sel("addSubview:positioned:relativeTo:"), view, -1, effect);
        ObjcMessage(window, Sel("setContentView:"), wrapper);
        return effect;
    }

    private static nint Class(string name)
    {
        var pointer = Marshal.StringToHGlobalAnsi(name);
        try { return objc_getClass(pointer); }
        finally { Marshal.FreeHGlobal(pointer); }
    }

    private static nint Sel(string name) => sel_registerName(name);

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int State;
        public int Flags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttribute
    {
        public int Attribute;
        public nint Data;
        public nuint Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CocoaRect
    {
        public double X, Y, Width, Height;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll", EntryPoint = "SetWindowCompositionAttribute")]
    private static extern bool SetWindowCompositionAttribute(nint window, ref WindowCompositionAttribute attribute);
    [DllImport("libX11.so.6")]
    private static extern nint XInternAtom(nint display, [MarshalAs(UnmanagedType.LPStr)] string atomName, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);
    [DllImport("libX11.so.6")]
    private static extern int XChangeProperty(nint display, nint window, nint property, nint type, int format, int mode, ref uint data, int nelements);
    [DllImport("libX11.so.6")]
    private static extern int XDeleteProperty(nint display, nint window, nint property);
    [DllImport("libX11.so.6")]
    private static extern int XFlush(nint display);
    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern nint objc_getClass(nint name);
    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern nint sel_registerName([MarshalAs(UnmanagedType.LPStr)] string name);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern nint ObjcMessage(nint receiver, nint selector);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjcMessage(nint receiver, nint selector, nint argument);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjcMessageByte(nint receiver, nint selector, byte argument);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjcMessageInt(nint receiver, nint selector, nint argument);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern CocoaRect ObjcMessageRect(nint receiver, nint selector);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend_stret")]
    private static extern CocoaRect ObjcMessageRectX64(nint receiver, nint selector);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjcMessageRect(nint receiver, nint selector, CocoaRect argument);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjcMessageView(nint receiver, nint selector, nint view, nint position, nint relative);
}
