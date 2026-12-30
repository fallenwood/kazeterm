namespace Kaze.Terminal;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using SkiaSharp;

internal sealed class TerminalUiState : IDisposable
{
    private readonly TerminalConfiguration configuration;
    internal readonly SKPaint paint = new() { IsAntialias = true };
    private SKTypeface? uiTypeface;
    private bool uiTypefaceBundled;
    private string? uiFontFamily;
    private float uiFontSize;
    private readonly SKFont uiFont;
    private readonly SKFont uiSmallFont;
    private readonly SKFont uiHeadingFont;
    private readonly SKFont uiSettingsLabelFont;
    internal SKFont font { get { this.SyncFonts(); return this.uiFont; } }
    internal SKFont smallFont { get { this.SyncFonts(); return this.uiSmallFont; } }
    internal SKFont headingFont { get { this.SyncFonts(); return this.uiHeadingFont; } }
    internal SKFont settingsLabelFont { get { this.SyncFonts(); return this.uiSettingsLabelFont; } }
    internal readonly Dictionary<TerminalPane, TerminalView> views = [];
    internal readonly Dictionary<TerminalPane, TerminalSearch> searches = [];
    internal readonly List<(TerminalPane Pane, SKRect Rect)> paneRects = [];
    internal readonly List<(TerminalPane Pane, TerminalScrollBarGeometry Geometry)> scrollbars = [];
    internal readonly List<(TerminalTab Tab, SKRect Rect)> tabRects = [];
    internal readonly List<(string Group, SKRect Rect)> tabGroupRects = [];
    internal readonly List<(string Label, SKRect Rect)> menuRects = [];
    internal readonly List<SKRect> menuSeparators = [];
    internal readonly List<(string Label, SKRect Rect)> settingsRects = [];
    internal readonly Dictionary<string, SKRect> settingsFieldRects = [];
    internal readonly List<(string Value, SKRect Rect)> settingsDropdownRects = [];
    internal readonly List<(string Label, SKRect Rect)> settingsEnvironmentRects = [];
    internal string? settingsDropdown;
    internal SKRect settingsDropdownField;
    internal int settingsDropdownSelection = -1;
    internal int settingsDropdownOffset;
    internal bool settingsDropdownKeyboard;
    internal TerminalTextInput? settingsText;
    internal bool settingsInputDragging;
    internal List<(string Name, string Value)> settingsEnvironment = [];
    internal string? settingsEnvironmentSource;
    internal (int Index, bool Value)? settingsEnvironmentTarget;
    internal string? settingsEnvironmentField;
    internal int settingsEnvironmentOffset;
    internal readonly List<(TerminalPane Pane, SKRect Rect)> dividerRects = [];
    internal readonly List<(TerminalIcon Icon, SKRect Rect)> controlRects = [];
    internal readonly List<(TerminalTab Tab, SKRect Rect)> tabCloseRects = [];
    internal readonly List<(string Label, SKRect Rect)> searchRects = [];
    internal readonly List<(string Label, SKRect Rect)> overlayRects = [];
    internal readonly List<(string Label, SKRect Rect)> fontOptionRects = [];
    internal TerminalTextInput fontText = new(TerminalIds.System);
    internal IReadOnlyList<string> fontOptions = [];
    internal IReadOnlyList<string> fontSuggestions = [];
    internal SKRect fontFieldHit, fontArrowHit, fontDropdownRect;
    internal string? fontFieldLabel;
    internal bool fontDropdownOpen;
    internal int fontOptionIndex = -1;
    internal int fontOptionOffset;
    internal SKRect newHit, tabToggleHit, dropdownHit, inputHit, closeHit;
    internal SKPoint menuAnchor;
    internal SKRect menuRect;
    internal int menuOffset, menuVisibleRows, menuItemCount, menuMaximumOffset, menuSelection = -1;
    internal SKRect titleDrag, searchCard, sidebarDivider, settingsSidebarDivider;
    internal TerminalPane? dividerDrag;
    internal TerminalPane? dragPane;
    internal (int Column, int Row)? selectionDragPosition;
    internal Silk.NET.Input.MouseButton? applicationMouseButton;
    internal (TerminalPane Pane, int Column, int Row)? applicationMousePosition;
    internal TerminalPane? scrollPane;
    internal TerminalScrollBarDrag? scrollDrag;
    internal TerminalTab? dragTab;
    internal int tabBarWidth = 175;
    internal bool customTabBarWidth;
    internal int tabOffset;
    internal TerminalTab? lastActiveTab;
    internal int lastActiveIndex = -1;
    internal float tabAvailable;
    internal bool lastVerticalTabs;
    internal int tabCount;
    internal float tabAreaEnd;
    internal readonly TerminalTransition tabBarVisibility;
    internal readonly TerminalTransition contentFade = new(1, 140);
    internal readonly TerminalTransition windowFade = new(1, 160);
    private readonly TerminalTransition indicatorLeft = new(0, 160);
    private readonly TerminalTransition indicatorTop = new(0, 160);
    private readonly TerminalTransition indicatorRight = new(0, 160);
    private readonly TerminalTransition indicatorBottom = new(0, 160);
    private readonly Dictionary<TerminalPane, TerminalTransition> paneFocus = [];
    private TerminalTab? contentTab;
    private TerminalUiStyle indicatorStyle;
    internal TerminalTab? indicatorTab;
    internal bool indicatorVisible;
    internal SKRect Indicator => new(this.indicatorLeft.Value, this.indicatorTop.Value, this.indicatorRight.Value, this.indicatorBottom.Value);
    internal TerminalSettingsPage settingsPage = TerminalSettingsPage.General;
    internal string settingsQuery = string.Empty;
    internal bool settingsSearch;
    internal bool settingsSaved;
    internal SKPoint hover;
    internal bool mousePressed;
    internal SKPoint mousePressOrigin;
    internal SKPoint searchPosition = new(0, 0);
    internal bool searchPositioned;
    internal bool searchDragging;
    internal SKPoint searchDragOrigin;
    internal bool sidebarDragging;
    internal float sidebarDragOrigin;
    internal bool settingsSidebarDragging;
    internal bool windowDragging;
    internal SKPoint windowDragOrigin;
    internal NativeWindowChrome.ResizeEdge windowResize;
    internal SKPoint windowResizeOrigin;
    internal (int X, int Y, int Width, int Height) windowResizeBounds;
    internal string? overlay;
    internal TerminalTextInput? overlayText;
    internal bool overlayInputDragging;
    internal TerminalTab? contextTab;
    internal string? contextGroup;
    internal string? error;
    internal string? debugKey;
    internal string? menu;
    internal string? settingField;
    internal string settingValue = string.Empty;
    internal bool searchVisible;
    internal bool searchFocused;
    internal bool settingsVisible;
    internal long frameTime = Now;
    internal long lastClick;
    internal SKPoint lastPoint;
    internal int clickCount;
    internal bool hintsActive;
    internal IReadOnlyList<TerminalHint> activeHints = [];
    internal string hintInput = string.Empty;
    internal string paletteQuery = string.Empty;
    internal int paletteIndex;
    internal List<(string Action, string Label, string Shortcut, SKRect Rect)> paletteRects = [];
    internal int settingsScroll;
    internal int settingsNavigationScroll;
    internal int settingsNavigationMax;
    internal bool settingsNavigationReveal;
    internal int settingsVisibleRows;
    internal int settingsThemeColumns = 1;
    internal bool settingsCompact;
    internal int settingsSearchIndex;
    internal string? settingsRevealLabel;
    internal float settingsSidebarWidth = TerminalChrome.SettingsSidebarDefaultWidth;
    internal float? settingsSidebarPreferredWidth;
    internal SKRect settingsNavigationRect;
    internal string? settingsHighlight;
    internal string settingsOriginal = string.Empty;
    internal bool settingsDirty;
    internal TerminalProfile? editProfile;
    internal string? keyCapture;

