namespace Kaze;

internal static class KazeEnvironment
{
    internal static string? Read(string name, string legacy)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrEmpty(value) ? Environment.GetEnvironmentVariable(legacy) : value;
    }

    internal static string? Backend() => Read("KAZE_BACKEND", "SILKY_BACKEND");
    internal static string? UiScale() => Read("KAZE_UI_SCALE", "SILKY_UI_SCALE");
    internal static string? LinuxInputMethod() => Read("KAZE_LINUX_IME_BACKEND", "SILKY_LINUX_IME_BACKEND");
}
