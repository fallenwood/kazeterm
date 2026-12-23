namespace Kaze;

using System.Runtime.InteropServices;

internal sealed class MacInputMethod : IDisposable
{
    private readonly nint contentView;
    private readonly nint firstRectMethod;
    private readonly nint originalFirstRectImplementation;
    private readonly FirstRectCallback firstRectCallback;
    private readonly FirstRectCallback originalFirstRectCallback;
    private CocoaRect caretScreenRect;
    private bool hasCaretScreenRect;
    private bool disposed;

    private MacInputMethod(nint window)
    {
        this.contentView = ObjcMessage(window, Sel("contentView"));
        if (this.contentView == 0)
        {
            throw new InvalidOperationException("The macOS window did not expose a content view for text input.");
        }

        var viewClass = ObjectGetClass(this.contentView);
        this.firstRectMethod = ClassGetInstanceMethod(viewClass, Sel("firstRectForCharacterRange:actualRange:"));
        if (this.firstRectMethod == 0)
        {
            throw new InvalidOperationException("The macOS GLFW view does not implement NSTextInputClient.");
        }

        this.originalFirstRectImplementation = MethodGetImplementation(this.firstRectMethod);
        this.originalFirstRectCallback = Marshal.GetDelegateForFunctionPointer<FirstRectCallback>(this.originalFirstRectImplementation);
        this.firstRectCallback = this.FirstRectForCharacterRange;
        _ = MethodSetImplementation(this.firstRectMethod, Marshal.GetFunctionPointerForDelegate(this.firstRectCallback));
    }

    public bool IsComposing
        => this.contentView != 0 && ObjcMessageByte(this.contentView, Sel("hasMarkedText")) != 0;

    public static MacInputMethod? TryCreate(nint window)
    {
        if (!OperatingSystem.IsMacOS() || window == 0)
        {
            return null;
        }

        try
        {
            return new MacInputMethod(window);
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    public void SetCaretPosition(float x, float y, float height)
    {
        var bounds = ObjcMessageRect(this.contentView, Sel("bounds"));
        var viewRect = ToCocoaRect(x, y, height, bounds.Height);
        var windowRect = ObjcMessageRect(this.contentView, Sel("convertRect:toView:"), viewRect, 0);
        var window = ObjcMessage(this.contentView, Sel("window"));
        this.caretScreenRect = window == 0
            ? windowRect
            : ObjcMessageRect(window, Sel("convertRectToScreen:"), windowRect);
        this.hasCaretScreenRect = true;
    }

    public static CocoaRect ToCocoaRect(double x, double y, double height, double contentHeight)
    {
        var caretHeight = Math.Max(1, height);
        return new CocoaRect(x, contentHeight - y - caretHeight, 1, caretHeight);
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        if (this.firstRectMethod != 0 && this.originalFirstRectImplementation != 0)
        {
            _ = MethodSetImplementation(this.firstRectMethod, this.originalFirstRectImplementation);
        }
    }

    private CocoaRect FirstRectForCharacterRange(nint receiver, nint selector, CocoaRange range, nint actualRange)
    {
        if (actualRange != 0)
        {
            Marshal.StructureToPtr(range, actualRange, false);
        }

        return this.hasCaretScreenRect
            ? this.caretScreenRect
            : this.originalFirstRectCallback(receiver, selector, range, actualRange);
    }

    private static nint Sel(string name) => SelRegisterName(name);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate CocoaRect FirstRectCallback(nint receiver, nint selector, CocoaRange range, nint actualRange);

    [StructLayout(LayoutKind.Sequential)]
    internal struct CocoaRect
    {
        public CocoaRect(double x, double y, double width, double height)
        {
            this.X = x;
            this.Y = y;
            this.Width = width;
            this.Height = height;
        }

        public double X;
        public double Y;
        public double Width;
        public double Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CocoaRange
    {
        public nuint Location;
        public nuint Length;
    }

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern nint sel_registerName([MarshalAs(UnmanagedType.LPStr)] string name);

    private static nint SelRegisterName(string name) => sel_registerName(name);

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern nint object_getClass(nint value);

    private static nint ObjectGetClass(nint value) => object_getClass(value);

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern nint class_getInstanceMethod(nint type, nint selector);

    private static nint ClassGetInstanceMethod(nint type, nint selector) => class_getInstanceMethod(type, selector);

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern nint method_getImplementation(nint method);

    private static nint MethodGetImplementation(nint method) => method_getImplementation(method);

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern nint method_setImplementation(nint method, nint implementation);

    private static nint MethodSetImplementation(nint method, nint implementation) => method_setImplementation(method, implementation);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern nint ObjcMessage(nint receiver, nint selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern byte ObjcMessageByte(nint receiver, nint selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern CocoaRect ObjcMessageRect(nint receiver, nint selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern CocoaRect ObjcMessageRect(nint receiver, nint selector, CocoaRect rectangle);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern CocoaRect ObjcMessageRect(nint receiver, nint selector, CocoaRect rectangle, nint view);
}
