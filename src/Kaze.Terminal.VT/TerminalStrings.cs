namespace Kaze.Terminal.VT;

using System.Globalization;
using System.Resources;

public static class TerminalStrings
{
    private static readonly ResourceManager Resources = new("Kaze.Terminal.VT.TerminalStrings", typeof(TerminalStrings).Assembly);

    public static string NewTab => Get(nameof(NewTab));
    public static string ClosePane => Get(nameof(ClosePane));
    public static string SplitRight => Get(nameof(SplitRight));
    public static string SplitDown => Get(nameof(SplitDown));
    public static string Search => Get(nameof(Search));
    public static string Copy => Get(nameof(Copy));
    public static string Paste => Get(nameof(Paste));
    public static string ToggleTabBar => Get(nameof(ToggleTabBar));
    public static string SwapPanes => Get(nameof(SwapPanes));
    public static string NewWindow => Get(nameof(NewWindow));
    public static string Settings => Get(nameof(Settings));
    public static string Fullscreen => Get(nameof(Fullscreen));
    public static string NextPane => Get(nameof(NextPane));
    public static string PreviousPane => Get(nameof(PreviousPane));
    public static string NextTab => Get(nameof(NextTab));
    public static string PreviousTab => Get(nameof(PreviousTab));
    public static string FocusLeft => Get(nameof(FocusLeft));
    public static string FocusRight => Get(nameof(FocusRight));
    public static string FocusUp => Get(nameof(FocusUp));
    public static string FocusDown => Get(nameof(FocusDown));
    public static string RenameTab => Get(nameof(RenameTab));
    public static string NextMatch => Get(nameof(NextMatch));
    public static string PreviousMatch => Get(nameof(PreviousMatch));
    public static string PreviousPrompt => Get(nameof(PreviousPrompt));
    public static string NextPrompt => Get(nameof(NextPrompt));
    public static string SelectLastOutput => Get(nameof(SelectLastOutput));
    public static string CopyLastOutput => Get(nameof(CopyLastOutput));
    public static string Hints => Get(nameof(Hints));
    public static string ZoomPane => Get(nameof(ZoomPane));
    public static string EqualizePanes => Get(nameof(EqualizePanes));
    public static string ResizePaneLeft => Get(nameof(ResizePaneLeft));
    public static string ResizePaneRight => Get(nameof(ResizePaneRight));
    public static string ResizePaneUp => Get(nameof(ResizePaneUp));
    public static string ResizePaneDown => Get(nameof(ResizePaneDown));
    public static string CommandPalette => Get(nameof(CommandPalette));
    public static string IncreaseFont => Get(nameof(IncreaseFont));
    public static string DecreaseFont => Get(nameof(DecreaseFont));
    public static string ResetFont => Get(nameof(ResetFont));
    public static string Workspace => Get(nameof(Workspace));
    public static string General => Get(nameof(General));
    public static string Tabs => Get(nameof(Tabs));
    public static string Panes => Get(nameof(Panes));
    public static string Terminal => Get(nameof(Terminal));
    public static string Profiles => Get(nameof(Profiles));
    public static string Font => Get(nameof(Font));
    public static string Cursor => Get(nameof(Cursor));
    public static string Keybindings => Get(nameof(Keybindings));
    public static string Preferences => Get(nameof(Preferences));
    public static string Appearance => Get(nameof(Appearance));
    public static string Notifications => Get(nameof(Notifications));
    public static string Animation => Get(nameof(Animation));
    public static string Updates => Get(nameof(Updates));
    public static string Advanced => Get(nameof(Advanced));
    public static string Environment => Get(nameof(Environment));
    public static string Imports => Get(nameof(Imports));
    public static string RestoreWorkspace => Get(nameof(RestoreWorkspace));
    public static string CloseLastTab => Get(nameof(CloseLastTab));
    public static string WorkingDirectory => Get(nameof(WorkingDirectory));
    public static string VerticalTabs => Get(nameof(VerticalTabs));
    public static string TabBarVisible => Get(nameof(TabBarVisible));
    public static string FocusOnHover => Get(nameof(FocusOnHover));
    public static string HideMouseWhenTyping => Get(nameof(HideMouseWhenTyping));
    public static string Minimap => Get(nameof(Minimap));
    public static string Scrollback => Get(nameof(Scrollback));
    public static string ScrollbackMode => Get(nameof(ScrollbackMode));
    public static string CopyOnSelect => Get(nameof(CopyOnSelect));
    public static string Bell => Get(nameof(Bell));
    public static string KeyDebug => Get(nameof(KeyDebug));
    public static string NewProfile => Get(nameof(NewProfile));
    public static string DiscoverProfiles => Get(nameof(DiscoverProfiles));
    public static string ImportAlacritty => Get(nameof(ImportAlacritty));
    public static string ProfileName => Get(nameof(ProfileName));
    public static string ProfileArguments => Get(nameof(ProfileArguments));
    public static string ProfileDirectory => Get(nameof(ProfileDirectory));
    public static string ProfileEnvironment => Get(nameof(ProfileEnvironment));
    public static string ProfileShell => Get(nameof(ProfileShell));
    public static string DefaultProfile => Get(nameof(DefaultProfile));
    public static string FontFamily => Get(nameof(FontFamily));
    public static string FontSize => Get(nameof(FontSize));
    public static string UiFontFamily => Get(nameof(UiFontFamily));
    public static string UiFontSize => Get(nameof(UiFontSize));
    public static string BlinkingCursor => Get(nameof(BlinkingCursor));
    public static string Transitions => Get(nameof(Transitions));
    public static string BackgroundOpacity => Get(nameof(BackgroundOpacity));
    public static string BackgroundBlur => Get(nameof(BackgroundBlur));
    public static string Opacity => Get(nameof(Opacity));
    public static string Blur => Get(nameof(Blur));
    public static string WindowsBlurDisabled => Get(nameof(WindowsBlurDisabled));
    public static string WindowsBlurHint => Get(nameof(WindowsBlurHint));
    public static string TransparencyUnavailable(string detail) => string.Format(Get(nameof(TransparencyUnavailable)), detail);
    public static string ResetKeys => Get(nameof(ResetKeys));
    public static string Theme => Get(nameof(Theme));
    public static string UiStyle => Get(nameof(UiStyle));
    public static string UiStyleDefault => Get(nameof(UiStyleDefault));
    public static string UiStyleWinUi3 => Get(nameof(UiStyleWinUi3));
    public static string ThemeFluentDark => Get(nameof(ThemeFluentDark));
    public static string ThemeFluentLight => Get(nameof(ThemeFluentLight));
    public static string ThemeSolarizedDark => Get(nameof(ThemeSolarizedDark));
    public static string ThemeSolarizedLight => Get(nameof(ThemeSolarizedLight));
    public static string ThemeOneDark => Get(nameof(ThemeOneDark));
    public static string ThemeOneLight => Get(nameof(ThemeOneLight));
    public static string ThemeKanagawaDark => Get(nameof(ThemeKanagawaDark));
    public static string ThemeKanagawaLight => Get(nameof(ThemeKanagawaLight));
    public static string ThemeMidnight => Get(nameof(ThemeMidnight));
    public static string ThemeHighContrast => Get(nameof(ThemeHighContrast));
    public static string AutoUpdate => Get(nameof(AutoUpdate));
    public static string UpdateUrl => Get(nameof(UpdateUrl));
    public static string CheckUpdate => Get(nameof(CheckUpdate));
    public static string InstallUpdate => Get(nameof(InstallUpdate));
    public static string RemoteControl => Get(nameof(RemoteControl));
    public static string RemoteName => Get(nameof(RemoteName));
    public static string EnvironmentVariables => Get(nameof(EnvironmentVariables));
    public static string EnvironmentName => Get(nameof(EnvironmentName));
    public static string EnvironmentValue => Get(nameof(EnvironmentValue));
    public static string NoEnvironmentVariables => Get(nameof(NoEnvironmentVariables));
    public static string SelectProfile => Get(nameof(SelectProfile));
    public static string TabTitle => Get(nameof(TabTitle));
    public static string TabGroup => Get(nameof(TabGroup));
    public static string RenameGroup => Get(nameof(RenameGroup));
    public static string DissolveGroup => Get(nameof(DissolveGroup));
    public static string NoGroup => Get(nameof(NoGroup));
    public static string InvalidGroupName => Get(nameof(InvalidGroupName));
    public static string NewTabGroup(int index) => string.Format(CultureInfo.CurrentCulture, Get(nameof(NewTabGroup)), index);
    public static string Save => Get(nameof(Save));
    public static string Close => Get(nameof(Close));
    public static string Back => Get(nameof(Back));
    public static string OpenConfigFile => Get(nameof(OpenConfigFile));
    public static string OpenConfigPath => Get(nameof(OpenConfigPath));
    public static string ImportAlacrittyConfig => Get(nameof(ImportAlacrittyConfig));
    public static string SettingsSearch => Get(nameof(SettingsSearch));
    public static string ClearSearch => Get(nameof(ClearSearch));
    public static string Minimize => Get(nameof(Minimize));
    public static string Maximize => Get(nameof(Maximize));
    public static string CloseWindow => Get(nameof(CloseWindow));
    public static string CloseWindowDescription => Get(nameof(CloseWindowDescription));
    public static string PinUnpin => Get(nameof(PinUnpin));
    public static string SetGroup => Get(nameof(SetGroup));
    public static string DuplicateTab => Get(nameof(DuplicateTab));
    public static string CloseTab => Get(nameof(CloseTab));
    public static string SelectAll => Get(nameof(SelectAll));
    public static string HidePane => Get(nameof(HidePane));
    public static string ShowHiddenPanes => Get(nameof(ShowHiddenPanes));
    public static string About => Get(nameof(About));
    public static string Quit => Get(nameof(Quit));
    public static string Input => Get(nameof(Input));
    public static string Cancel => Get(nameof(Cancel));
    public static string Apply => Get(nameof(Apply));
    public static string Ok => Get(nameof(Ok));
    public static string Case => Get(nameof(Case));
    public static string Word => Get(nameof(Word));
    public static string Regex => Get(nameof(Regex));
    public static string Previous => Get(nameof(Previous));
    public static string Next => Get(nameof(Next));
    public static string System => Get(nameof(System));
    public static string Add => Get(nameof(Add));
    public static string Run => Get(nameof(Run));
    public static string Browse => Get(nameof(Browse));
    public static string Reset => Get(nameof(Reset));
    public static string Saved => Get(nameof(Saved));
    public static string PressShortcut => Get(nameof(PressShortcut));
    public static string SearchSettings => Get(nameof(SearchSettings));
    public static string SearchPlaceholder => Get(nameof(SearchPlaceholder));
    public static string NoMatchingFonts => Get(nameof(NoMatchingFonts));
    public static string NoMatches => Get(nameof(NoMatches));
    public static string NoSettingsResults => Get(nameof(NoSettingsResults));
    public static string UnsavedChanges => Get(nameof(UnsavedChanges));
    public static string? SettingsDescription(string label) => label switch
    {
        TerminalIds.RestoreWorkspace => Get("RestoreWorkspaceDescription"), TerminalIds.CloseLastTab => Get("CloseLastTabDescription"), TerminalIds.WorkingDirectory => Get("WorkingDirectoryDescription"),
        TerminalIds.VerticalTabs => Get("VerticalTabsDescription"), TerminalIds.TabBarVisible => Get("TabBarVisibleDescription"), TerminalIds.FocusOnHover => Get("FocusOnHoverDescription"),
        TerminalIds.HideMouseWhenTyping => Get("HideMouseWhenTypingDescription"), TerminalIds.Minimap => Get("MinimapDescription"), TerminalIds.Scrollback => Get("ScrollbackDescription"), TerminalIds.ScrollbackMode => Get("ScrollbackModeDescription"),
        TerminalIds.CopyOnSelect => Get("CopyOnSelectDescription"), TerminalIds.Bell => Get("BellDescription"), TerminalIds.KeyDebug => Get("KeyDebugDescription"),
        TerminalIds.DefaultProfile => Get("DefaultProfileDescription"), TerminalIds.FontFamily => Get("FontFamilyDescription"), TerminalIds.FontSize => Get("FontSizeDescription"),
        TerminalIds.UiFontFamily => Get("UiFontFamilyDescription"), TerminalIds.UiFontSize => Get("UiFontSizeDescription"),
        TerminalIds.Cursor => Get("CursorDescription"), TerminalIds.BlinkingCursor => Get("BlinkingCursorDescription"), TerminalIds.Transitions => Get("TransitionsDescription"),
        TerminalIds.BackgroundOpacity => Get("BackgroundOpacityDescription"), TerminalIds.BackgroundBlur => Get("BackgroundBlurDescription"),
        TerminalIds.UiStyle => Get("UiStyleDescription"),
        TerminalIds.Notifications => Get("NotificationsDescription"), TerminalIds.AutoUpdate => Get("AutoUpdateDescription"), TerminalIds.UpdateUrl => Get("UpdateUrlDescription"),
        TerminalIds.CheckUpdate => Get("CheckUpdateDescription"), TerminalIds.InstallUpdate => Get("InstallUpdateDescription"), TerminalIds.RemoteControl => Get("RemoteControlDescription"),
        TerminalIds.RemoteName => Get("RemoteNameDescription"),
        TerminalIds.ProfileName => Get("ProfileNameDescription"), TerminalIds.ProfileShell => Get("ProfileShellDescription"), TerminalIds.ProfileArguments => Get("ProfileArgumentsDescription"),
        TerminalIds.ProfileDirectory => Get("ProfileDirectoryDescription"), TerminalIds.ProfileEnvironment => Get("ProfileEnvironmentDescription"), TerminalIds.EnvironmentVariables => Get("EnvironmentVariablesDescription"),
        _ => null
    };
    public static string InvalidEnvironmentEntry => Get(nameof(InvalidEnvironmentEntry));
    public static string ApplicationName => Get(nameof(ApplicationName));
    public static string AboutDescription => Get(nameof(AboutDescription));
    public static string AboutFeatures => Get(nameof(AboutFeatures));
    public static string TerminalBell => Get(nameof(TerminalBell));
    public static string WindowsNotificationUnavailable => Get(nameof(WindowsNotificationUnavailable));
    public static string Shell => Get(nameof(Shell));
    public static string FontSizeMustBeNumber => Get(nameof(FontSizeMustBeNumber));
    public static string UiFontSizeMustBeNumber => Get(nameof(UiFontSizeMustBeNumber));
    public static string BackgroundOpacityMustBeNumber => Get(nameof(BackgroundOpacityMustBeNumber));
    public static string ScrollbackMustBeWhole => Get(nameof(ScrollbackMustBeWhole));
    public static string ConfigurationRequiresToml => Get(nameof(ConfigurationRequiresToml));
    public static string ConfigurationFileMissing(string path) => Format(nameof(ConfigurationFileMissing), path);
    public static string ConfigurationConflicts(string fields) => Format(nameof(ConfigurationConflicts), fields);
    public static string SetUpdateUrl => Get(nameof(SetUpdateUrl));
    public static string CheckUpdateFirst => Get(nameof(CheckUpdateFirst));
    public static string NoActivePane => Get(nameof(NoActivePane));
    public static string UnknownAction => Get(nameof(UnknownAction));
    public static string InvalidShortcut => Get(nameof(InvalidShortcut));
    public static string SearchTimedOut => Get(nameof(SearchTimedOut));
    public static string RemoteNameInvalid => Get(nameof(RemoteNameInvalid));
    public static string RemoteCommandRequired => Get(nameof(RemoteCommandRequired));
    public static string NoMatchingTab => Get(nameof(NoMatchingTab));
    public static string UnknownCommand => Get(nameof(UnknownCommand));
    public static string HelpDescription => Get(nameof(HelpDescription));
    public static string HelpUsage => Get(nameof(HelpUsage));
    public static string InvalidRenderingBackend => Get(nameof(InvalidRenderingBackend));
    public static string UnsupportedRenderingBackend => Get(nameof(UnsupportedRenderingBackend));
    public static string InsecureUpdateUrl => Get(nameof(InsecureUpdateUrl));
    public static string InvalidUpdateManifest => Get(nameof(InvalidUpdateManifest));
    public static string AlreadyUpToDate => Get(nameof(AlreadyUpToDate));
    public static string UpdateDigestRequired => Get(nameof(UpdateDigestRequired));
    public static string NoUpdateSelected => Get(nameof(NoUpdateSelected));
    public static string UpdateFileTooLarge => Get(nameof(UpdateFileTooLarge));
    public static string UpdateDigestMismatch => Get(nameof(UpdateDigestMismatch));
    public static string UnsafeUpdateArchive => Get(nameof(UnsafeUpdateArchive));
    public static string UpdateSymbolicLink => Get(nameof(UpdateSymbolicLink));
    public static string UnsafeUpdatePath => Get(nameof(UnsafeUpdatePath));
    public static string DownloadUpdateFirst => Get(nameof(DownloadUpdateFirst));
    public static string CannotLocateExecutable => Get(nameof(CannotLocateExecutable));
    public static string HideTerminal => Get(nameof(HideTerminal));
    public static string ShowTerminal => Get(nameof(ShowTerminal));
    public static string NewTerminal => Get(nameof(NewTerminal));
    public static string ToggleNewTerminal => Get(nameof(ToggleNewTerminal));
    public static string TerminalPanelTitle => Get(nameof(TerminalPanelTitle));
    public static string NewTerminalTooltip => Get(nameof(NewTerminalTooltip));
    public static string KillTerminal => Get(nameof(KillTerminal));
    public static string ClearTerminal => Get(nameof(ClearTerminal));
    public static string MaximizeRestorePanel => Get(nameof(MaximizeRestorePanel));
    public static string HidePanel => Get(nameof(HidePanel));
    public static string ResizeTerminalPanel => Get(nameof(ResizeTerminalPanel));
    public static string ScrollTerminalHistory => Get(nameof(ScrollTerminalHistory));

