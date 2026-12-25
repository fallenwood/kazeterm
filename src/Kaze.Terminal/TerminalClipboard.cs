namespace Kaze.Terminal;

using System.Runtime.InteropServices;
using Silk.NET.GLFW;
using Silk.NET.Input;
using Silk.NET.Input.Glfw;

internal static class TerminalClipboard
{
    internal static unsafe string? Read(IKeyboard? keyboard, nint window)
    {
        if (keyboard is null) return null;
        if (window == 0 || keyboard.GetType().Assembly != typeof(GlfwInput).Assembly) return keyboard.ClipboardText;
        // Silk.NET 2.23 marshals GLFW's UTF-8 clipboard as an ANSI string on read.
        var get = GlfwProvider.GLFW.Value.Context.GetProcAddress("glfwGetClipboardString");
        if (get == 0) throw new InvalidOperationException("GLFW clipboard function is unavailable.");
        var text = ((delegate* unmanaged[Cdecl]<nint, nint>)get)(window);
        return Decode(text);
    }

    internal static string? Decode(nint text) => Marshal.PtrToStringUTF8(text);

    internal static void Write(IKeyboard? keyboard, string text)
    {
        if (keyboard is not null) keyboard.ClipboardText = text;
    }
}
