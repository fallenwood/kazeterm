namespace Kaze.Terminal.Tests;

internal static class WindowsNativeTest
{
    internal const string NativeVariable = "KAZE_TEST_NATIVE_WINDOWS";
    internal const string WgpuVariable = "KAZE_TEST_NATIVE_WGPU";

    internal static string? SkipReason(bool wgpu = false)
        => SkipReason(OperatingSystem.IsWindows(), Environment.GetEnvironmentVariable(NativeVariable), Environment.GetEnvironmentVariable(WgpuVariable), wgpu);

    internal static string? SkipReason(bool windows, string? native, string? wgpu, bool wgpuTest)
    {
        if (!windows) return "Native Windows integration tests require Windows.";
        if (native == "1" || wgpuTest && wgpu == "1") return null;
        return $"Set {NativeVariable}=1 to run native Windows integration tests.";
    }
}

internal sealed class WindowsNativeFactAttribute : FactAttribute
{
    public WindowsNativeFactAttribute(bool wgpu = false)
    {
        this.Skip = WindowsNativeTest.SkipReason(wgpu);
    }
}

internal sealed class WindowsNativeTheoryAttribute : TheoryAttribute
{
    public WindowsNativeTheoryAttribute()
    {
        this.Skip = WindowsNativeTest.SkipReason();
    }
}
