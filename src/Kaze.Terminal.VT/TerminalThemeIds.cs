namespace Kaze.Terminal.VT;

public static class TerminalThemeIds
{
    public const string Dark = "dark";
    public const string Light = "light";
    public const string Solarized = "solarized";
    public const string SolarizedLight = "solarized-light";
    public const string OneDark = "one-dark";
    public const string OneLight = "one-light";
    public const string OneDarkLight = OneLight;
    public const string Kanagawa = "kanagawa";
    public const string KanagawaLight = "kanagawa-light";
    public const string Midnight = "midnight";
    public const string HighContrast = "high-contrast";

    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        Dark or "fluent dark" or "fluent-dark" => Dark,
        Light or "fluent light" or "fluent-light" => Light,
        Solarized or "solarized dark" or "solarized-dark" => Solarized,
        SolarizedLight or "solarized light" => SolarizedLight,
        OneDark or "one dark" or "one-dark-dark" or "one dark dark" => OneDark,
        OneLight or "one light" or "one-dark-light" or "one dark light" => OneLight,
        Kanagawa or "kanagawa dark" or "kanagawa-dark" => Kanagawa,
        KanagawaLight or "kanagawa light" => KanagawaLight,
        Midnight => Midnight,
        HighContrast or "high contrast" => HighContrast,
        _ => Dark
    };

    public static string NormalizeShared(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        Dark or "fluent dark" or "fluent-dark" or Light or "fluent light" or "fluent-light" or Solarized or "solarized dark" or "solarized-dark" or SolarizedLight or "solarized light" or
        OneDark or "one dark" or "one-dark-dark" or "one dark dark" or OneLight or "one light" or "one-dark-light" or "one dark light" or
        Kanagawa or "kanagawa dark" or "kanagawa-dark" or KanagawaLight or "kanagawa light" or Midnight or HighContrast or "high contrast" => Normalize(value),
        _ => string.IsNullOrWhiteSpace(value) ? Dark : value.Trim()
    };

    public static string FromShared(string theme, string? mode)
    {
        var normalized = NormalizeShared(theme);
        return normalized switch
        {
            "one" => mode == "light" ? Light : Dark,
            Solarized when mode == "light" => SolarizedLight,
            OneDark when mode == "light" => OneLight,
            Kanagawa when mode == "light" => KanagawaLight,
            _ => normalized
        };
    }

    internal static (string Theme, string? Mode) ToShared(string theme, string? mode) => NormalizeShared(theme) switch
    {
        Dark => ("one", mode is "system" ? "system" : "dark"),
        Light => ("one", "light"),
        Solarized => ("solarized", mode is "system" ? "system" : "dark"),
        SolarizedLight => ("solarized", "light"),
        OneDark => ("one-dark", mode is "system" ? "system" : "dark"),
        OneLight => ("one-dark", "light"),
        Kanagawa => ("kanagawa", mode is "system" ? "system" : "dark"),
        KanagawaLight => ("kanagawa", "light"),
        Midnight or HighContrast => (NormalizeShared(theme), mode ?? "dark"),
        _ => (theme, mode)
    };
}