    internal TerminalUiState(TerminalConfiguration configuration)
    {
        this.configuration = configuration;
        this.tabBarVisibility = new(configuration.TabBarVisible ? 1 : 0, 180);
        this.uiFont = new SKFont();
        this.uiSmallFont = new SKFont();
        this.uiHeadingFont = new SKFont();
        this.uiSettingsLabelFont = new SKFont();
        this.SyncFonts();
    }

    internal void SyncFonts()
    {
        var family = this.configuration.UiFontFamily;
        if (family is not null && (family.Equals(TerminalIds.System, StringComparison.OrdinalIgnoreCase) || family.Equals(TerminalStrings.System, StringComparison.OrdinalIgnoreCase))) family = null;
        var size = this.configuration.UiFontSize;
        if (this.uiTypeface is not null && this.uiFontFamily == family && this.uiFontSize == size) return;
        if (this.uiTypeface is null || this.uiFontFamily != family)
        {
            var bundled = family is not null && TerminalFontOptions.IsBundled(family);
            var typeface = family is null ? null : TerminalFontOptions.Match(family, SKFontStyle.Normal);
            typeface ??= SKTypeface.FromFamilyName(OperatingSystem.IsWindows() ? "Segoe UI" : "sans-serif") ?? SKTypeface.Default;
            if (this.uiTypeface is not null && this.uiTypeface.Handle == typeface.Handle)
            {
                if (!ReferenceEquals(this.uiTypeface, typeface)) typeface.Dispose();
            }
            else
            {
                this.uiFont.Typeface = this.uiSmallFont.Typeface = this.uiHeadingFont.Typeface = this.uiSettingsLabelFont.Typeface = typeface;
                if (!this.uiTypefaceBundled) this.uiTypeface?.Dispose();
                this.uiTypeface = typeface;
                this.uiTypefaceBundled = bundled;
            }
        }
        this.uiFontFamily = family;
        this.uiFontSize = size;
        this.uiFont.Size = size;
        this.uiSmallFont.Size = size * 13 / TerminalConfiguration.DefaultUiFontSize;
        this.uiHeadingFont.Size = size * 23 / TerminalConfiguration.DefaultUiFontSize;
        this.uiSettingsLabelFont.Size = size * 16 / TerminalConfiguration.DefaultUiFontSize;
    }

