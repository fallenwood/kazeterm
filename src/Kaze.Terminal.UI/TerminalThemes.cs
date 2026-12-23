namespace Kaze.Terminal.UI;

using Kaze.Terminal.VT;
using SkiaSharp;

public sealed record TerminalTheme(string Id, string Name, TerminalChromePalette Palette, SKColor Keyword, SKColor String, IReadOnlyList<SKColor> Ansi);

public static class TerminalThemes
{
    private static readonly SKColor[] DefaultAnsi = TerminalColor.Ansi.Select(value => new SKColor(value.R, value.G, value.B)).ToArray();

    public static IReadOnlyList<TerminalTheme> All { get; } =
    [
        new(TerminalThemeIds.Dark, TerminalStrings.ThemeFluentDark,
            new(Color(0x1E1E1E), Color(0xF5F5F5), Color(0xC4C4C4), Color(0x202020), Color(0x3D3D3D), Color(0x3A3A3A), Color(0x334052), Color(0x0078D4), Color(0x334052), Color(0x6CCB5F), Color(0xF9D76E), Color(0xE81123)),
            Color(0xC586C0), Color(0xCE9178), DefaultAnsi),
        new(TerminalThemeIds.Light, TerminalStrings.ThemeFluentLight,
            new(Color(0xFFFFFF), Color(0x202020), Color(0x606060), Color(0xF5F5F5), Color(0xC8C8C8), Color(0xE9E9E9), Color(0xE5F1FB), Color(0x0078D4), Color(0xDCECF8), Color(0x107C10), Color(0x8A5700), Color(0xC42B1C)),
            Color(0xAF00DB), Color(0xA31515), Ansi(0x202020, 0xC42B1C, 0x107C10, 0x8A5700, 0x005A9E, 0xAF00DB, 0x008080, 0x606060, 0x8A8886, 0xE81123, 0x008000, 0x795E26, 0x0078D4, 0xB4009E, 0x267F99, 0x202020)),
        new(TerminalThemeIds.HighContrast, TerminalStrings.ThemeHighContrast,
            new(Color(0x000000), Color(0xFFFFFF), Color(0xFFFFFF), Color(0x000000), Color(0xFFFFFF), Color(0x333333), Color(0x003B6B), Color(0x00A4FF), Color(0x003B6B), Color(0x7CFC00), Color(0xFFFF00), Color(0xFF6464)),
            Color(0x5CCBFF), Color(0xFFFF00), Ansi(0x000000, 0xFF6464, 0x7CFC00, 0xFFFF00, 0x5CCBFF, 0xFF7BF8, 0x00FFFF, 0xFFFFFF, 0x777777, 0xFF8F8F, 0xADFF2F, 0xFFFF88, 0x80DFFF, 0xFFB5FF, 0xA0FFFF, 0xFFFFFF)),
        new(TerminalThemeIds.Midnight, TerminalStrings.ThemeMidnight,
            new(Color(0x121722), Color(0xE7EDF7), Color(0xAAB7CA), Color(0x11131A), Color(0x303B4C), Color(0x273347), Color(0x243B58), Color(0x4F9DFF), Color(0x243B58), Color(0x7EDC95), Color(0xF1D37A), Color(0xFF6B79)),
            Color(0xC4A7E7), Color(0x9CCFD8), Ansi(0x161A22, 0xFF6B79, 0x7EDC95, 0xF1D37A, 0x4F9DFF, 0xC4A7E7, 0x9CCFD8, 0xE7EDF7, 0x718097, 0xFF8792, 0xA2EDB3, 0xF6C177, 0x80B9FF, 0xEBC5F7, 0xB6E8EF, 0xFFFFFF)),
        new(TerminalThemeIds.Solarized, TerminalStrings.ThemeSolarizedDark,
            new(Color(0x002B36), Color(0x93A1A1), Color(0x839496), Color(0x002B36), Color(0x586E75), Color(0x0A3A46), Color(0x174553), Color(0x268BD2), Color(0x174553), Color(0x859900), Color(0xB58900), Color(0xDC322F)),
            Color(0x859900), Color(0x2AA198), SolarizedAnsi),
        new(TerminalThemeIds.SolarizedLight, TerminalStrings.ThemeSolarizedLight,
            new(Color(0xFDF6E3), Color(0x586E75), Color(0x657B83), Color(0xEEE8D5), Color(0x93A1A1), Color(0xE8E1CC), Color(0xDDE6D4), Color(0x268BD2), Color(0xDDE6D4), Color(0x859900), Color(0xB58900), Color(0xDC322F)),
            Color(0x859900), Color(0x2AA198), SolarizedAnsi),
        new(TerminalThemeIds.OneDark, TerminalStrings.ThemeOneDark,
            new(Color(0x282C34), Color(0xABB2BF), Color(0x5C6370), Color(0x21252B), Color(0x3E4451), Color(0x2C313C), Color(0x3A3F4B), Color(0x61AFEF), Color(0x3E4451), Color(0x98C379), Color(0xE5C07B), Color(0xE06C75)),
            Color(0xC678DD), Color(0x98C379), Ansi(0x282C34, 0xE06C75, 0x98C379, 0xE5C07B, 0x61AFEF, 0xC678DD, 0x56B6C2, 0xABB2BF, 0x5C6370, 0xBE5046, 0xA9D184, 0xD19A66, 0x7CC0F5, 0xD48DE5, 0x6ACBD6, 0xD7DAE0)),
        new(TerminalThemeIds.OneLight, TerminalStrings.ThemeOneLight,
            new(Color(0xFAFAFA), Color(0x383A42), Color(0x696C77), Color(0xF0F0F0), Color(0xD0D0D0), Color(0xE5E5E6), Color(0xE5E5E6), Color(0x4078F2), Color(0xD7DAE0), Color(0x50A14F), Color(0xC18401), Color(0xE45649)),
            Color(0xA626A4), Color(0x50A14F), Ansi(0x383A42, 0xE45649, 0x50A14F, 0xC18401, 0x4078F2, 0xA626A4, 0x0184BC, 0xA0A1A7, 0x4F525E, 0xCA1243, 0x66B666, 0xD19A66, 0x526FFF, 0xC678DD, 0x56B6C2, 0xFFFFFF)),
        new(TerminalThemeIds.Kanagawa, TerminalStrings.ThemeKanagawaDark,
            new(Color(0x1F1F28), Color(0xDCD7BA), Color(0x727169), Color(0x16161D), Color(0x54546D), Color(0x2A2A37), Color(0x363646), Color(0x7E9CD8), Color(0x2D4F67), Color(0x76946A), Color(0xC0A36E), Color(0xC34043)),
            Color(0x957FB8), Color(0x98BB6C), Ansi(0x16161D, 0xC34043, 0x76946A, 0xC0A36E, 0x7E9CD8, 0x957FB8, 0x6A9589, 0xC8C093, 0x727169, 0xE82424, 0x98BB6C, 0xE6C384, 0x7FB4CA, 0x938AA9, 0x7AA89F, 0xDCD7BA)),
        new(TerminalThemeIds.KanagawaLight, TerminalStrings.ThemeKanagawaLight,
            new(Color(0xF2ECBC), Color(0x545464), Color(0x716E61), Color(0xE7DBA1), Color(0xC9CBD1), Color(0xE5DDB0), Color(0xDCD5AC), Color(0x4D699B), Color(0xC7D7E0), Color(0x6F894E), Color(0xCC6D00), Color(0xC84053)),
            Color(0x624C83), Color(0x6F894E), Ansi(0x545464, 0xC84053, 0x6F894E, 0x836F4A, 0x4D699B, 0x624C83, 0x597B75, 0xDCD5AC, 0x716E61, 0xD7474B, 0x6E915F, 0xCC6D00, 0x5D57A3, 0x766B90, 0x5E857A, 0xF2ECBC))
    ];

    public static IReadOnlyList<TerminalTheme> Available(string? current, string? mode = null)
    {
        var normalized = TerminalThemeIds.FromShared(current ?? TerminalThemeIds.Dark, mode);
        return All.Any(theme => theme.Id == normalized) ? All : [.. All, Find(normalized, mode)];
    }

    public static TerminalTheme Find(string? id, string? mode = null)
    {
        var normalized = TerminalThemeIds.FromShared(id ?? TerminalThemeIds.Dark, mode);
        return All.FirstOrDefault(theme => theme.Id == normalized) ?? (mode == "light" ? All[1] : All[0]) with { Id = normalized, Name = normalized };
    }

    private static SKColor[] SolarizedAnsi => Ansi(0x073642, 0xDC322F, 0x859900, 0xB58900, 0x268BD2, 0xD33682, 0x2AA198, 0xEEE8D5, 0x002B36, 0xCB4B16, 0x586E75, 0x657B83, 0x839496, 0x6C71C4, 0x93A1A1, 0xFDF6E3);

    private static SKColor[] Ansi(params uint[] colors) => colors.Select(Color).ToArray();

    private static SKColor Color(uint color) => new((byte)(color >> 16), (byte)(color >> 8), (byte)color);
}
