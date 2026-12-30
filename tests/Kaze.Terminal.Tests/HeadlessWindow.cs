namespace Kaze.Terminal.Tests;

using System.Reflection;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Kaze.Terminal.VT;

internal static class HeadlessWindow
{
    internal static Application Application(LaunchOptions options, TerminalWindowManager? manager = null, TerminalConfiguration? configuration = null)
        => new(options, manager, configuration, Create);

    internal static IWindow Create(WindowOptions options)
    {
        var window = DispatchProxy.Create<IWindow, HeadlessWindowStub>();
        var stub = (HeadlessWindowStub)(object)window;
        stub.Title = options.Title;
        stub.Size = options.Size;
        stub.Position = options.Position;
        stub.IsVisible = options.IsVisible;
        stub.TransparentFramebuffer = options.TransparentFramebuffer;
        return window;
    }
}

public class HeadlessWindowStub : DispatchProxy
{
    public string Title { get; set; } = "";
    public Vector2D<int> Size { get; set; }
    public Vector2D<int> Position { get; set; }
    public WindowState WindowState { get; set; }
    public bool IsVisible { get; set; }
    public bool TransparentFramebuffer { get; set; }
    public bool IsClosing { get; set; }
    private event Action<bool>? focusChanged;

    public void RaiseFocus(bool focused) => this.focusChanged?.Invoke(focused);

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            return null;
        }
        if (targetMethod.Name == "add_FocusChanged") { this.focusChanged += (Action<bool>)args![0]!; return null; }
        if (targetMethod.Name == "remove_FocusChanged") { this.focusChanged -= (Action<bool>)args![0]!; return null; }

        if (targetMethod.Name.StartsWith("add_", StringComparison.Ordinal) || targetMethod.Name.StartsWith("remove_", StringComparison.Ordinal))
        {
            return null;
        }

        switch (targetMethod.Name)
        {
            case "get_Title": return this.Title;
            case "set_Title": this.Title = (string)args![0]!; return null;
            case "get_Size": return this.Size;
            case "set_Size": this.Size = (Vector2D<int>)args![0]!; return null;
            case "get_Position": return this.Position;
            case "set_Position": this.Position = (Vector2D<int>)args![0]!; return null;
            case "get_FramebufferSize": return this.Size;
            case "get_WindowState": return this.WindowState;
            case "set_WindowState": this.WindowState = (WindowState)args![0]!; return null;
            case "get_IsVisible": return this.IsVisible;
            case "set_IsVisible": this.IsVisible = (bool)args![0]!; return null;
            case "get_TransparentFramebuffer": return this.TransparentFramebuffer;
            case "get_IsClosing": return this.IsClosing;
            case "set_IsClosing": this.IsClosing = (bool)args![0]!; return null;
            case "get_IsInitialized": return false;
            case "get_Handle": return nint.Zero;
            case "get_Native": return null;
            case "Close": this.IsClosing = true; return null;
            case "Initialize": // UI tests never start a native renderer or load the window.
            case "Reset":
            case "Focus":
            case "Dispose": return null;
            default: throw new NotSupportedException(targetMethod.Name);
        }
    }
}