    internal float TextOffset(SKFont font)
    {
        var original = ReferenceEquals(font, this.uiSmallFont) ? 13 : ReferenceEquals(font, this.uiHeadingFont) ? 23 :
            ReferenceEquals(font, this.uiSettingsLabelFont) ? 16 : TerminalConfiguration.DefaultUiFontSize;
        return (font.Size - original) / 3;
    }

    internal TerminalChromePalette Palette
    {
        get
        {
            var colors = TerminalThemes.Find(this.configuration.Theme, this.configuration.ThemeMode).Palette;
            var highContrast = colors.Background == colors.Chrome && colors.Border == colors.Foreground;
            colors = colors with { Background = this.Color("primary.background", colors.Background), Foreground = this.Color("primary.foreground", colors.Foreground), Accent = this.Color("cursor.cursor", colors.Accent) };
            colors = TerminalChrome.StylePalette(colors, this.configuration.UiStyle, highContrast);
            return TerminalChrome.BackgroundOpacity(colors, this.configuration.BackgroundOpacity);
        }
    }

    internal SKColor Color(string key, SKColor fallback) => this.configuration.Colors.TryGetValue(key, out var value) && SKColor.TryParse(value, out var color) ? color : fallback;

    internal SKColor[] AnsiColors()
    {
        string[] names = ["black", "red", "green", "yellow", "blue", "magenta", "cyan", "white"];
        var ansi = TerminalThemes.Find(this.configuration.Theme, this.configuration.ThemeMode).Ansi;
        return ValueEnumerable.Range(0, 16).Select(index => this.Color((index < 8 ? "normal." : "bright.") + names[index % 8], ansi[index])).ToArray();
    }

    internal static long Now => Environment.TickCount64;

    internal bool Pressed(SKRect rect) => this.mousePressed && rect.Contains(this.hover) && rect.Contains(this.mousePressOrigin);

    internal bool Animating => this.tabBarVisibility.Running || this.contentFade.Running || this.windowFade.Running ||
        this.indicatorLeft.Running || this.indicatorTop.Running || this.indicatorRight.Running || this.indicatorBottom.Running || this.paneFocus.Values.Any(value => value.Running);

    internal void SyncAnimations(TerminalTab? tab, long now)
    {
        this.frameTime = now;
        this.tabBarVisibility.Set(this.configuration.TabBarVisible ? 1 : 0, now, this.configuration.Transitions);
        this.tabBarVisibility.Advance(now);
        if (!ReferenceEquals(this.contentTab, tab))
        {
            if (this.contentTab is not null && tab is not null && this.configuration.Transitions)
            {
                this.contentFade.Reset(0.65f);
                this.contentFade.Set(1, now);
            }
            this.contentTab = tab;
        }
        if (tab is null) { this.indicatorVisible = false; this.indicatorTab = null; }
        if (!this.configuration.Transitions) this.contentFade.Reset(1);
        this.contentFade.Advance(now);
        this.windowFade.Advance(now);
        if (!this.configuration.Transitions) this.windowFade.Reset(this.windowFade.Target);
        this.indicatorLeft.Advance(now); this.indicatorTop.Advance(now); this.indicatorRight.Advance(now); this.indicatorBottom.Advance(now);
        if (!this.configuration.Transitions)
        {
            this.indicatorLeft.Reset(this.indicatorLeft.Target); this.indicatorTop.Reset(this.indicatorTop.Target);
            this.indicatorRight.Reset(this.indicatorRight.Target); this.indicatorBottom.Reset(this.indicatorBottom.Target);
        }
        foreach (var focus in this.paneFocus.Values)
        {
            focus.Advance(now);
            if (!this.configuration.Transitions) focus.Reset(focus.Target);
        }
    }

