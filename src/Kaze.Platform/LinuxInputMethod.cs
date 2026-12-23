namespace Kaze;

using Silk.NET.GLFW;

internal static class LinuxInputMethod
{
    private const int PlatformHint = 0x00050003;
    private const int X11Platform = 0x00060004;

    public static void ConfigureFcitxFallback()
    {
        if (!OperatingSystem.IsLinux() || !ShouldUseX11(
                KazeEnvironment.LinuxInputMethod(),
                Environment.GetEnvironmentVariable("DISPLAY"),
                Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"),
                Environment.GetEnvironmentVariable("XMODIFIERS"),
                Environment.GetEnvironmentVariable("GTK_IM_MODULE"),
                Environment.GetEnvironmentVariable("QT_IM_MODULE"),
                Environment.GetEnvironmentVariable("INPUT_METHOD"),
                Environment.GetEnvironmentVariable("XIM_PROGRAM"),
                IsFcitxRunning()))
        {
            return;
        }

        Glfw.GetApi().InitHint((InitHint)PlatformHint, X11Platform);
    }

    public static bool ShouldUseX11(
        string? requestedBackend,
        string? display,
        string? waylandDisplay,
        string? xModifiers,
        string? gtkInputModule,
        string? qtInputModule,
        string? inputMethod,
        string? ximProgram,
        bool fcitxRunning = false)
    {
        if (string.Equals(requestedBackend, "wayland", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(display))
        {
            return false;
        }

        if (string.Equals(requestedBackend, "x11", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(waylandDisplay))
        {
            return false;
        }

        return fcitxRunning
            || IsFcitx(xModifiers)
            || IsFcitx(gtkInputModule)
            || IsFcitx(qtInputModule)
            || IsFcitx(inputMethod)
            || IsFcitx(ximProgram);
    }

    private static bool IsFcitx(string? value)
        => value?.Contains("fcitx", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsFcitxRunning()
    {
        try
        {
            foreach (var name in new[] { "fcitx5", "fcitx" })
            {
                var processes = System.Diagnostics.Process.GetProcessesByName(name);
                try
                {
                    if (processes.Length > 0)
                    {
                        return true;
                    }
                }
                finally
                {
                    foreach (var process in processes)
                    {
                        process.Dispose();
                    }
                }
            }
        }
        catch (Exception)
        {
            // Process enumeration is optional; environment-based detection still works.
        }

        return false;
    }
}
