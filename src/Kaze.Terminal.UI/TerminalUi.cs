namespace Kaze.Terminal.UI;

using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using Kaze.Workbench.UI;
using SkiaSharp;

public sealed record TerminalUiSections(
    UiElement Chrome,
    UiElement Panes,
    UiElement Settings,
    UiElement Search,
    UiElement Menu,
    UiElement Overlay,
    UiElement Error,
    UiElement KeyDebug,
    Func<bool> SettingsVisible,
    Func<bool> SearchVisible,
    Func<bool> MenuVisible,
    Func<bool> OverlayVisible,
    Func<bool> ErrorVisible,
    Func<bool> KeyDebugVisible)
{
    public UiElement? TabDrag { get; init; }

    public TerminalUiSections(
        Action<UiRenderContext> chrome, Action<UiRenderContext> panes, Action<UiRenderContext> settings,
        Action<UiRenderContext> search, Action<UiRenderContext> menu, Action<UiRenderContext> overlay,
        Action<UiRenderContext> error, Action<UiRenderContext> keyDebug,
        Func<bool> settingsVisible, Func<bool> searchVisible, Func<bool> menuVisible,
        Func<bool> overlayVisible, Func<bool> errorVisible, Func<bool> keyDebugVisible)
        : this(Ui.Custom(chrome), Ui.Custom(panes), Ui.Custom(settings), Ui.Custom(search), Ui.Custom(menu), Ui.Custom(overlay),
            Ui.Custom(error), Ui.Custom(keyDebug), settingsVisible, searchVisible, menuVisible, overlayVisible, errorVisible, keyDebugVisible) { }
}

public sealed record TerminalUiSettingsGroup(string Title, IReadOnlyList<string> Pages);

public static class TerminalUi
{
    public static UiRoot Mount(TerminalUiSections sections) => UiRoot.Mount(() => WorkbenchShell.Terminal(
        sections.Chrome, sections.Panes, sections.Settings, sections.Search, sections.Menu, sections.Overlay, sections.Error, sections.KeyDebug,
        sections.SettingsVisible, sections.SearchVisible, sections.MenuVisible, sections.OverlayVisible, sections.ErrorVisible, sections.KeyDebugVisible,
        TerminalChrome.TitleHeight, sections.TabDrag));

    public static UiElement SettingsNavigation(
        IReadOnlyList<TerminalUiSettingsGroup> groups,
        Func<int> selected,
        Func<SKPoint> hover,
        Func<TerminalChromePalette> palette,
        Func<SKFont> font,
        Func<SKFont> smallFont,
        Action<string, UiRect> register,
        Func<float>? width = null,
        Func<int>? scroll = null,
        Func<bool>? reveal = null,
        Action<int, int>? viewport = null)
        => Ui.Custom(context => DrawSettingsNavigation(context, groups, selected, hover, palette, font, smallFont, register, width, scroll, reveal, viewport));