    public static string Label(string value) => value switch
    {
        TerminalIds.NewTab => NewTab, TerminalIds.ClosePane => ClosePane, TerminalIds.SplitRight => SplitRight, TerminalIds.SplitDown => SplitDown,
        TerminalIds.Search => Search, TerminalIds.Copy => Copy, TerminalIds.Paste => Paste, TerminalIds.ToggleTabBar => ToggleTabBar, TerminalIds.SwapPanes => SwapPanes,
        TerminalIds.NewWindow => NewWindow, TerminalIds.Settings => Settings, TerminalIds.Fullscreen => Fullscreen, TerminalIds.NextPane => NextPane, TerminalIds.PreviousPane => PreviousPane,
        TerminalIds.NextTab => NextTab, TerminalIds.PreviousTab => PreviousTab, TerminalIds.FocusLeft => FocusLeft, TerminalIds.FocusRight => FocusRight,
        TerminalIds.FocusUp => FocusUp, TerminalIds.FocusDown => FocusDown, TerminalIds.RenameTab => RenameTab, TerminalIds.NextMatch => NextMatch, TerminalIds.PreviousMatch => PreviousMatch,
        TerminalIds.PreviousPrompt => PreviousPrompt, TerminalIds.NextPrompt => NextPrompt, TerminalIds.SelectLastOutput => SelectLastOutput, TerminalIds.CopyLastOutput => CopyLastOutput,
        TerminalIds.Hints => Hints, TerminalIds.ZoomPane => ZoomPane, TerminalIds.EqualizePanes => EqualizePanes,
        TerminalIds.ResizePaneLeft => ResizePaneLeft, TerminalIds.ResizePaneRight => ResizePaneRight, TerminalIds.ResizePaneUp => ResizePaneUp, TerminalIds.ResizePaneDown => ResizePaneDown,
        TerminalIds.CommandPalette => CommandPalette,
        TerminalIds.IncreaseFont => IncreaseFont, TerminalIds.DecreaseFont => DecreaseFont, TerminalIds.ResetFont => ResetFont,
        TerminalIds.Workspace => Workspace, TerminalIds.General => General, TerminalIds.Tabs => Tabs, TerminalIds.Panes => Panes, TerminalIds.Terminal => Terminal,
        TerminalIds.Profiles => Profiles, TerminalIds.Font => Font, TerminalIds.Cursor => Cursor, TerminalIds.Keybindings => Keybindings, TerminalIds.Preferences => Preferences,
        TerminalIds.Appearance => Appearance, TerminalIds.Notifications => Notifications, TerminalIds.Animation => Animation, TerminalIds.Updates => Updates, TerminalIds.Advanced => Advanced,
        TerminalIds.Environment => Environment, TerminalIds.Imports => Imports, TerminalIds.RestoreWorkspace => RestoreWorkspace, TerminalIds.CloseLastTab => CloseLastTab,
        TerminalIds.WorkingDirectory => WorkingDirectory, TerminalIds.VerticalTabs => VerticalTabs, TerminalIds.TabBarVisible => TabBarVisible, TerminalIds.FocusOnHover => FocusOnHover,
        TerminalIds.HideMouseWhenTyping => HideMouseWhenTyping, TerminalIds.Minimap => Minimap, TerminalIds.Scrollback => Scrollback, TerminalIds.ScrollbackMode => ScrollbackMode, TerminalIds.CopyOnSelect => CopyOnSelect, TerminalIds.Bell => Bell, TerminalIds.KeyDebug => KeyDebug,
        TerminalIds.NewProfile => NewProfile, TerminalIds.DiscoverProfiles => DiscoverProfiles, TerminalIds.ImportAlacritty => ImportAlacritty,
        TerminalIds.ProfileName => ProfileName, TerminalIds.ProfileArguments => ProfileArguments, TerminalIds.ProfileDirectory => ProfileDirectory, TerminalIds.ProfileEnvironment => ProfileEnvironment,
        TerminalIds.ProfileShell => ProfileShell, TerminalIds.DefaultProfile => DefaultProfile, TerminalIds.FontFamily => FontFamily, TerminalIds.FontSize => FontSize, TerminalIds.BlinkingCursor => BlinkingCursor, TerminalIds.Transitions => Transitions,
        TerminalIds.BackgroundOpacity => BackgroundOpacity, TerminalIds.BackgroundBlur => BackgroundBlur,
        TerminalIds.UiFontFamily => UiFontFamily, TerminalIds.UiFontSize => UiFontSize,
        TerminalIds.ResetKeys => ResetKeys, TerminalIds.Theme => Theme, TerminalIds.UiStyle => UiStyle, TerminalIds.AutoUpdate => AutoUpdate, TerminalIds.UpdateUrl => UpdateUrl, TerminalIds.CheckUpdate => CheckUpdate,
        TerminalIds.InstallUpdate => InstallUpdate, TerminalIds.RemoteControl => RemoteControl, TerminalIds.RemoteName => RemoteName, TerminalIds.EnvironmentVariables => EnvironmentVariables, TerminalIds.TabTitle => TabTitle, TerminalIds.TabGroup => TabGroup,
        TerminalIds.ProfileSelection => TerminalIds.ProfileSelection, TerminalIds.EnvironmentName => TerminalIds.EnvironmentName, TerminalIds.EnvironmentValue => TerminalIds.EnvironmentValue, TerminalIds.AddEnvironment => TerminalIds.AddEnvironment, TerminalIds.RemoveEnvironment => TerminalIds.RemoveEnvironment,
        TerminalIds.RenameGroup => RenameGroup, TerminalIds.DissolveGroup => DissolveGroup, TerminalIds.NoGroup => NoGroup,
        TerminalIds.Save => Save, TerminalIds.Close => Close, TerminalIds.Back => Back, TerminalIds.OpenConfigFile => Get("OpenConfigFileMenu"), TerminalIds.OpenConfigPath => OpenConfigPath,
        TerminalIds.ImportAlacrittyConfig => ImportAlacrittyConfig, TerminalIds.SettingsSearch => SettingsSearch, TerminalIds.ClearSearch => ClearSearch, TerminalIds.Minimize => Minimize, TerminalIds.Maximize => Maximize,
        TerminalIds.CloseWindow => CloseWindow, TerminalIds.PinUnpin => PinUnpin, TerminalIds.SetGroup => SetGroup, TerminalIds.DuplicateTab => DuplicateTab, TerminalIds.CloseTab => CloseTab,
        TerminalIds.SelectAll => SelectAll, TerminalIds.HidePane => HidePane, TerminalIds.ShowHiddenPanes => ShowHiddenPanes, TerminalIds.About => About, TerminalIds.Quit => Quit,
        TerminalIds.Input => Input, TerminalIds.Cancel => Cancel, TerminalIds.Apply => Apply, TerminalIds.System => System,
        TerminalIds.Case => Case, TerminalIds.Word => Word, TerminalIds.Regex => Regex, TerminalIds.Previous => Previous, TerminalIds.Next => Next,
        "dark" => Get("ThemeDark"), "light" => Get("ThemeLight"), "solarized" => Get("ThemeSolarized"),
        "block" => Get("CursorBlock"), "beam" => Get("CursorBeam"), "underline" => Get("CursorUnderline"),
        "ring" => Get("ScrollbackRing"), "page" => Get("ScrollbackPage"),
        var group when group.Length > TerminalIds.GroupPrefix.Length && group.StartsWith(TerminalIds.GroupPrefix, StringComparison.Ordinal) => group[TerminalIds.GroupPrefix.Length..],
        _ => value
    };

