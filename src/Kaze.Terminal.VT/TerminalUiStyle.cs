namespace Kaze.Terminal.VT;

public enum TerminalUiStyle
{
    Default,
    WinUi3
}

internal static class TerminalUiStyles
{
    public static string Name(TerminalUiStyle style) => style == TerminalUiStyle.WinUi3 ? "winui3" : "default";

    public static bool TryParse(string? name, out TerminalUiStyle style)
    {
        switch (name?.ToLowerInvariant())
        {
            case "default": style = TerminalUiStyle.Default; return true;
            case "winui3" or "winui 3" or "winui-3": style = TerminalUiStyle.WinUi3; return true;
            default: style = TerminalUiStyle.Default; return false;
        }
    }
}