    private static void DrawSettingsNavigation(
        UiRenderContext context,
        IReadOnlyList<TerminalUiSettingsGroup> groups,
        Func<int> selected,
        Func<SKPoint> hover,
        Func<TerminalChromePalette> palette,
        Func<SKFont> font,
        Func<SKFont> smallFont,
        Action<string, UiRect> register,
        Func<float>? width,
        Func<int>? scroll,
        Func<bool>? reveal,
        Action<int, int>? viewport)
    {
        var canvas = context.Canvas;
        var colors = palette();
        var sidebarWidth = width?.Invoke() ?? Math.Min(TerminalChrome.SettingsSidebarDefaultWidth, context.Bounds.Width);
        var compactWidth = sidebarWidth < 180;
        var navigationFont = compactWidth ? smallFont() : font();
        var top = TerminalChrome.SettingsNavigationTop;
        var bottom = context.Bounds.Y + context.Bounds.Height - 52;
        var available = Math.Max(0, bottom - top);
        const int rowGap = 2;
        const int naturalGroupGap = 20;
        const int compactGroupGap = 14;
        var extra = (int)Math.Max(0, navigationFont.Size - (compactWidth ? 13 : 18));
        var natural = groups.Sum(group => 18 + group.Pages.Count * (31 + extra)) + Math.Max(0, groups.Count - 1) * naturalGroupGap - rowGap;
        var compact = natural > available;
        var header = compact ? 8 : 18;
        var gap = compact ? compactGroupGap : naturalGroupGap;
        var preferred = groups.Sum(group => header + group.Pages.Count * (24 + extra + rowGap)) + Math.Max(0, groups.Count - 1) * gap - rowGap;
        var rowHeight = (compact ? preferred <= available ? 24 : 22 : 29) + extra;
        var stride = compact ? rowHeight + rowGap : 31 + extra;
        var total = groups.Sum(group => header + group.Pages.Count * stride) + Math.Max(0, groups.Count - 1) * gap - (stride - rowHeight);
        var maximum = (int)Math.Max(0, total - available);
        var offset = Math.Clamp(scroll?.Invoke() ?? 0, 0, maximum);
        var selectedIndex = selected();
        var selectedY = 0f;
        var page = 0;
        var y = top;
        var count = groups.Sum(group => group.Pages.Count);
        foreach (var group in groups)
        {
            y += header;
            foreach (var _ in group.Pages)
            {
                var index = page++;
                if (index == selectedIndex) selectedY = y - top;
                y += stride;
            }
            y += gap;
        }
        if (reveal?.Invoke() == true && selectedIndex >= 0 && selectedIndex < count)
        {
            if (selectedY < offset) offset = (int)selectedY;
            else if (selectedY + rowHeight > offset + available) offset = (int)Math.Min(maximum, selectedY + rowHeight - available);
        }
        viewport?.Invoke(offset, maximum);
        var save = canvas.Save();
        canvas.ClipRect(new SKRect(0, top - 16, sidebarWidth, bottom));
        using var paint = new SKPaint { IsAntialias = true };
        y = top - offset;
        page = 0;
        foreach (var group in groups)
        {
            if (y + header >= top - 16 && y < bottom)
            {
                paint.Color = TerminalChrome.ControlForeground(colors, colors.Chrome, 4.5);
                canvas.DrawText(TerminalChrome.Ellipsis(smallFont(), TerminalStrings.Label(group.Title), sidebarWidth - 28), 18, y + Math.Max(0, smallFont().Size - 13) / 3, SKTextAlign.Left, smallFont(), paint);
            }
            y += header;
            foreach (var name in group.Pages)
            {
                var index = page++;
                var row = new UiRect(10, y, Math.Max(0, sidebarWidth - 20), rowHeight);
                if (row.Y + row.Height > top && row.Y < bottom)
                {
                    var hit = new UiRect(row.X, Math.Max(top, row.Y), row.Width, Math.Min(bottom, row.Y + row.Height) - Math.Max(top, row.Y));
                    if (selectedIndex == index)
                    {
                        TerminalChrome.Surface(canvas, row.ToSkRect(), colors.Active, TerminalChrome.StyleRadius(colors, 5));
                        if (colors.Style == TerminalUiStyle.WinUi3)
                            TerminalChrome.StyleIndicator(canvas, new SKRect(row.X + 2, row.Y + row.Height / 2 - 8, row.X + 5, row.Y + row.Height / 2 + 8), colors.Accent);
                        else TerminalChrome.Surface(canvas, new SKRect(row.X, row.Y + 4, row.X + 2, row.Y + row.Height - 4), colors.Accent, 1);
                    }
                    else if (row.Contains(hover().X, hover().Y)) TerminalChrome.Surface(canvas, row.ToSkRect(), colors.Hover, TerminalChrome.StyleRadius(colors, 5));
                    var textX = row.X + (compactWidth ? 8 : 12);
                    var hovered = row.Contains(hover().X, hover().Y);
                    var surface = selectedIndex == index ? colors.Active : hovered ? colors.Hover : colors.Chrome;
                    if (!compactWidth)
                    {
                        TerminalChrome.Icon(canvas, SettingsIcon(name), row.X + 10, row.Y + (row.Height - 15) / 2, 15, selectedIndex == index ? colors.Accent : TerminalChrome.ControlForeground(colors, surface));
                        textX += 24;
                    }
                    paint.Color = selectedIndex == index ? colors.Foreground : TerminalChrome.ControlForeground(colors, surface, 4.5);
                    var baseline = (row.Height + (compactWidth ? 9 : 12)) / 2 + Math.Max(0, navigationFont.Size - (compactWidth ? 13 : 18)) / 3;
                    canvas.DrawText(TerminalChrome.Ellipsis(navigationFont, TerminalStrings.Label(name), row.X + row.Width - textX - 6), textX, row.Y + baseline, SKTextAlign.Left, navigationFont, paint);
                    register(TerminalIds.PagePrefix + index, hit);
                }
                y += stride;
            }
            y += gap;
        }
        canvas.RestoreToCount(save);
        if (maximum > 0 && available > 0)
        {
            var height = Math.Max(20, available * available / total);
            var position = top + (available - height) * offset / maximum;
            TerminalChrome.Surface(canvas, new SKRect(sidebarWidth - 4, top, sidebarWidth - 2, bottom), colors.Border, 1);
            TerminalChrome.Surface(canvas, new SKRect(sidebarWidth - 4, position, sidebarWidth - 2, position + height), colors.Accent, 1);
        }
    }

    private static TerminalIcon SettingsIcon(string name) => name switch
    {
        TerminalIds.General => TerminalIcon.Settings,
        TerminalIds.Tabs => TerminalIcon.Panel,
        TerminalIds.Panes => TerminalIcon.SplitRight,
        TerminalIds.Terminal => TerminalIcon.Terminal,
        TerminalIds.Profiles => TerminalIcon.Shell,
        TerminalIds.Font => TerminalIcon.Font,
        TerminalIds.Cursor => TerminalIcon.Pencil,
        TerminalIds.Keybindings => TerminalIcon.Key,
        TerminalIds.Appearance => TerminalIcon.Palette,
        TerminalIds.Notifications => TerminalIcon.Bell,
        TerminalIds.Animation => TerminalIcon.Spinner,
        TerminalIds.Updates => TerminalIcon.ArrowDown,
        TerminalIds.Environment => TerminalIcon.Globe,
        TerminalIds.Imports => TerminalIcon.Folder,
        _ => TerminalIcon.None
    };
}