    public static string IncompleteOption(string argument) => Format(nameof(IncompleteOption), argument);
    public static string UnknownOption(string argument) => Format(nameof(UnknownOption), argument);
    public static string RemoteControlError(string message) => Format(nameof(RemoteControlError), message);
    public static string CannotStartTerminal(string message) => Format(nameof(CannotStartTerminal), message);
    public static string CannotWriteTerminal(string message) => Format(nameof(CannotWriteTerminal), message);
    public static string ShortcutAssigned(string action) => Format(nameof(ShortcutAssigned), action);
    public static string DuplicateTabTitle(string title) => Format(nameof(DuplicateTabTitle), title);
    public static string NewProfileName(int number) => Format(nameof(NewProfileName), number);
    public static string WindowTitle(string title) => Format(nameof(WindowTitle), title);
    public static string UpdateAvailable(Version version) => Format(nameof(UpdateAvailable), version);
    public static string SessionTabTitle(string name, int number) => Format(nameof(SessionTabTitle), name, number);

    internal static string Protocol(string code, string key) => code + ":" + Get("Graphics" + key);
    internal static string Protocol(string code, string key, int error) => code + ":" + Format("Graphics" + key, error);

    private static string Format(string key, params object[] arguments) => string.Format(CultureInfo.CurrentCulture, Get(key), arguments);

    private static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new InvalidOperationException("Missing terminal string: " + key);
}
