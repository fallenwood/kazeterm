namespace Kaze;

using System.Runtime.InteropServices;

internal sealed class WindowsInputMethod : IDisposable
{
    private const int GwlWndProc = -4;
    private const uint WmImeStartComposition = 0x010D;
    private const uint WmImeEndComposition = 0x010E;
    private const uint WmGetMinMaxInfo = 0x0024;
    private const uint WmWindowPosChanging = 0x0046;
    private const uint WmWindowPosChanged = 0x0047;
    private const uint WmNcHitTest = 0x0084;
    private const uint CompositionFormPoint = 0x0002;
    private const uint CandidateFormPosition = 0x0002;

    private readonly nint windowHandle;
    private readonly nint originalWindowProcedure;
    private readonly WindowProcedure windowProcedure;
    private readonly bool useEntireClientArea;
    private readonly NativeWindowChrome.WindowMonitor windowMonitor = new();
    private Point caretPosition;
    private bool hasCaretPosition;
    private bool disposed;
    private int composing;

    private WindowsInputMethod(nint windowHandle, bool useEntireClientArea)
    {
        this.windowHandle = windowHandle;
        this.useEntireClientArea = useEntireClientArea;
        this.windowProcedure = this.OnWindowMessage;
        this.originalWindowProcedure = SetWindowLongPtr(windowHandle, GwlWndProc, Marshal.GetFunctionPointerForDelegate(this.windowProcedure));
        _ = CreateCaret(windowHandle, 0, 1, 1);
        _ = HideCaret(windowHandle);
    }

    public bool IsComposing => Volatile.Read(ref this.composing) != 0;

    public static WindowsInputMethod? TryCreate(nint windowHandle, bool useEntireClientArea = false)
        => OperatingSystem.IsWindows() && windowHandle != 0 ? new WindowsInputMethod(windowHandle, useEntireClientArea) : null;

    public void SetCaretPosition(int x, int y)
    {
        this.caretPosition = new Point(x, y);
        this.hasCaretPosition = true;
        _ = SetCaretPos(x, y);
        this.ApplyCaretPosition();
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        Volatile.Write(ref this.composing, 0);
        if (this.windowHandle != 0)
        {
            _ = DestroyCaret();
            _ = SetWindowLongPtr(this.windowHandle, GwlWndProc, this.originalWindowProcedure);
        }
    }

    private nint OnWindowMessage(nint handle, uint message, nint word, nint line)
    {
        if (NativeWindowChrome.HandleFrameMessage(message, this.useEntireClientArea, out var frameResult))
        {
            return frameResult;
        }

        if (message == WmNcHitTest && NativeWindowChrome.HandleHitTest(handle, line, this.useEntireClientArea, out var hitTest))
        {
            return hitTest;
        }

        if (message == WmImeStartComposition)
        {
            Volatile.Write(ref this.composing, 1);
            this.ApplyCaretPosition();
        }

        var result = CallWindowProc(this.originalWindowProcedure, handle, message, word, line);
        if (message == WmGetMinMaxInfo)
        {
            NativeWindowChrome.ApplyMaximizedBounds(handle, line, this.windowMonitor);
        }
        else if (message == WmWindowPosChanging)
        {
            NativeWindowChrome.EnforceMaximizedWorkArea(handle, line, this.windowMonitor);
        }
        else if (message == WmWindowPosChanged)
        {
            this.windowMonitor.PositionChanged(handle);
        }

        if (message == WmImeEndComposition)
        {
            Volatile.Write(ref this.composing, 0);
        }

        return result;
    }

    private void ApplyCaretPosition()
    {
        if (!this.hasCaretPosition)
        {
            return;
        }

        var context = ImmGetContext(this.windowHandle);
        if (context == 0)
        {
            return;
        }

        try
        {
            var composition = new CompositionForm
            {
                Style = CompositionFormPoint,
                CurrentPosition = this.caretPosition
            };
            _ = ImmSetCompositionWindow(context, ref composition);

            var candidate = new CandidateForm
            {
                Index = 0,
                Style = CandidateFormPosition,
                CurrentPosition = this.caretPosition
            };
            _ = ImmSetCandidateWindow(context, ref candidate);
        }
        finally
        {
            _ = ImmReleaseContext(this.windowHandle, context);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint WindowProcedure(nint handle, uint message, nint word, nint line);

    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionForm
    {
        public uint Style;
        public Point CurrentPosition;
        public Rect Area;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CandidateForm
    {
        public uint Index;
        public uint Style;
        public Point CurrentPosition;
        public Rect Area;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public Point(int x, int y)
        {
            this.X = x;
            this.Y = y;
        }

        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    [DllImport("user32.dll")]
    private static extern nint CallWindowProc(nint previousProcedure, nint window, uint message, nint word, nint line);

    [DllImport("user32.dll")]
    private static extern bool CreateCaret(nint window, nint bitmap, int width, int height);

    [DllImport("user32.dll")]
    private static extern bool DestroyCaret();

    [DllImport("user32.dll")]
    private static extern bool HideCaret(nint window);

    [DllImport("user32.dll")]
    private static extern bool SetCaretPos(int x, int y);

    [DllImport("imm32.dll")]
    private static extern nint ImmGetContext(nint window);

    [DllImport("imm32.dll")]
    private static extern bool ImmReleaseContext(nint window, nint context);

    [DllImport("imm32.dll")]
    private static extern bool ImmSetCompositionWindow(nint context, ref CompositionForm form);

    [DllImport("imm32.dll")]
    private static extern bool ImmSetCandidateWindow(nint context, ref CandidateForm form);
}