    internal void UpdateIndicator(TerminalTab tab, SKRect rect, long now)
    {
        this.indicatorTab = tab;
        if (!this.indicatorVisible || this.sidebarDragging || this.indicatorStyle != this.configuration.UiStyle)
        {
            this.indicatorVisible = true;
            this.indicatorStyle = this.configuration.UiStyle;
            this.indicatorLeft.Reset(rect.Left); this.indicatorTop.Reset(rect.Top); this.indicatorRight.Reset(rect.Right); this.indicatorBottom.Reset(rect.Bottom);
            return;
        }
        this.indicatorLeft.Set(rect.Left, now, this.configuration.Transitions); this.indicatorTop.Set(rect.Top, now, this.configuration.Transitions);
        this.indicatorRight.Set(rect.Right, now, this.configuration.Transitions); this.indicatorBottom.Set(rect.Bottom, now, this.configuration.Transitions);
    }

    internal float PaneFocus(TerminalPane pane, bool focused, long now)
    {
        if (!this.paneFocus.TryGetValue(pane, out var focus)) this.paneFocus[pane] = focus = new(focused ? 1 : 0, 140);
        focus.Set(focused ? 1 : 0, now, this.configuration.Transitions);
        return focus.Advance(now);
    }

    internal void RemovePane(TerminalPane pane)
    {
        if (this.views.Remove(pane, out var view)) view.Dispose();
        this.searches.Remove(pane);
        this.paneFocus.Remove(pane);
        this.paneRects.RemoveAll(value => ReferenceEquals(value.Pane, pane));
        this.scrollbars.RemoveAll(value => ReferenceEquals(value.Pane, pane));
        this.dividerRects.RemoveAll(value => ReferenceEquals(value.Pane, pane));
        if (ReferenceEquals(this.dividerDrag, pane)) this.dividerDrag = null;
        if (ReferenceEquals(this.dragPane, pane)) { this.dragPane = null; this.selectionDragPosition = null; this.applicationMouseButton = null; }
        if (this.applicationMousePosition?.Pane == pane) this.applicationMousePosition = null;
        if (ReferenceEquals(this.scrollPane, pane)) { this.scrollPane = null; this.scrollDrag = null; }
        if (this.dragTab?.Root == pane) this.dragTab = null;
        if (this.contextTab?.Root == pane) this.contextTab = null;
        if (this.lastActiveTab?.Root == pane) this.lastActiveTab = null;
        if (this.contentTab?.Root == pane) this.contentTab = null;
        if (this.indicatorTab?.Root == pane) { this.indicatorTab = null; this.indicatorVisible = false; }
        this.tabRects.RemoveAll(value => ReferenceEquals(value.Tab.Root, pane));
        this.tabCloseRects.RemoveAll(value => ReferenceEquals(value.Tab.Root, pane));
        if (pane.First is { } first) this.RemovePane(first);
        if (pane.Second is { } second) this.RemovePane(second);
    }

    internal void ClearHits()
    {
        this.tabRects.Clear(); this.tabGroupRects.Clear(); this.tabCloseRects.Clear(); this.controlRects.Clear(); this.paneRects.Clear(); this.scrollbars.Clear(); this.dividerRects.Clear(); this.menuRects.Clear(); this.menuSeparators.Clear(); this.settingsRects.Clear(); this.searchRects.Clear(); this.overlayRects.Clear(); this.fontOptionRects.Clear();
        this.settingsFieldRects.Clear(); this.settingsDropdownRects.Clear(); this.settingsEnvironmentRects.Clear();
        this.settingsSidebarDivider = new SKRect();
        if (this.settingsVisible) this.sidebarDragging = false;
        else this.settingsSidebarDragging = false;
    }

    public void Dispose()
    {
        foreach (var view in this.views.Values) view.Dispose();
        this.views.Clear();
        this.searches.Clear();
        this.paneFocus.Clear();
        this.uiFont.Dispose();
        this.uiSmallFont.Dispose();
        this.uiHeadingFont.Dispose();
        this.uiSettingsLabelFont.Dispose();
        if (!this.uiTypefaceBundled) this.uiTypeface?.Dispose();
        this.paint.Dispose();
    }
}
