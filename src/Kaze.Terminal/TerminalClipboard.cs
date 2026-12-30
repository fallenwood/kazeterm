namespace Kaze.Terminal;

using System.Diagnostics;
using System.Runtime.InteropServices;
using Silk.NET.GLFW;
using Silk.NET.Input;
using Silk.NET.Input.Glfw;

internal static class TerminalClipboard
{
    private static string? inProcessPrimary;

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

    /// <summary>
    /// Writes to the X11/Wayland PRIMARY selection on Linux (via <c>wl-copy --primary</c>,
    /// <c>xclip -selection primary</c>, or <c>xsel --primary --input</c>) and keeps an in-process fallback.
    /// </summary>
    internal static void WritePrimary(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        inProcessPrimary = text;
        if (!OperatingSystem.IsLinux()) return;
        var isWayland = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
        if (isWayland && TryRunPipe("wl-copy", ["--primary"], text)) return;
        if (TryRunPipe("xclip", ["-selection", "primary", "-in"], text)) return;
        TryRunPipe("xsel", ["--primary", "--input"], text);
    }

    /// <summary>
    /// Reads the X11/Wayland PRIMARY selection on Linux, falling back to the last in-process selection
    /// or the standard clipboard if unavailable.
    /// </summary>
    internal static string? ReadPrimary(IKeyboard? keyboard, nint window)
    {
        if (OperatingSystem.IsLinux())
        {
            var isWayland = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
            if (isWayland && TryReadCommand("wl-paste", ["--primary", "--no-newline"], out var wlText)) return wlText;
            if (TryReadCommand("xclip", ["-selection", "primary", "-out"], out var xclipText)) return xclipText;
            if (TryReadCommand("xsel", ["--primary", "--output"], out var xselText)) return xselText;
            if (inProcessPrimary is not null) return inProcessPrimary;
        }
        return Read(keyboard, window);
    }

    internal static void ClearPrimaryCache() => inProcessPrimary = null;

    private static bool TryRunPipe(string tool, string[] arguments, string input)
    {
        try
        {
            var info = new ProcessStartInfo(tool)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var arg in arguments) info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
            if (process is null) return false;
            process.StandardInput.Write(input);
            process.StandardInput.Close();
            process.WaitForExit(1500);
            return process.ExitCode == 0;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static bool TryReadCommand(string tool, string[] arguments, out string? output)
    {
        output = null;
        try
        {
            var info = new ProcessStartInfo(tool)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var arg in arguments) info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
            if (process is null) return false;
            var text = process.StandardOutput.ReadToEnd();
            process.WaitForExit(1500);
            if (process.ExitCode != 0) return false;
            output = text;
            return true;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
