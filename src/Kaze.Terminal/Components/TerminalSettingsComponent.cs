namespace Kaze.Terminal;

using System.Globalization;
using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

internal sealed class TerminalSettingsComponent(Application app) : TerminalUiComponent(app)
{
    private Dictionary<string, object?>? settingsBaseline;
    private readonly HashSet<string> settingsChanges = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> settingsProfileNames = new(StringComparer.Ordinal);
    private bool settingsDirtyBefore;
    private bool settingsSavedBefore;
    private int settingsRevision;
    private string? settingsError;

    public override UiElement Render()
        => Ui.Stack(
            Ui.Custom(this.RenderSettingsHeader),
            TerminalUi.SettingsNavigation(SettingsGroups, () => (int)this.State.settingsPage, () => this.State.hover, () => this.State.Palette, () => this.State.settingsLabelFont, () => this.State.smallFont,
                (label, row) => this.State.settingsRects.Add((label, row.ToSkRect())), () => this.State.settingsSidebarWidth, () => this.State.settingsNavigationScroll, () => this.State.settingsNavigationReveal,
                (scroll, maximum) => { this.State.settingsNavigationScroll = scroll; this.State.settingsNavigationMax = maximum; this.State.settingsNavigationReveal = false; }),
            Ui.Custom(this.RenderSettingsContent),
            Ui.Component(() => this.app.ui.Font),
            Ui.Custom(context => this.DrawDropdown(context.Canvas, context.Bounds.ToSkRect())));

    internal static readonly TerminalUiSettingsGroup[] SettingsGroups =
    [
        new(TerminalIds.Workspace, [TerminalIds.General, TerminalIds.Tabs, TerminalIds.Panes]),
        new(TerminalIds.Terminal, [TerminalIds.Terminal, TerminalIds.Profiles, TerminalIds.Font, TerminalIds.Cursor, TerminalIds.Keybindings]),
        new(TerminalIds.Preferences, [TerminalIds.Appearance, TerminalIds.Notifications, TerminalIds.Animation, TerminalIds.Updates]),
        new(TerminalIds.Advanced, [TerminalIds.Environment, TerminalIds.Imports])
    ];

    internal (string Label, string Value)[] SettingsRows(TerminalSettingsPage? page = null)
    {
        return (page ?? this.State.settingsPage) switch
        {
            TerminalSettingsPage.General => [(TerminalIds.RestoreWorkspace, this.app.config.RestoreWorkspace.ToString()), (TerminalIds.CloseLastTab, this.app.config.CloseOnLastTab.ToString()), (TerminalIds.WorkingDirectory, this.app.config.WorkingDirectory ?? "")],
            TerminalSettingsPage.Tabs => [(TerminalIds.VerticalTabs, this.app.config.VerticalTabs.ToString()), (TerminalIds.TabBarVisible, this.app.config.TabBarVisible.ToString())],
            TerminalSettingsPage.Panes => [(TerminalIds.FocusOnHover, this.app.config.FocusOnHover.ToString()), (TerminalIds.Minimap, this.app.config.ShowMinimap.ToString())],
            TerminalSettingsPage.Terminal => [(TerminalIds.Scrollback, this.app.config.Scrollback.ToString()), (TerminalIds.ScrollbackMode, this.app.config.ScrollbackMode == TerminalScrollbackMode.PageBuffer ? "page" : "ring"), (TerminalIds.CopyOnSelect, this.app.config.CopyOnSelect.ToString()), (TerminalIds.HideMouseWhenTyping, this.app.config.HideMouseWhenTyping.ToString()), (TerminalIds.Bell, this.app.config.Bell.ToString()), (TerminalIds.KeyDebug, this.app.config.KeyDebug.ToString())],
            TerminalSettingsPage.Profiles => new[] { (TerminalIds.DefaultProfile, this.app.config.DefaultProfile ?? TerminalIds.System) }.Concat(this.app.config.Profiles.Select(profile => (profile.Name, profile.Shell))).Concat([(TerminalIds.NewProfile, TerminalStrings.Add), (TerminalIds.DiscoverProfiles, TerminalStrings.Run), (TerminalIds.ImportAlacritty, TerminalStrings.Browse)]).Concat(this.State.editProfile is null ? [] : [(TerminalIds.ProfileName, this.State.editProfile.Name), (TerminalIds.ProfileShell, this.State.editProfile.Shell), (TerminalIds.ProfileArguments, string.Join(" ", this.State.editProfile.Arguments)), (TerminalIds.ProfileDirectory, this.State.editProfile.WorkingDirectory ?? ""), (TerminalIds.ProfileEnvironment, EnvironmentText(this.State.editProfile.Environment))]).ToArray(),
            TerminalSettingsPage.Font => [(TerminalIds.FontFamily, this.app.config.FontFamily ?? TerminalConfiguration.DefaultFontFamily), (TerminalIds.FontSize, this.app.config.FontSize.ToString()), (TerminalIds.UiFontFamily, this.app.config.UiFontFamily ?? TerminalIds.System), (TerminalIds.UiFontSize, this.app.config.UiFontSize.ToString())],
            TerminalSettingsPage.Cursor => [(TerminalIds.Cursor, this.app.config.Cursor), (TerminalIds.BlinkingCursor, this.app.config.BlinkingCursor.ToString())],
            TerminalSettingsPage.Keybindings => TerminalKeyBindings.Defaults.Keys.Select(action => (TerminalIds.KeyPrefix + action, this.State.keyCapture == action ? TerminalStrings.PressShortcut : this.app.config.KeyBindings.GetValueOrDefault(action) ?? TerminalKeyBindings.Defaults[action])).Append((TerminalIds.ResetKeys, TerminalStrings.Reset)).ToArray(),
            TerminalSettingsPage.Appearance => [(TerminalIds.UiStyle, TerminalUiStyles.Name(this.app.config.UiStyle)), (TerminalIds.UiFontFamily, this.app.config.UiFontFamily ?? TerminalIds.System), (TerminalIds.UiFontSize, this.app.config.UiFontSize.ToString()), (TerminalIds.BackgroundOpacity, this.app.config.BackgroundOpacity.ToString()), (TerminalIds.BackgroundBlur, this.app.config.BackgroundBlur.ToString()), (TerminalIds.Theme, this.app.config.Theme)],
            TerminalSettingsPage.Notifications => [(TerminalIds.Notifications, this.app.config.Notifications.ToString())],
            TerminalSettingsPage.Animation => [(TerminalIds.BlinkingCursor, this.app.config.BlinkingCursor.ToString()), (TerminalIds.Transitions, this.app.config.Transitions.ToString())],
            TerminalSettingsPage.Updates => [(TerminalIds.AutoUpdate, this.app.config.AutoUpdate.ToString()), (TerminalIds.UpdateUrl, this.app.config.UpdateUrl ?? ""), (TerminalIds.CheckUpdate, TerminalStrings.Run), (TerminalIds.InstallUpdate, TerminalStrings.Run)],
            TerminalSettingsPage.Environment => [(TerminalIds.EnvironmentVariables, EnvironmentText(this.app.config.Environment)), (TerminalIds.RemoteControl, this.app.config.RemoteControl.ToString()), (TerminalIds.RemoteName, this.app.config.RemoteName ?? "")],
            TerminalSettingsPage.Imports => [(TerminalIds.ImportAlacritty, TerminalStrings.Browse)],
            _ => throw new ArgumentOutOfRangeException(nameof(page), page, null)
        };
    }

    internal void Setting(string label)
    {
        var before = this.SettingsSnapshot();
        var revision = this.settingsRevision;
        this.SettingCore(label);
        this.TrackSettingsChanges(before, revision);
    }

    private void SettingCore(string label)
    {
        if (label is not (TerminalIds.SettingsSearch or TerminalIds.ClearSearch) && this.State.settingsDropdown is not null) this.CloseDropdown();
        if (label == TerminalIds.ClearSearch) { this.State.settingsQuery = ""; this.State.settingsScroll = 0; this.State.settingsSearchIndex = 0; this.State.settingsSearch = true; return; }
        if (label == TerminalIds.SettingsSearch) { if (!this.FinishField()) return; this.State.settingsSearch = true; this.State.keyCapture = null; return; }
        if (label == TerminalIds.Save) { this.SaveSettings(); return; }
        if (label == TerminalIds.Close || label == TerminalIds.Back) { this.CloseSettings(); return; }
        if (label == TerminalIds.OpenConfigFile) { if (this.FinishField()) this.app.services.OpenConfigFile(); return; }
        if (label.StartsWith(TerminalIds.PagePrefix, StringComparison.Ordinal))
        {
            var page = (TerminalSettingsPage)int.Parse(label[TerminalIds.PagePrefix.Length..]);
            if (!Enum.IsDefined(page))
            {
                throw new ArgumentOutOfRangeException(nameof(label), label, null);
            }
            if (!this.FinishField()) return;
            this.SelectPage(page); return;
        }
        if (this.State.settingsQuery.Length > 0)
        {
            var result = this.SearchResults().FirstOrDefault(value => value.Label == label);
            if (result.Label is not null)
            {
                if (!this.FinishField()) return;
                var matchingTheme = label == TerminalIds.Theme ? this.Themes.Where(theme => theme.Name.Contains(this.State.settingsQuery, StringComparison.OrdinalIgnoreCase) || theme.Id.Contains(this.State.settingsQuery, StringComparison.OrdinalIgnoreCase)).ToArray() : [];
                this.SelectPage(result.Page);
                this.State.settingsHighlight = matchingTheme.Length == 1 ? TerminalIds.ThemePrefix + matchingTheme[0].Id : label;
                this.RevealSetting(label);
                if (label == TerminalIds.UiStyle) this.ToggleDropdown(label);
                else if (IsFontField(label)) this.app.ui.Font.FocusFont(label);
                else if (IsEditable(label) || this.State.settingsPage == TerminalSettingsPage.Profiles && this.app.config.Profiles.Any(profile => profile.Name == label)) this.Setting(label);
                return;
            }
        }
        if (this.State.settingField == label) return;
        if (!this.FinishField()) return;
        if (label.StartsWith(TerminalIds.ThemePrefix, StringComparison.Ordinal))
        {
            var id = label[TerminalIds.ThemePrefix.Length..];
            if (this.Themes.Any(theme => theme.Id == id)) this.SetTheme(id);
            return;
        }
        if (IsFontField(label)) { this.app.ui.Font.FocusFont(label); return; }
        if (label == TerminalIds.ImportAlacritty) { this.BeginEdit(label, TerminalAlacrittyImport.DefaultPath() ?? ""); return; }
        if (this.State.settingsPage == TerminalSettingsPage.Keybindings)
        {
            if (label.StartsWith(TerminalIds.KeyPrefix, StringComparison.Ordinal)) { this.State.keyCapture = label[TerminalIds.KeyPrefix.Length..]; this.State.error = null; }
            if (label == TerminalIds.ResetKeys) { this.app.config.KeyBindings.Clear(); this.SaveSettings(); }
            return;
        }
        if (this.State.settingsPage == TerminalSettingsPage.Profiles)
        {
            if (label == TerminalIds.NewProfile) { this.app.ui.Menu.ExecuteMenu(label); this.State.editProfile = this.app.config.Profiles.LastOrDefault(); this.MarkDirty(); this.RevealSetting(TerminalIds.ProfileName); return; }
            if (label == TerminalIds.DiscoverProfiles) { this.app.services.DiscoverProfiles(); this.MarkDirty(); return; }
            if (label == TerminalIds.ProfileSelection) { this.ToggleDropdown(label); return; }
            var profile = this.app.config.Profiles.FirstOrDefault(value => value.Name == label);
            if (profile is not null) { this.State.editProfile = profile; this.State.settingsHighlight = label; this.State.settingField = null; this.State.settingsScroll = 0; return; }
            if (this.State.editProfile is not null && label is TerminalIds.ProfileName or TerminalIds.ProfileShell or TerminalIds.ProfileArguments or TerminalIds.ProfileDirectory or TerminalIds.ProfileEnvironment)
            {
                this.BeginEdit(label);
                return;
            }
        }
        switch (label)
        {
            case TerminalIds.RestoreWorkspace: this.app.config.RestoreWorkspace = !this.app.config.RestoreWorkspace; break;
            case TerminalIds.CloseLastTab: this.app.config.CloseOnLastTab = !this.app.config.CloseOnLastTab; break;
            case TerminalIds.VerticalTabs: this.app.config.VerticalTabs = !this.app.config.VerticalTabs; break;
            case TerminalIds.TabBarVisible: this.app.config.TabBarVisible = !this.app.config.TabBarVisible; break;
            case TerminalIds.CopyOnSelect: this.app.config.CopyOnSelect = !this.app.config.CopyOnSelect; break;
            case TerminalIds.ScrollbackMode:
                this.SelectDropdownOption(TerminalIds.ScrollbackMode, this.app.config.ScrollbackMode == TerminalScrollbackMode.RingBuffer ? "page" : "ring"); return;
            case TerminalIds.FocusOnHover: this.app.config.FocusOnHover = !this.app.config.FocusOnHover; break;
            case TerminalIds.HideMouseWhenTyping: this.app.config.HideMouseWhenTyping = !this.app.config.HideMouseWhenTyping; this.app.inputController.Mouse.RefreshCursor(); break;
            case TerminalIds.Minimap: this.app.config.ShowMinimap = !this.app.config.ShowMinimap; break;
            case TerminalIds.Notifications: this.app.config.Notifications = !this.app.config.Notifications; break;
            case TerminalIds.Bell: this.app.config.Bell = !this.app.config.Bell; break;
            case TerminalIds.KeyDebug: this.app.config.KeyDebug = !this.app.config.KeyDebug; break;
            case TerminalIds.RemoteControl: this.app.config.RemoteControl = !this.app.config.RemoteControl; this.app.services.StartRemote(); break;
            case TerminalIds.AutoUpdate: this.app.config.AutoUpdate = !this.app.config.AutoUpdate; break;
            case TerminalIds.CheckUpdate: this.app.services.CheckUpdate(); break;
            case TerminalIds.InstallUpdate: this.app.services.InstallUpdate(); break;
            case TerminalIds.BlinkingCursor: this.app.config.BlinkingCursor = !this.app.config.BlinkingCursor; break;
            case TerminalIds.Transitions: this.app.config.Transitions = !this.app.config.Transitions; break;
            case TerminalIds.BackgroundBlur: this.app.config.BackgroundBlur = !this.app.config.BackgroundBlur; break;
            case TerminalIds.Theme:
                var themes = this.Themes;
                var theme = themes.Select((value, index) => (value, index)).First(value => value.value.Id == TerminalThemeIds.NormalizeShared(this.app.config.Theme)).index;
                this.SetTheme(themes[(theme + 1) % themes.Count].Id);
                return;
            case TerminalIds.UiStyle: this.SelectDropdownOption(label, this.app.config.UiStyle == TerminalUiStyle.Default ? "winui3" : "default"); return;
            case TerminalIds.Cursor: this.SelectDropdownOption(label, this.app.config.Cursor == "block" ? "beam" : this.app.config.Cursor == "beam" ? "underline" : "block"); return;
            case TerminalIds.DefaultProfile:
                var profiles = this.app.config.Profiles;
                if (profiles.Count == 0) return;
                var current = profiles.FindIndex(profile => profile.Name == this.app.config.DefaultProfile);
                this.SelectDropdownOption(label, current + 1 < profiles.Count ? profiles[current + 1].Name : TerminalIds.System); return;
            default: if (IsEditable(label)) this.BeginEdit(label); return;
        }
        this.MarkDirty();
    }

    private void SetTheme(string id)
    {
        if (this.app.config.Theme == id) return;
        this.app.config.SetTheme(id);
        this.MarkDirty();
        this.app.Invalidate();
    }

    internal bool ApplySetting()
    {
        var before = this.SettingsSnapshot();
        var revision = this.settingsRevision;
        var previousError = this.State.error;
        var result = this.ApplySettingCore();
        if (!result && this.State.error is not null && this.State.error != previousError) this.settingsError = this.State.error;
        if (result) this.settingsError = null;
        this.TrackSettingsChanges(before, revision);
        return result;
    }

    private bool ApplySettingCore()
    {
        var field = this.State.settingField;
        if (field is null) return true;
        this.SyncEnvironment();
        var changed = this.State.settingValue != this.State.settingsOriginal;
        switch (this.State.settingField)
        {
            case TerminalIds.FontFamily: this.app.config.FontFamily = TerminalFontOptions.TerminalConfigurationValue(this.State.settingValue); break;
            case TerminalIds.FontSize: if (float.TryParse(this.State.settingValue, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var size)) this.app.config.FontSize = Math.Clamp(size, 8, 40); else { this.State.error = TerminalStrings.FontSizeMustBeNumber; return false; } break;
            case TerminalIds.UiFontFamily: this.app.config.UiFontFamily = TerminalFontOptions.ConfigurationValue(this.State.settingValue); break;
            case TerminalIds.UiFontSize:
                if (!float.TryParse(this.State.settingValue, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var uiSize) || !float.IsFinite(uiSize))
                {
                    this.State.error = TerminalStrings.UiFontSizeMustBeNumber;
                    return false;
                }
                this.app.config.UiFontSize = uiSize;
                break;
            case TerminalIds.BackgroundOpacity:
                if (!float.TryParse(this.State.settingValue, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out var opacity) || !float.IsFinite(opacity) || opacity < 0 || opacity > 1)
                {
                    this.State.error = TerminalStrings.BackgroundOpacityMustBeNumber;
                    return false;
                }
                this.app.config.BackgroundOpacity = opacity;
                break;
            case TerminalIds.Scrollback: if (int.TryParse(this.State.settingValue, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var scroll)) this.app.config.Scrollback = TerminalScrollbackModes.NormalizeLimit(scroll); else { this.State.error = TerminalStrings.ScrollbackMustBeWhole; return false; } break;
            case TerminalIds.WorkingDirectory: this.app.config.WorkingDirectory = this.State.settingValue; break;
            case TerminalIds.TabTitle: if ((this.State.contextTab ?? this.app.layout.Active) is { } tab) { tab.Title = this.State.settingValue; this.app.layout.Notify(); } this.State.contextTab = null; break;
            case TerminalIds.TabGroup:
                if ((this.State.contextTab ?? this.app.layout.Active) is { } group && !this.app.layout.SetTabGroup(group, this.State.settingValue))
                {
                    this.State.error = TerminalStrings.InvalidGroupName;
                    return false;
                }
                this.State.contextTab = null;
                break;
            case TerminalIds.RenameGroup:
                if (this.State.contextGroup is not { } groupName || !this.app.layout.RenameGroup(groupName, this.State.settingValue))
                {
                    this.State.error = TerminalStrings.InvalidGroupName;
                    return false;
                }
                this.State.contextGroup = null;
                break;
            case TerminalIds.ProfileShell: if (this.State.editProfile is not null) this.State.editProfile.Shell = this.State.settingValue; break;
            case TerminalIds.ProfileName:
                if (this.State.editProfile is not null)
                {
                    if (this.app.config.DefaultProfile == this.State.editProfile.Name) this.app.config.DefaultProfile = this.State.settingValue;
                    this.State.editProfile.Name = this.State.settingValue;
                }
                break;
            case TerminalIds.ProfileArguments: if (this.State.editProfile is not null) this.State.editProfile.Arguments = this.State.settingValue.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList(); break;
            case TerminalIds.ProfileDirectory: if (this.State.editProfile is not null) this.State.editProfile.WorkingDirectory = this.State.settingValue; break;
            case TerminalIds.ProfileEnvironment: if (this.State.editProfile is not null && !ApplyEnvironment(this.State.editProfile.Environment, this.State.settingValue)) return false; break;
            case TerminalIds.EnvironmentVariables: if (!ApplyEnvironment(this.app.config.Environment, this.State.settingValue)) return false; break;
            case TerminalIds.ImportAlacritty: try { TerminalAlacrittyImport.Import(this.State.settingValue, this.app.config); this.MarkDirty(); this.SaveSettings(false); } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { this.State.error = exception.Message; return false; } break;
            case TerminalIds.UpdateUrl: this.app.config.UpdateUrl = this.State.settingValue; break;
            case TerminalIds.RemoteName: this.app.config.RemoteName = this.State.settingValue; break;
        }
        if (changed && field is not (TerminalIds.TabGroup or TerminalIds.RenameGroup)) this.MarkDirty();
        if (field is TerminalIds.UiFontFamily or TerminalIds.UiFontSize) this.State.SyncFonts();
        this.State.error = null;
        if (field is TerminalIds.EnvironmentVariables or TerminalIds.ProfileEnvironment) this.State.settingsEnvironmentTarget = null;
        return true;
    }

    internal void ToggleSettings()
    {
        if (this.State.settingsVisible) { this.CloseSettings(); return; }
        this.State.settingsVisible = true;
        this.BeginSettingsChanges();
        this.State.settingsSearch = false;
        this.State.settingField = null;
        this.State.fontDropdownOpen = false;
        this.app.Invalidate();
    }

    internal void CloseSettings()
    {
        this.DiscardField();
        this.CloseDropdown();
        if (this.settingsBaseline is { } baseline)
        {
            if (this.settingsChanges.Count > 0)
            {
                var current = TerminalKazeConfiguration.Snapshot(this.app.config);
                foreach (var field in this.settingsChanges)
                {
                    if (field.StartsWith("profiles\0", StringComparison.Ordinal)) continue;
                    var parts = field.Split('\0', 2);
                    if (parts.Length == 2 && current[parts[0]] is Dictionary<string, string> values)
                    {
                        var previous = (Dictionary<string, string>)baseline[parts[0]]!;
                        if (previous.TryGetValue(parts[1], out var value)) values[parts[1]] = value;
                        else values.Remove(parts[1]);
                    }
                    else if (baseline.TryGetValue(field, out var value)) current[field] = value;
                }
                TerminalKazeConfiguration.RestoreProfileFields(baseline, current, this.settingsChanges, this.settingsProfileNames);
                if (this.settingsChanges.Contains("colors.theme")) current["colors.theme_mode"] = baseline["colors.theme_mode"];
                if (!TerminalKazeConfiguration.SameSnapshot(current, TerminalKazeConfiguration.Snapshot(this.app.config)))
                {
                    TerminalKazeConfiguration.ApplySnapshot(this.app.config, current);
                    foreach (var application in this.app.manager.Applications) application.sessions.ApplyConfiguration();
                    if (this.app.manager.Primary == this.app && this.settingsChanges.Contains("kaze.remote_control")) this.app.services.StartRemote();
                }
                if (TerminalKazeConfiguration.SameSnapshot(current, baseline))
                {
                    foreach (var application in this.app.manager.Applications)
                    {
                        application.State.settingsDirty = this.settingsDirtyBefore;
                        application.State.settingsSaved = this.settingsSavedBefore;
                    }
                }
            }
        }
        if (this.State.editProfile is not null && !this.app.config.Profiles.Contains(this.State.editProfile)) this.State.editProfile = this.app.config.Profile() ?? this.app.config.Profiles.FirstOrDefault();
        this.State.settingsVisible = false;
        this.State.settingsSearch = false;
        this.State.keyCapture = null;
        this.settingsBaseline = null;
        this.settingsChanges.Clear();
        this.settingsProfileNames.Clear();
        this.app.Invalidate();
    }

    internal void DiscardField()
    {
        if (this.State.error is not null && this.State.error == this.settingsError) this.State.error = null;
        this.settingsError = null;
        this.State.settingField = null;
        this.State.settingValue = this.State.settingsOriginal = string.Empty;
        this.State.settingsText = null;
        this.State.settingsInputDragging = false;
        this.State.settingsEnvironmentTarget = null;
        this.State.settingsEnvironmentField = null;
        this.State.settingsEnvironmentSource = null;
        this.State.settingsEnvironment.Clear();
        this.State.settingsEnvironmentOffset = 0;
        this.State.fontDropdownOpen = false;
        this.app.Invalidate();
    }

    private Dictionary<string, object?>? SettingsSnapshot()
    {
        if (!this.State.settingsVisible) return null;
        if (this.settingsBaseline is null) this.BeginSettingsChanges();
        return TerminalKazeConfiguration.Snapshot(this.app.config);
    }

    private void BeginSettingsChanges()
    {
        this.settingsBaseline = TerminalKazeConfiguration.Snapshot(this.app.config);
        this.settingsChanges.Clear();
        this.settingsProfileNames.Clear();
        this.settingsDirtyBefore = this.State.settingsDirty;
        this.settingsSavedBefore = this.State.settingsSaved;
        this.settingsRevision++;
    }

    private void TrackSettingsChanges(Dictionary<string, object?>? before, int revision)
    {
        if (before is null || revision != this.settingsRevision) return;
        var after = TerminalKazeConfiguration.Snapshot(this.app.config);
        foreach (var entry in before)
        {
            var value = after[entry.Key];
            if (TerminalKazeConfiguration.Equal(entry.Value, value)) continue;
            if (entry.Key == "profiles" && entry.Value is List<TerminalKazeConfiguration.ProfileValue> previousProfiles && value is List<TerminalKazeConfiguration.ProfileValue> currentProfiles)
            {
                foreach (var field in TerminalKazeConfiguration.ChangedProfileFields(previousProfiles, currentProfiles))
                {
                    var parts = field.Split('\0', 4);
                    var original = this.settingsProfileNames.FirstOrDefault(name => name.Value == parts[1]).Key ?? parts[1];
                    if (parts.Length == 4 && parts[2] == "name") { this.settingsProfileNames[original] = parts[3]; continue; }
                    if (original != parts[1]) { parts[1] = original; this.settingsChanges.Add(string.Join("\0", parts)); }
                    else this.settingsChanges.Add(field);
                }
            }
            else if (entry.Value is Dictionary<string, string> previous && value is Dictionary<string, string> current)
            {
                foreach (var key in previous.Keys.Union(current.Keys, StringComparer.Ordinal))
                {
                    var had = previous.TryGetValue(key, out var old);
                    var has = current.TryGetValue(key, out var next);
                    if (had != has || old != next) this.settingsChanges.Add(entry.Key + "\0" + key);
                }
            }
            else this.settingsChanges.Add(entry.Key);
        }
    }

    internal void SaveSettings(bool commit = true)
    {
        if (commit && !this.FinishField()) return;
        try
        {
            this.app.SaveConfiguration();
            this.State.error = null;
            this.State.settingsSaved = this.app.config.ConfigurationConflicts.Count == 0;
            this.State.settingsDirty = !this.State.settingsSaved;
            this.app.ConfigurationStatus();
            if (this.State.settingsVisible) this.BeginSettingsChanges();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { this.State.error = exception.Message; }
        this.app.Invalidate();
    }

    internal void SelectPage(TerminalSettingsPage page)
    {
        this.CloseDropdown();
        this.State.settingsText = null;
        this.State.settingsInputDragging = false;
        this.State.settingsEnvironmentTarget = null;
        this.State.settingsEnvironmentField = null;
        this.State.settingsEnvironmentOffset = 0;
        this.State.settingsPage = page; this.State.settingsScroll = 0; this.State.keyCapture = null; this.State.settingsSearch = false; this.State.settingsQuery = "";
        this.State.settingsHighlight = null; this.State.settingsSearchIndex = 0; this.State.settingsRevealLabel = null; this.State.fontDropdownOpen = false; this.State.settingsNavigationReveal = true;
        if (page == TerminalSettingsPage.Profiles && (this.State.editProfile is null || !this.app.config.Profiles.Contains(this.State.editProfile))) this.State.editProfile = this.app.config.Profile() ?? this.app.config.Profiles.FirstOrDefault();
    }

    internal (TerminalSettingsPage Page, string Label, string Value)[] SearchResults()
    {
        if (this.State.settingsQuery.Length == 0) return [];
        var query = this.State.settingsQuery;
        var matches = Enum.GetValues<TerminalSettingsPage>().SelectMany(page => this.SettingsRows(page).Where(value =>
            SettingsLabel(value.Label).Contains(query, StringComparison.OrdinalIgnoreCase) || value.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            TerminalStrings.Label(SettingsGroups.SelectMany(group => group.Pages).ElementAt((int)page)).Contains(query, StringComparison.OrdinalIgnoreCase) ||
            value.Value.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            value.Label == TerminalIds.UiStyle && this.DropdownOptions(value.Label).Any(option => option.Label.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
            value.Label == TerminalIds.Theme && this.Themes.Any(theme => theme.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || theme.Id.Contains(query, StringComparison.OrdinalIgnoreCase))).Select(value => (page, value.Label, value.Value)));
        return matches.GroupBy(value => value.Label).Select(group => group.OrderBy(value => value.Label switch
        {
            TerminalIds.BlinkingCursor => value.page == TerminalSettingsPage.Cursor ? 0 : 1,
            TerminalIds.ImportAlacritty => value.page == TerminalSettingsPage.Imports ? 0 : 1,
            _ => 0
        }).First()).ToArray();
    }

    internal bool FinishField()
    {
        if (this.State.settingField is null) return true;
        if (IsFontField(this.State.settingField))
        {
            if (!this.ApplySetting()) return false;
            this.app.ui.Font.FinishFontEditing(false);
            return true;
        }
        if (!this.ApplySetting()) return false;
        this.State.settingField = null;
        this.State.settingsText = null;
        this.State.settingsEnvironmentTarget = null;
        this.State.settingsInputDragging = false;
        return true;
    }

    internal string? PendingConflict()
    {
        var field = this.State.settingField;
        if (field is null || this.State.settingValue == this.State.settingsOriginal) return null;
        var current = this.SettingsRows().FirstOrDefault(row => row.Label == field).Value;
        if (current is null) return null;
        if (IsFontField(field))
        {
            if (TerminalFontOptions.ConfigurationValue(this.State.settingsOriginal) == TerminalFontOptions.ConfigurationValue(current) ||
                TerminalFontOptions.ConfigurationValue(this.State.settingValue) == TerminalFontOptions.ConfigurationValue(current)) return null;
        }
        else if (this.State.settingsOriginal == current || this.State.settingValue == current) return null;
        return field switch
        {
            TerminalIds.FontFamily => "font.family", TerminalIds.FontSize => "font.size", TerminalIds.Scrollback => "terminal.scrollback_lines",
            TerminalIds.UiFontFamily => "kaze.ui_font_family", TerminalIds.UiFontSize => "kaze.ui_font_size",
            TerminalIds.BackgroundOpacity => "appearance.background_opacity",
            TerminalIds.WorkingDirectory => "terminal.working_directory", TerminalIds.UpdateUrl => "kaze.update_url", TerminalIds.RemoteName => "kaze.remote_name",
            TerminalIds.EnvironmentVariables => "terminal.env",
            TerminalIds.ProfileName when this.State.editProfile is { } profile => "profiles\0" + profile.Name + "\0name",
            TerminalIds.ProfileShell when this.State.editProfile is { } profile => "profiles\0" + profile.Name + "\0shell",
            TerminalIds.ProfileArguments when this.State.editProfile is { } profile => "profiles\0" + profile.Name + "\0args",
            TerminalIds.ProfileDirectory when this.State.editProfile is { } profile => "profiles\0" + profile.Name + "\0working_directory",
            TerminalIds.ProfileEnvironment when this.State.editProfile is { } profile => "profiles\0" + profile.Name + "\0env",
            _ => null
        };
    }

    internal void ChangePage(bool previous)
    {
        if (!this.FinishField()) return;
        var pages = Enum.GetValues<TerminalSettingsPage>();
        this.SelectPage(pages[((int)this.State.settingsPage + (previous ? pages.Length - 1 : 1)) % pages.Length]);
        this.app.Invalidate();
    }

    internal void RevealSetting(string label)
    {
        if (this.State.settingsPage == TerminalSettingsPage.Appearance && label is TerminalIds.UiFontFamily or TerminalIds.UiFontSize or TerminalIds.BackgroundOpacity or TerminalIds.BackgroundBlur)
        {
            this.State.settingsRevealLabel = null;
            return;
        }
        if (label == TerminalIds.Theme && this.State.settingsHighlight?.StartsWith(TerminalIds.ThemePrefix, StringComparison.Ordinal) == true)
        {
            this.State.settingsRevealLabel = this.State.settingsHighlight;
            if (this.State.settingsVisibleRows <= 0) return;
            var position = this.Themes.Select((theme, index) => (theme, index)).FirstOrDefault(value => TerminalIds.ThemePrefix + value.theme.Id == this.State.settingsHighlight).index;
            if (position >= 0)
            {
                var row = position / this.State.settingsThemeColumns;
                if (row < this.State.settingsScroll) this.State.settingsScroll = row;
                else if (row >= this.State.settingsScroll + this.State.settingsVisibleRows) this.State.settingsScroll = row - this.State.settingsVisibleRows + 1;
            }
            return;
        }
        var rows = this.SettingsRows();
        var index = Array.FindIndex(rows, value => value.Label == label);
        if (index >= 0 && this.State.settingsVisibleRows > 0)
        {
            if (index < this.State.settingsScroll) this.State.settingsScroll = index;
            else if (index >= this.State.settingsScroll + this.State.settingsVisibleRows) this.State.settingsScroll = index - this.State.settingsVisibleRows + 1;
        }
        else if (index >= 0) this.State.settingsRevealLabel = label;
    }

    internal void SearchIndex(int delta)
    {
        var count = this.SearchResults().Length;
        if (count == 0) return;
        this.State.settingsSearchIndex = (this.State.settingsSearchIndex + delta + count) % count;
        if (this.State.settingsVisibleRows > 0)
        {
            if (this.State.settingsSearchIndex < this.State.settingsScroll) this.State.settingsScroll = this.State.settingsSearchIndex;
            if (this.State.settingsSearchIndex >= this.State.settingsScroll + this.State.settingsVisibleRows) this.State.settingsScroll = this.State.settingsSearchIndex - this.State.settingsVisibleRows + 1;
        }
        this.app.Invalidate();
    }

    internal void OpenSearchResult()
    {
        var results = this.SearchResults();
        if (results.Length > 0) this.Setting(results[Math.Clamp(this.State.settingsSearchIndex, 0, results.Length - 1)].Label);
        this.app.Invalidate();
    }

    private void BeginEdit(string label, string? initial = null)
    {
        var value = initial ?? this.SettingsRows().FirstOrDefault(row => row.Label == label).Value ?? "";
        this.State.settingField = label; this.State.settingValue = this.State.settingsOriginal = value;
        this.State.settingsText = new TerminalTextInput(value);
        this.State.settingsEnvironmentTarget = null;
        if (label is TerminalIds.EnvironmentVariables or TerminalIds.ProfileEnvironment) this.LoadEnvironment(label, value);
    }

    private void MarkDirty() => this.app.MarkSettingsDirty();

    private static string EnvironmentText(Dictionary<string, string> values) => string.Join(";", values.Select(value => EnvironmentEntry(value.Key, value.Value)));

    private bool ApplyEnvironment(Dictionary<string, string> destination, string value)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in EnvironmentParts(value))
        {
            if (entry == "=") continue;
            var parts = entry.Split('=', 2);
            if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0])) { this.State.error = TerminalStrings.InvalidEnvironmentEntry; return false; }
            entries[parts[0].Trim()] = parts[1].Replace("\\;", ";", StringComparison.Ordinal);
        }
        destination.Clear();
        foreach (var entry in entries) destination[entry.Key] = entry.Value;
        return true;
    }

    private static IEnumerable<string> EnvironmentParts(string value)
    {
        var start = 0;
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] != ';' || index > 0 && value[index - 1] == '\\') continue;
            if (index > start) yield return value[start..index];
            start = index + 1;
        }
        if (start < value.Length) yield return value[start..];
    }

    private static string EnvironmentEntry(string name, string value) => name + "=" + value.Replace(";", "\\;", StringComparison.Ordinal);

    private Dictionary<string, string>? Environment(string field) => field == TerminalIds.EnvironmentVariables ? this.app.config.Environment :
        field == TerminalIds.ProfileEnvironment ? this.State.editProfile?.Environment : null;

    private void LoadEnvironment(string field, string value)
    {
        this.State.settingsEnvironmentField = field;
        this.State.settingsEnvironmentSource = value;
        this.State.settingsEnvironment = EnvironmentParts(value).Select(entry =>
        {
            var parts = entry.Split('=', 2);
            return (parts[0], parts.Length == 2 ? parts[1].Replace("\\;", ";", StringComparison.Ordinal) : "");
        }).ToList();
    }

    private void SyncEnvironment()
    {
        if (this.State.settingField is not (TerminalIds.EnvironmentVariables or TerminalIds.ProfileEnvironment)) return;
        if (this.State.settingsEnvironmentField != this.State.settingField || this.State.settingsEnvironmentSource != this.State.settingValue)
        {
            this.LoadEnvironment(this.State.settingField, this.State.settingValue);
            this.State.settingsEnvironmentTarget = null;
        }
    }

    private void StoreEnvironment()
    {
        this.State.settingValue = string.Join(";", this.State.settingsEnvironment.Select(entry => EnvironmentEntry(entry.Name, entry.Value)));
        this.State.settingsEnvironmentSource = this.State.settingValue;
        this.app.Invalidate();
    }

    internal void EnvironmentAction(string label)
    {
        if (label == TerminalIds.AddEnvironment)
        {
            var field = this.State.settingsPage == TerminalSettingsPage.Profiles ? TerminalIds.ProfileEnvironment : TerminalIds.EnvironmentVariables;
            if (this.State.settingField != field && !this.FinishField()) return;
            if (this.State.settingField != field) this.BeginEdit(field);
            this.SyncEnvironment();
            this.State.settingsEnvironment.Add(("", ""));
            this.StoreEnvironment();
            var compact = this.State.settingsCompact;
            this.State.settingsEnvironmentOffset = Math.Max(0, this.State.settingsEnvironment.Count - (compact ? 1 : 4));
            this.SelectEnvironment(this.State.settingsEnvironment.Count - 1, false);
            return;
        }
        if (!label.StartsWith(TerminalIds.EnvironmentPrefix, StringComparison.Ordinal)) return;
        var parts = label[TerminalIds.EnvironmentPrefix.Length..].Split(':');
        if (parts.Length != 3 || !int.TryParse(parts[1], out var index)) return;
        var environmentField = parts[0] == "profile" ? TerminalIds.ProfileEnvironment : TerminalIds.EnvironmentVariables;
        if (this.State.settingField != environmentField && !this.FinishField()) return;
        if (this.State.settingField != environmentField) this.BeginEdit(environmentField);
        this.SyncEnvironment();
        if (index >= this.State.settingsEnvironment.Count) return;
        if (parts[2] == "remove")
        {
            this.State.settingsEnvironment.RemoveAt(index);
            this.State.settingsEnvironmentTarget = null;
            this.State.settingsText = null;
            this.State.settingsEnvironmentOffset = Math.Min(this.State.settingsEnvironmentOffset, Math.Max(0, this.State.settingsEnvironment.Count - 1));
            this.StoreEnvironment();
        }
        else this.SelectEnvironment(index, parts[2] == "value");
    }

    private void SelectEnvironment(int index, bool value)
    {
        this.State.settingsEnvironmentTarget = (index, value);
        var entry = this.State.settingsEnvironment[index];
        this.State.settingsText = new TerminalTextInput(value ? entry.Value : entry.Name);
        this.app.Invalidate();
    }

    internal static bool IsDropdown(string label) => label is TerminalIds.UiStyle or TerminalIds.ScrollbackMode or TerminalIds.Cursor or TerminalIds.DefaultProfile or TerminalIds.ProfileSelection;

    internal (string Value, string Label)[] DropdownOptions(string label) => label switch
    {
        TerminalIds.UiStyle => [("default", TerminalStrings.UiStyleDefault), ("winui3", TerminalStrings.UiStyleWinUi3)],
        TerminalIds.ScrollbackMode => [("ring", TerminalStrings.Label("ring")), ("page", TerminalStrings.Label("page"))],
        TerminalIds.Cursor => [("block", TerminalStrings.Label("block")), ("beam", TerminalStrings.Label("beam")), ("underline", TerminalStrings.Label("underline"))],
        TerminalIds.DefaultProfile => new[] { (TerminalIds.System, TerminalStrings.System) }.Concat(this.app.config.Profiles.Select(profile => (profile.Name, profile.Name))).ToArray(),
        TerminalIds.ProfileSelection => this.app.config.Profiles.Select(profile => (profile.Name, profile.Name)).ToArray(),
        _ => []
    };

    private string? DropdownValue(string label) => label switch
    {
        TerminalIds.UiStyle => TerminalUiStyles.Name(this.app.config.UiStyle),
        TerminalIds.ScrollbackMode => this.app.config.ScrollbackMode == TerminalScrollbackMode.PageBuffer ? "page" : "ring",
        TerminalIds.Cursor => this.app.config.Cursor,
        TerminalIds.DefaultProfile => this.app.config.DefaultProfile ?? TerminalIds.System,
        TerminalIds.ProfileSelection => this.State.editProfile?.Name,
        _ => null
    };

    internal void ToggleDropdown(string label)
    {
        if (this.State.settingsDropdown == label) { this.CloseDropdown(); return; }
        if (!this.FinishField()) return;
        this.State.settingsDropdown = label;
        var options = this.DropdownOptions(label);
        var current = this.DropdownValue(label);
        this.State.settingsDropdownSelection = Array.FindIndex(options, option => option.Value == current);
        this.State.settingsDropdownOffset = 0;
        this.State.settingsDropdownKeyboard = false;
        if (this.State.settingsFieldRects.TryGetValue(label, out var field)) this.State.settingsDropdownField = field;
        this.app.Invalidate();
    }

    internal void CloseDropdown()
    {
        this.State.settingsDropdown = null;
        this.State.settingsDropdownRects.Clear();
        this.State.settingsDropdownSelection = -1;
        this.State.settingsDropdownOffset = 0;
        this.State.settingsDropdownKeyboard = false;
        this.app.Invalidate();
    }

    internal void SelectDropdownOption(string label, string value)
    {
        var before = this.SettingsSnapshot();
        var revision = this.settingsRevision;
        this.SelectDropdownOptionCore(label, value);
        this.TrackSettingsChanges(before, revision);
    }

    private void SelectDropdownOptionCore(string label, string value)
    {
        switch (label)
        {
            case TerminalIds.UiStyle:
                if (!TerminalUiStyles.TryParse(value, out var style) || style == this.app.config.UiStyle) break;
                this.app.config.UiStyle = style;
                this.MarkDirty();
                break;
            case TerminalIds.ScrollbackMode:
                var mode = value == "page" ? TerminalScrollbackMode.PageBuffer : value == "ring" ? TerminalScrollbackMode.RingBuffer : (TerminalScrollbackMode?)null;
                if (mode is null || mode == this.app.config.ScrollbackMode) break;
                this.app.config.ScrollbackMode = mode.Value;
                this.app.sessions.ApplyConfiguration();
                this.MarkDirty();
                break;
            case TerminalIds.Cursor:
                if (value is not ("block" or "beam" or "underline") || value == this.app.config.Cursor) break;
                this.app.config.Cursor = value;
                this.MarkDirty();
                break;
            case TerminalIds.DefaultProfile:
                var profile = value == TerminalIds.System ? null : value;
                if (profile is not null && !this.app.config.Profiles.Any(item => item.Name == profile) || profile == this.app.config.DefaultProfile) break;
                this.app.config.DefaultProfile = profile;
                this.MarkDirty();
                break;
            case TerminalIds.ProfileSelection:
                if (this.app.config.Profiles.FirstOrDefault(item => item.Name == value) is { } selected)
                {
                    this.State.editProfile = selected;
                    this.State.settingsScroll = 0;
                }
                break;
        }
        this.CloseDropdown();
        this.app.Invalidate();
    }

    internal bool DropdownKey(Key key)
    {
        if (this.State.settingsDropdown is not { } label) return false;
        if (key == Key.Escape) { this.CloseDropdown(); return true; }
        if (key is not (Key.Up or Key.Down or Key.Home or Key.End or Key.Enter or Key.KeypadEnter)) return false;
        this.State.settingsDropdownKeyboard = true;
        var options = this.DropdownOptions(label);
        if (options.Length == 0) return true;
        var selected = this.State.settingsDropdownSelection;
        selected = key switch
        {
            Key.Home => 0, Key.End => options.Length - 1,
            Key.Up => selected < 0 ? options.Length - 1 : selected - 1,
            Key.Down => selected < 0 ? 0 : selected + 1,
            _ => selected
        };
        if (key is Key.Enter or Key.KeypadEnter)
        {
            this.SelectDropdownOption(label, options[Math.Clamp(selected, 0, options.Length - 1)].Value);
        }
        else
        {
            this.State.settingsDropdownSelection = Math.Clamp(selected, 0, options.Length - 1);
            this.State.settingsDropdownOffset = Math.Clamp(this.State.settingsDropdownOffset, Math.Max(0, this.State.settingsDropdownSelection - 5), this.State.settingsDropdownSelection);
            this.app.Invalidate();
        }
        return true;
    }

    internal bool DropdownType(char value)
    {
        if (this.State.settingsDropdown is not { } label) return false;
        var options = this.DropdownOptions(label);
        if (options.Length == 0) return true;
        var start = Math.Max(0, this.State.settingsDropdownSelection);
        for (var index = 0; index < options.Length; index++)
        {
            var option = (start + index + options.Length) % options.Length;
            if (!options[option].Label.StartsWith(value.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
            this.State.settingsDropdownSelection = option;
            this.State.settingsDropdownOffset = Math.Clamp(this.State.settingsDropdownOffset, Math.Max(0, option - 5), option);
            this.State.settingsDropdownKeyboard = true;
            this.app.Invalidate();
            return true;
        }
        return true;
    }

    internal bool EnvironmentScroll(SKPoint point, float delta)
    {
        var field = this.State.settingsRects.FirstOrDefault(value => value.Rect.Contains(point) && this.IsEnvironmentEditor(value.Label)).Label;
        if (field is null) return false;
        var entries = this.State.settingField == field && this.State.settingsEnvironmentField == field ? this.State.settingsEnvironment.Count : this.Environment(field)?.Count ?? 0;
        var compact = this.State.settingsCompact;
        var maximum = Math.Max(0, entries - (compact ? 1 : 4));
        var offset = Math.Clamp(this.State.settingsEnvironmentOffset - (int)Math.Sign(delta), 0, maximum);
        if (offset == this.State.settingsEnvironmentOffset) return false;
        this.State.settingsEnvironmentOffset = offset;
        this.app.Invalidate();
        return true;
    }

    internal bool IsEnvironmentHit(SKPoint point) => this.State.settingsRects.Any(value => this.IsEnvironmentEditor(value.Label) && value.Rect.Contains(point));

    internal TerminalTextInput? Input()
    {
        if (!this.State.settingsVisible || this.State.settingField is not { } field || IsFontField(field) || !IsEditable(field)) return null;
        this.SyncEnvironment();
        if (this.State.settingsText is null || this.State.settingsEnvironmentTarget is null && this.State.settingsText.Value != this.State.settingValue)
        {
            if (this.State.settingsEnvironmentTarget is { } target && target.Index < this.State.settingsEnvironment.Count)
            {
                var entry = this.State.settingsEnvironment[target.Index];
                this.State.settingsText = new TerminalTextInput(target.Value ? entry.Value : entry.Name);
            }
            else this.State.settingsText = new TerminalTextInput(this.State.settingValue);
        }
        return this.State.settingsText;
    }

    private string FilterInput(string field, string value)
    {
        if (field is not (TerminalIds.FontSize or TerminalIds.UiFontSize or TerminalIds.Scrollback or TerminalIds.BackgroundOpacity)) return value;
        var separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        var output = new System.Text.StringBuilder();
        var input = this.Input();
        var position = input?.SelectionStart ?? 0;
        var signPresent = field == TerminalIds.Scrollback && input is not null && input.Value.StartsWith('-') && (input.SelectionStart > 0 || !input.HasSelection);
        var decimalSeen = input is not null && input.Value.Contains(separator, StringComparison.Ordinal) && (!input.HasSelection || !input.Value[input.SelectionStart..input.SelectionEnd].Contains(separator, StringComparison.Ordinal));
        foreach (var character in value)
        {
            if (char.IsAsciiDigit(character)) output.Append(character);
            else if (field == TerminalIds.Scrollback && character == '-' && position + output.Length == 0 && !signPresent)
            {
                output.Append(character);
                signPresent = true;
            }
            else if (field is TerminalIds.FontSize or TerminalIds.UiFontSize or TerminalIds.BackgroundOpacity && (character == '.' || character == ',') && !decimalSeen)
            {
                output.Append(separator);
                decimalSeen = true;
            }
        }
        return output.ToString();
    }

    internal void Type(string value)
    {
        if (this.Input() is not { } input || this.State.settingField is not { } field) return;
        var text = this.FilterInput(field, value);
        if (text.Length == 0) return;
        input.Insert(text);
        this.UpdateInput();
    }

    private void UpdateInput()
    {
        if (this.State.settingsText is not { } input) return;
        if (this.State.settingsEnvironmentTarget is { } target && target.Index < this.State.settingsEnvironment.Count)
        {
            var entry = this.State.settingsEnvironment[target.Index];
            this.State.settingsEnvironment[target.Index] = target.Value ? (entry.Name, input.Value) : (input.Value, entry.Value);
            this.StoreEnvironment();
        }
        else this.State.settingValue = input.Value;
        this.app.Invalidate();
    }

    internal void InputKey(IKeyboard keyboard, Key key, bool control, bool shift)
    {
        if (this.Input() is not { } input) return;
        if (control && key == Key.A) input.SelectAll();
        else if (control && key == Key.C) { if (input.HasSelection) TerminalClipboard.Write(keyboard, input.Value[input.SelectionStart..input.SelectionEnd]); }
        else if (control && key == Key.X)
        {
            if (input.HasSelection) { TerminalClipboard.Write(keyboard, input.Value[input.SelectionStart..input.SelectionEnd]); input.Insert(string.Empty); }
        }
        else if (control && key == Key.V)
        {
            var text = this.FilterInput(this.State.settingField!, TerminalClipboard.Read(keyboard, this.app.window.Handle) ?? "");
            if (text.Length > 0) input.Insert(text);
        }
        else if (key == Key.Backspace) input.Backspace();
        else if (key == Key.Delete) input.Delete();
        else if (key == Key.Left) input.Move(false, shift);
        else if (key == Key.Right) input.Move(true, shift);
        else if (key == Key.Home) input.Home(shift);
        else if (key == Key.End) input.End(shift);
        else if (key is Key.Enter or Key.KeypadEnter) { this.FinishField(); return; }
        this.UpdateInput();
    }

    internal void CaretAt(SKPoint point, bool select = false, bool word = false)
    {
        if (this.Input() is not { } input || this.State.settingField is not { } field) return;
        var rect = this.State.settingsEnvironmentTarget is { } target
            ? this.State.settingsEnvironmentRects.FirstOrDefault(value => value.Label == EnvironmentHit(field, target.Index, target.Value ? "value" : "name")).Rect
            : this.State.settingsFieldRects.GetValueOrDefault(field);
        if (rect.Width <= 0) return;
        input.SetCaretAt(point.X - rect.Left - 7, value => this.State.font.MeasureText(value), rect.Width - 14, select);
        if (word) input.SelectWord();
        this.app.Invalidate();
    }

    private static string EnvironmentHit(string field, int index, string column) => TerminalIds.EnvironmentPrefix + (field == TerminalIds.ProfileEnvironment ? "profile" : "global") + ":" + index + ":" + column;

    internal bool IsEnvironmentEditor(string label) => label is TerminalIds.EnvironmentVariables or TerminalIds.ProfileEnvironment;

    internal static bool IsFontField(string? label) => label is TerminalIds.FontFamily or TerminalIds.UiFontFamily;

    internal static bool IsEditable(string label) => label is TerminalIds.FontSize or TerminalIds.UiFontSize or TerminalIds.BackgroundOpacity or TerminalIds.Scrollback or TerminalIds.WorkingDirectory or TerminalIds.ProfileName or TerminalIds.ProfileShell or TerminalIds.ProfileArguments or TerminalIds.ProfileDirectory or TerminalIds.ProfileEnvironment or TerminalIds.EnvironmentVariables or TerminalIds.UpdateUrl or TerminalIds.RemoteName;
    private void RenderSettingsHeader(UiRenderContext context) => this.DrawSettingsHeader(context.Canvas, context.Bounds.ToSkRect());

    private void RenderSettingsContent(UiRenderContext context) => this.DrawSettingsContent(context.Canvas, context.Bounds.ToSkRect());

    private void DrawSettingsHeader(SKCanvas canvas, SKRect rect)
    {
        var palette = this.State.Palette;
        this.State.settingsSidebarWidth = TerminalChrome.SettingsSidebarWidth(rect.Width, this.State.settingsSidebarPreferredWidth);
        this.State.fontFieldHit = this.State.fontArrowHit = this.State.fontDropdownRect = new SKRect();
        this.State.fontFieldLabel = null;
        this.State.paint.Color = palette.Background; canvas.DrawRect(rect, this.State.paint);
        this.State.paint.Color = palette.Chrome; canvas.DrawRect(rect.Left, rect.Top, this.State.settingsSidebarWidth, rect.Height, this.State.paint);
        var width = this.State.settingsSidebarWidth;
        this.State.settingsSidebarDivider = new SKRect(width - 3, TerminalChrome.TitleHeight, width + 3, rect.Bottom);
        var dividerColor = this.State.settingsSidebarDragging || this.State.settingsSidebarDivider.Contains(this.State.hover) ? palette.Accent : palette.Border;
        TerminalChrome.Surface(canvas, new SKRect(width - 1, rect.Top, width, rect.Bottom), dividerColor, 0);
        var back = new SKRect(10, rect.Top + 8, 42, rect.Top + 40);
        this.State.settingsRects.Add((TerminalIds.Back, back));
        TerminalChrome.Button(canvas, back, TerminalChrome.SubtleButtonColors(palette, back.Contains(this.State.hover), this.State.Pressed(back)), 5);
        this.Icon(canvas, TerminalIcon.ArrowLeft, back.Left + 8, back.Top + 8, 16, palette.Foreground);
        this.DrawSettingsSearch(canvas, width, palette);
        this.State.settingsNavigationRect = new SKRect(0, TerminalChrome.SettingsNavigationTop, width, rect.Bottom - 52);
        var compact = width < 180;
        var open = new SKRect(compact ? 6 : 10, rect.Bottom - 38, this.State.settingsSidebarWidth - (compact ? 6 : 10), rect.Bottom - 6);
        this.State.settingsRects.Add((TerminalIds.OpenConfigFile, open));
        TerminalChrome.Line(canvas, 10, open.Top - 2, open.Right, open.Top - 2, palette.Border);
        var openHovered = open.Contains(this.State.hover);
        var openColors = TerminalChrome.SubtleButtonColors(palette, openHovered, this.State.Pressed(open));
        TerminalChrome.Button(canvas, open, openColors, 5);
        var openForeground = openHovered ? openColors.Foreground : TerminalChrome.ControlForeground(palette, palette.Chrome, 4.5);
        if (!compact) this.Icon(canvas, TerminalIcon.File, open.Left + 8, open.Top + 8, 15, openForeground);
        var openTextX = compact ? open.Left + 4 : open.Left + 32;
        this.FitText(canvas, TerminalStrings.OpenConfigFile, openTextX, open.Top + 21, open.Right - openTextX - (compact ? 4 : 8), openForeground, this.State.smallFont);
    }

    private void DrawSettingsSearch(SKCanvas canvas, float sidebarWidth, TerminalChromePalette palette)
    {
        var search = new SKRect(14, TerminalChrome.SettingsSearchTop, sidebarWidth - 14, TerminalChrome.SettingsSearchTop + TerminalChrome.SettingsSearchHeight);
        TerminalChrome.Surface(canvas, search, palette.Background, TerminalChrome.StyleRadius(palette, 6));
        TerminalChrome.Outline(canvas, search, TerminalChrome.SettingsFieldBorder(palette, this.State.settingsSearch, search.Contains(this.State.hover)), TerminalChrome.StyleRadius(palette, 6));
        this.Icon(canvas, TerminalIcon.Search, search.Left + 9, search.Top + 9, 14, TerminalChrome.ControlForeground(palette, palette.Background));
        var clear = new SKRect(search.Right - 26, search.Top + 3, search.Right - 3, search.Bottom - 3);
        if (this.State.settingsQuery.Length > 0)
        {
            this.State.settingsRects.Add((TerminalIds.ClearSearch, clear));
            var hovered = clear.Contains(this.State.hover);
            var colors = TerminalChrome.SubtleButtonColors(palette, hovered, this.State.Pressed(clear));
            TerminalChrome.Button(canvas, clear, colors, 4);
            this.Icon(canvas, TerminalIcon.Close, clear.Left + 6, clear.Top + 7, 12, hovered ? colors.Foreground : TerminalChrome.ControlForeground(palette, palette.Background));
        }
        this.State.settingsRects.Add((TerminalIds.SettingsSearch, search));
        var compact = sidebarWidth < 190;
        var font = compact ? this.State.smallFont : this.State.settingsLabelFont;
        var query = this.State.settingsQuery.Length > 0 ? this.State.settingsQuery : compact ? TerminalStrings.Search : TerminalStrings.SearchSettings;
        var available = search.Width - (this.State.settingsQuery.Length > 0 ? 60 : 39);
        if (this.State.settingsSearch && this.State.settingsQuery.Length > 0)
        {
            while (query.Length > 1 && font.MeasureText(query) > available) query = query[1..];
        }
        this.Text(canvas, TerminalChrome.Ellipsis(font, query, available), search.Left + 31, search.Top + 21, this.State.settingsQuery.Length > 0 ? palette.Foreground : TerminalChrome.ControlForeground(palette, palette.Background, 4.5), font);
        if (this.State.settingsSearch)
        {
            var caret = search.Left + 31 + (this.State.settingsQuery.Length > 0 ? font.MeasureText(query) : 0);
            TerminalChrome.Line(canvas, caret, search.Top + 8, caret, search.Bottom - 8, TerminalChrome.SettingsFieldBorder(palette, focused: true));
        }
    }

    private void DrawSettingsContent(SKCanvas canvas, SKRect rect)
    {
        var palette = this.State.Palette;
        var margin = rect.Width < 650 || rect.Width - this.State.settingsSidebarWidth < 420 ? 16 : 24;
        var left = this.State.settingsSidebarWidth + margin;
        var right = rect.Right - margin;
        var contentWidth = right - left;
        var top = rect.Top + 64;
        var title = SettingsGroups.SelectMany(group => group.Pages).ElementAt((int)this.State.settingsPage);
        var compact = rect.Width < 650 || contentWidth < 390;
        this.State.settingsCompact = compact;
        var searching = this.State.settingsQuery.Length > 0;
        var results = searching ? this.SearchResults() : [];
        var themes = !searching && this.State.settingsPage == TerminalSettingsPage.Appearance;
        var titleWidth = themes ? contentWidth - Math.Min(150, Math.Max(112, contentWidth * 0.42f)) - 14 : contentWidth;
        this.Text(canvas, TerminalChrome.Ellipsis(this.State.headingFont, TerminalStrings.Label(title), titleWidth), left, rect.Top + 38, palette.Foreground, this.State.headingFont);
        if (themes)
        {
            this.DrawAppearanceStyle(canvas, left, right, rect.Top, compact, palette);
            this.DrawAppearanceTypography(canvas, left, right, rect.Top + 64 + this.AppearanceFontExtra, palette);
            this.DrawAppearanceTransparency(canvas, left, right, rect.Top + 40, compact, palette);
            top += this.AppearanceTypographyHeight;
        }
        var profiles = !searching && this.State.settingsPage == TerminalSettingsPage.Profiles;
        var settings = searching ? results.Select(value => (value.Label, value.Value)).ToArray() : profiles
            ? this.SettingsRows().Where(value => value.Label is TerminalIds.ProfileName or TerminalIds.ProfileShell or TerminalIds.ProfileArguments or TerminalIds.ProfileDirectory or TerminalIds.ProfileEnvironment).ToArray()
            : this.SettingsRows();
        var footer = rect.Bottom - 56;
        this.State.settingsThemeColumns = right - left >= 650 ? 3 : right - left >= 360 ? 2 : 1;
        var descriptions = !searching && (profiles || settings.Any(value => TerminalStrings.SettingsDescription(value.Label) is not null));
        var rowHeight = themes ? 94 + this.AppearanceThemeSpacing : compact ? descriptions ? 100 : 78 : profiles ? 60 : descriptions ? 68 : 56;
        if (!themes && !profiles && !searching) rowHeight += (int)Math.Max(0, this.State.font.Size - TerminalConfiguration.DefaultUiFontSize);
        if (profiles) { this.DrawProfileToolbar(canvas, left, top, right, compact, palette); top += 90; }
        var environment = !searching && settings.Any(value => this.IsEnvironmentEditor(value.Label));
        var environmentHeight = environment ? this.EnvironmentHeight(settings.First(value => this.IsEnvironmentEditor(value.Label)).Label, compact) : 0;
        var visible = TerminalChrome.VisibleRows(footer - top, rowHeight);
        var count = themes ? (this.Themes.Count + this.State.settingsThemeColumns - 1) / this.State.settingsThemeColumns : settings.Length;
        this.State.settingsVisibleRows = visible;
        if (environment && this.State.settingsScroll > 0 && this.State.settingsScroll >= settings.Length) this.State.settingsScroll = settings.Length - 1;
        if (this.State.settingsRevealLabel is { } reveal)
        {
            var index = themes && reveal.StartsWith(TerminalIds.ThemePrefix, StringComparison.Ordinal)
                ? this.Themes.Select((theme, index) => (theme, index)).FirstOrDefault(value => TerminalIds.ThemePrefix + value.theme.Id == reveal).index / this.State.settingsThemeColumns
                : themes && reveal is TerminalIds.UiFontFamily or TerminalIds.UiFontSize or TerminalIds.BackgroundOpacity or TerminalIds.BackgroundBlur ? -1 : Array.FindIndex(settings, value => value.Label == reveal);
            if (index >= 0 && index >= this.State.settingsScroll + visible) this.State.settingsScroll = index - visible + 1;
            else if (index >= 0 && index < this.State.settingsScroll) this.State.settingsScroll = index;
            this.State.settingsRevealLabel = null;
        }
        this.State.settingsScroll = Math.Clamp(this.State.settingsScroll, 0, Math.Max(0, profiles ? count - 1 : count - visible));
        var fieldWidth = Math.Min(240, Math.Max(100, (right - left) * 0.46f));
        var save = canvas.Save();
        canvas.ClipRect(new SKRect(left, top, right, footer));
        if (environment && settings[0].Label is TerminalIds.EnvironmentVariables or TerminalIds.ProfileEnvironment && this.State.settingsScroll == 0)
            visible = Math.Max(1, (int)((footer - top - environmentHeight) / rowHeight) + 1);
        this.State.settingsVisibleRows = visible;
        this.State.settingsScroll = Math.Clamp(this.State.settingsScroll, 0, Math.Max(0, profiles ? count - 1 : count - visible));
        if (searching && settings.Length == 0)
        {
            var empty = new SKRect(left + 0.5f, top + 0.5f, right - 0.5f, Math.Min(footer, top + 88) - 0.5f);
            TerminalChrome.Surface(canvas, empty, palette.Chrome, 6);
            TerminalChrome.Outline(canvas, empty, palette.Border, 6);
            var icon = new SKRect(left + 16, top + 18, left + 34, top + 36);
            this.Icon(canvas, TerminalIcon.Search, icon.Left, icon.Top, 18, TerminalChrome.ControlForeground(palette, palette.Chrome));
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, TerminalStrings.NoSettingsResults, right - icon.Right - 24), icon.Right + 12, top + 33, TerminalChrome.ControlForeground(palette, palette.Chrome, 4.5));
        }
        if (themes) this.DrawThemeCards(canvas, left, top, right, visible, palette);
        else for (var index = this.State.settingsScroll; index < Math.Min(settings.Length, this.State.settingsScroll + visible); index++)
        {
            var (label, value) = settings[index];
            var offset = index - this.State.settingsScroll;
            var rowTop = top + offset * rowHeight;
            if (environment && index > 0 && settings[0].Label is TerminalIds.EnvironmentVariables or TerminalIds.ProfileEnvironment && this.State.settingsScroll == 0) rowTop += environmentHeight - rowHeight;
            var row = new SKRect(left, rowTop, right, rowTop + (this.IsEnvironmentEditor(label) && !searching ? environmentHeight : rowHeight) - 6);
            this.State.settingsRects.Add((label, row));
            var selected = this.State.settingsHighlight == label || searching && this.State.settingsSearch && this.State.settingsSearchIndex == index || this.State.settingsPage == TerminalSettingsPage.Profiles && this.State.editProfile?.Name == label;
            var hoveredRow = row.Contains(this.State.hover);
            var surface = selected ? palette.Active : hoveredRow ? palette.Hover : palette.Chrome;
            TerminalChrome.Surface(canvas, row, surface, TerminalChrome.StyleRadius(palette, 6));
            TerminalChrome.Outline(canvas, TerminalChrome.Inset(row, 0.5f, 0.5f), selected ? palette.Accent : palette.Border, TerminalChrome.StyleRadius(palette, 6));
            if (selected) TerminalChrome.Surface(canvas, new SKRect(row.Left + 1, row.Top + 9, row.Left + 3, row.Bottom - 9), palette.Accent, 1);
            if (this.IsEnvironmentEditor(label) && !searching)
            {
                this.DrawEnvironment(canvas, row, label, compact, palette);
                continue;
            }
            var boolean = IsBoolean(label);
            var stackedField = compact && !boolean;
            var field = stackedField ? new SKRect(row.Left + 12, descriptions ? row.Top + 56 : row.Top + 33, row.Right - 12, row.Bottom - 4)
                : compact && boolean && descriptions ? new SKRect(row.Right - 50, row.Top - 1, row.Right - 12, row.Top + 33)
                : new SKRect(row.Right - (boolean ? 50 : fieldWidth), row.MidY - 17, row.Right - 12, row.MidY + 17);
            if (IsAction(label) && !stackedField) field.Left = Math.Max(field.Left, row.Right - 116);
            this.State.settingsFieldRects[label] = field;
            if (boolean && bool.TryParse(value, out var enabled))
            {
                var toggle = new SKRect(field.Right - 38, field.MidY - 10, field.Right, field.MidY + 10);
                var hovered = toggle.Contains(this.State.hover);
                var pressed = this.State.Pressed(toggle);
                var offForeground = TerminalChrome.ControlForeground(palette, palette.Chrome);
                if (enabled)
                {
                    var colors = TerminalChrome.ButtonColors(palette, primary: true, hovered: hovered, pressed: pressed);
                    TerminalChrome.Button(canvas, toggle, colors, 10);
                    TerminalChrome.Surface(canvas, new SKRect(toggle.Right - 17, toggle.Top + 3, toggle.Right - 3, toggle.Bottom - 3), colors.Foreground, 7);
                }
                else
                {
                    var colors = TerminalChrome.ButtonColors(palette, hovered: hovered, pressed: pressed);
                    var background = hovered || pressed ? colors.Background : palette.Chrome;
                    TerminalChrome.Button(canvas, toggle, new(background, hovered ? palette.Foreground : offForeground, colors.Foreground), 10);
                    TerminalChrome.Surface(canvas, new SKRect(toggle.Left + 3, toggle.Top + 3, toggle.Left + 17, toggle.Bottom - 3), hovered || pressed ? palette.Foreground : offForeground, 7);
                }
            }
            else
            {
                var action = IsAction(label);
                var focused = this.State.settingField == label || this.State.settingsDropdown == label || this.State.keyCapture is not null && label == TerminalIds.KeyPrefix + this.State.keyCapture;
                var hovered = field.Contains(this.State.hover);
                if (!action)
                {
                    TerminalChrome.Surface(canvas, field, palette.Background, TerminalChrome.StyleRadius(palette, 5));
                    TerminalChrome.Outline(canvas, field, TerminalChrome.SettingsFieldBorder(palette, focused, hovered), TerminalChrome.StyleRadius(palette, 5));
                }
                if (IsFontField(label))
                {
                    if (this.State.settingField == label || this.State.fontFieldLabel is null)
                    {
                        this.State.fontFieldLabel = label;
                        this.State.fontFieldHit = field;
                        this.State.fontArrowHit = new SKRect(field.Right - 28, field.Top, field.Right, field.Bottom);
                    }
                    this.app.ui.Font.DrawFontField(canvas, field, label, value, palette);
                    this.Icon(canvas, TerminalIcon.Chevron, field.Right - 21, field.MidY - 6, 13, hovered ? palette.Foreground : palette.Muted);
                }
                else
                {
                    var choice = label == TerminalIds.Theme || IsDropdown(label);
                    var text = this.State.settingField == label ? this.State.settingValue : choice ? label == TerminalIds.Theme ? TerminalThemes.Find(value, this.app.config.ThemeMode).Name : label == TerminalIds.UiStyle ? UiStyleLabel(value) : TerminalStrings.Label(value) : value;
                    if (action)
                    {
                        TerminalChrome.TextButton(canvas, field, text, this.State.font, palette, hovered: hovered, pressed: this.State.Pressed(field), inset: 7);
                        if (selected) TerminalChrome.Outline(canvas, field, palette.Accent, 5);
                    }
                    else if (this.State.settingField == label && IsEditable(label) && this.Input() is { } input)
                        TerminalChrome.InputText(canvas, field, input, this.State.font, palette);
                    else this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, text, field.Width - (choice ? 34 : 14)), field.Left + 7, field.MidY + 6, palette.Foreground);
                    if (choice) this.Icon(canvas, TerminalIcon.Chevron, field.Right - 21, field.MidY - 6, 13, hovered ? palette.Foreground : palette.Muted);
                }
            }
            var description = descriptions ? TerminalStrings.SettingsDescription(label) : null;
            var labelWidth = stackedField ? row.Width - 24 : field.Left - row.Left - 28;
            var baseline = stackedField ? row.Top + (searching ? 17 : 21) : searching ? row.Top + 21 : description is null ? row.MidY + 6 : row.Top + 23;
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.settingsLabelFont, SettingsLabel(label), labelWidth), row.Left + 12, baseline, palette.Foreground, this.State.settingsLabelFont);
            if (searching)
                this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, TerminalStrings.Label(SettingsGroups.SelectMany(group => group.Pages).ElementAt((int)results[index].Page)), labelWidth), row.Left + 12, row.Top + (stackedField ? 29 : 39), TerminalChrome.ControlForeground(palette, surface, 4.5), this.State.smallFont);
            else if (description is not null)
            {
                var descriptionWidth = compact && boolean ? row.Width - 24 : labelWidth;
                var lines = DescriptionLines(this.State.smallFont, description, descriptionWidth);
                for (var line = 0; line < lines.Count; line++)
                    this.Text(canvas, lines[line], row.Left + 12, row.Top + (stackedField ? 36 : 40) + line * 13, TerminalChrome.ControlForeground(palette, surface, 4.5), this.State.smallFont);
            }
        }
        canvas.RestoreToCount(save);
        if (count > visible && footer > top)
        {
            var track = new SKRect(right + 5, top, right + 7, footer);
            var height = Math.Max(20, (footer - top) * visible / count);
            var position = top + (footer - top - height) * this.State.settingsScroll / (count - visible);
            TerminalChrome.Surface(canvas, track, palette.Border, 1);
            TerminalChrome.Surface(canvas, new SKRect(track.Left, position, track.Right, position + height), palette.Accent, 1);
        }
        TerminalChrome.Surface(canvas, new SKRect(this.State.settingsSidebarWidth, footer, rect.Right, rect.Bottom), palette.Chrome, 0);
        TerminalChrome.Line(canvas, this.State.settingsSidebarWidth, footer, rect.Right, footer, palette.Border);
        var footerTop = rect.Bottom - 40;
        if (this.State.settingsDirty && rect.Width >= 700 && contentWidth >= 440)
            this.Text(canvas, TerminalStrings.UnsavedChanges, left + 4, footerTop + 21, TerminalChrome.ControlForeground(palette, palette.Chrome, 4.5), this.State.smallFont);
        if (themes && this.app.WindowsBlurUnavailable)
        {
            var hint = TerminalStrings.WindowsBlurHint;
            if (this.State.smallFont.MeasureText(hint) > contentWidth) hint = TerminalStrings.WindowsBlurDisabled;
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, hint, contentWidth), left, footer + 11, palette.Warning, this.State.smallFont);
        }
        var button = compact ? 70 : 80;
        var close = new SKRect(right - button, footerTop, right, footerTop + TerminalChrome.ButtonHeight);
        var saveButton = new SKRect(close.Left - button - TerminalChrome.ButtonGap, footerTop, close.Left - TerminalChrome.ButtonGap, footerTop + TerminalChrome.ButtonHeight);
        this.State.settingsRects.Add((TerminalIds.Save, saveButton)); this.State.settingsRects.Add((TerminalIds.Close, close));
        var saveLabel = this.State.settingsSaved ? TerminalStrings.Saved : TerminalStrings.Save;
        TerminalChrome.TextButton(canvas, saveButton, saveLabel, this.State.font, palette, primary: !this.State.settingsSaved, hovered: saveButton.Contains(this.State.hover), pressed: this.State.Pressed(saveButton), inset: 6);
        TerminalChrome.TextButton(canvas, close, TerminalStrings.Close, this.State.font, palette, hovered: close.Contains(this.State.hover), pressed: this.State.Pressed(close), inset: 6);
    }

    private static IReadOnlyList<string> DescriptionLines(SKFont font, string text, float width)
    {
        if (width <= 0 || text.Length == 0) return [];
        if (font.MeasureText(text) <= width) return [text];
        var end = text.Length;
        while (end > 1 && font.MeasureText(text[..end]) > width) end--;
        var space = text.LastIndexOf(' ', end - 1);
        if (space > 0) end = space;
        return [TerminalChrome.Ellipsis(font, text[..end].TrimEnd(), width), TerminalChrome.Ellipsis(font, text[end..].TrimStart(), width)];
    }

    private void DrawProfileToolbar(SKCanvas canvas, float left, float top, float right, bool compact, TerminalChromePalette palette)
    {
        var width = right - left;
        var half = (width - 10) / 2;
        var selector = new SKRect(left, top, left + half, top + 34);
        var defaultField = new SKRect(right - half, top, right, top + 34);
        this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, TerminalStrings.Profiles, half), left, top - 6, TerminalChrome.ControlForeground(palette, palette.Background, 4.5), this.State.smallFont);
        this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, TerminalStrings.DefaultProfile, half), defaultField.Left, top - 6, TerminalChrome.ControlForeground(palette, palette.Background, 4.5), this.State.smallFont);
        this.State.settingsRects.Add((TerminalIds.ProfileSelection, selector));
        this.State.settingsRects.Add((TerminalIds.DefaultProfile, defaultField));
        this.State.settingsFieldRects[TerminalIds.ProfileSelection] = selector;
        this.State.settingsFieldRects[TerminalIds.DefaultProfile] = defaultField;
        this.DrawDropdownField(canvas, selector, this.State.editProfile?.Name ?? TerminalStrings.Label(TerminalIds.Profiles), TerminalIds.ProfileSelection, palette);
        this.DrawDropdownField(canvas, defaultField, this.app.config.DefaultProfile ?? TerminalStrings.System, TerminalIds.DefaultProfile, palette);
        var actions = new[] { (TerminalIds.NewProfile, TerminalStrings.Add, TerminalIcon.Plus), (TerminalIds.DiscoverProfiles, TerminalStrings.Run, TerminalIcon.Search), (TerminalIds.ImportAlacritty, TerminalStrings.Browse, TerminalIcon.Folder) };
        var actionWidth = (width - 16) / 3;
        for (var index = 0; index < actions.Length; index++)
        {
            var (label, text, icon) = actions[index];
            var field = new SKRect(left + index * (actionWidth + 8), top + 44, left + index * (actionWidth + 8) + actionWidth, top + 78);
            this.State.settingsRects.Add((label, field));
            var hovered = field.Contains(this.State.hover);
            var colors = TerminalChrome.ButtonColors(palette, hovered: hovered, pressed: this.State.Pressed(field));
            TerminalChrome.Button(canvas, field, colors, 5);
            if (actionWidth >= 100)
            {
                this.Icon(canvas, icon, field.Left + 8, field.Top + 9, 15, colors.Foreground);
                var labelText = TerminalStrings.Label(label);
                if (label == TerminalIds.NewProfile && actionWidth < 140) labelText = text;
                if (label == TerminalIds.DiscoverProfiles && actionWidth < 140) labelText = text;
                if (label == TerminalIds.ImportAlacritty && actionWidth < 140) labelText = text;
                this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, labelText, actionWidth - 33), field.Left + 29, field.Top + 22, colors.Foreground, this.State.smallFont);
            }
            else if (actionWidth < 80)
            {
                this.Icon(canvas, icon, field.MidX - 6, field.Top + 3, 12, colors.Foreground);
                this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, text, actionWidth - 8), field.Left + (actionWidth - this.State.smallFont.MeasureText(text)) / 2, field.Top + 28, colors.Foreground, this.State.smallFont);
            }
            else
            {
                this.Icon(canvas, icon, field.Left + 8, field.Top + 9, 15, colors.Foreground);
                this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, text, actionWidth - 34), field.Left + 28, field.Top + 22, colors.Foreground, this.State.smallFont);
            }
        }
        if (this.State.editProfile is null) this.Text(canvas, TerminalStrings.SelectProfile, left, top + 99, TerminalChrome.ControlForeground(palette, palette.Background, 4.5), this.State.smallFont);
    }

    private void DrawDropdownField(SKCanvas canvas, SKRect field, string value, string label, TerminalChromePalette palette)
    {
        var hovered = field.Contains(this.State.hover);
        TerminalChrome.Surface(canvas, field, palette.Background, TerminalChrome.StyleRadius(palette, 5));
        TerminalChrome.Outline(canvas, field, TerminalChrome.SettingsFieldBorder(palette, this.State.settingsDropdown == label, hovered), TerminalChrome.StyleRadius(palette, 5));
        this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, value, field.Width - 34), field.Left + 7, field.MidY + 6, palette.Foreground);
        this.Icon(canvas, TerminalIcon.Chevron, field.Right - 21, field.MidY - 6, 13, hovered ? palette.Foreground : palette.Muted);
    }

    private void DrawAppearanceStyle(SKCanvas canvas, float left, float right, float top, bool compact, TerminalChromePalette palette)
    {
        var width = Math.Min(150, Math.Max(112, (right - left) * 0.42f));
        var field = new SKRect(right - width, top + (compact ? 14 : 8), right, top + 42);
        if (compact) this.Text(canvas, TerminalStrings.UiStyle, field.Left + 2, top + 10, TerminalChrome.ControlForeground(palette, palette.Background, 4.5), this.State.smallFont);
        else
        {
            var label = TerminalStrings.UiStyle;
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, label, field.Left - left - 12), field.Left - this.State.smallFont.MeasureText(label) - 10, field.MidY + 4, TerminalChrome.ControlForeground(palette, palette.Background, 4.5), this.State.smallFont);
        }
        this.State.settingsRects.Add((TerminalIds.UiStyle, field));
        this.State.settingsFieldRects[TerminalIds.UiStyle] = field;
        this.DrawDropdownField(canvas, field, UiStyleLabel(TerminalUiStyles.Name(this.app.config.UiStyle)), TerminalIds.UiStyle, palette);
    }

    private float AppearanceFontExtra => Math.Max(0, this.State.font.Size - TerminalConfiguration.DefaultUiFontSize);
    private float AppearanceTypographyHeight => 44 + 2 * this.AppearanceFontExtra;
    private int AppearanceThemeSpacing => this.State.settingsCompact ? 4 : 8;

    private void DrawAppearanceTypography(SKCanvas canvas, float left, float right, float top, TerminalChromePalette palette)
    {
        var width = right - left;
        var sizeWidth = Math.Min(104, Math.Max(68, width * 0.28f));
        var family = new SKRect(left, top + 16, right - sizeWidth - 10, top + 40 + this.AppearanceFontExtra);
        var size = new SKRect(family.Right + 10, family.Top, right, family.Bottom);
        foreach (var (label, field, value) in new[] {
            (TerminalIds.UiFontFamily, family, this.app.config.UiFontFamily ?? TerminalIds.System),
            (TerminalIds.UiFontSize, size, this.app.config.UiFontSize.ToString()) })
        {
            this.State.settingsRects.Add((label, field));
            this.State.settingsFieldRects[label] = field;
            var hovered = field.Contains(this.State.hover);
            var focused = this.State.settingField == label;
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, SettingsLabel(label), field.Width), field.Left, top + 10, TerminalChrome.ControlForeground(palette, palette.Background, 4.5), this.State.smallFont);
            TerminalChrome.Surface(canvas, field, palette.Background, TerminalChrome.StyleRadius(palette, 5));
            TerminalChrome.Outline(canvas, field, TerminalChrome.SettingsFieldBorder(palette, focused, hovered), TerminalChrome.StyleRadius(palette, 5));
            if (label == TerminalIds.UiFontFamily)
            {
                this.State.fontFieldLabel = label;
                this.State.fontFieldHit = field;
                this.State.fontArrowHit = new SKRect(field.Right - 28, field.Top, field.Right, field.Bottom);
                this.app.ui.Font.DrawFontField(canvas, field, label, value, palette);
                this.Icon(canvas, TerminalIcon.Chevron, field.Right - 21, field.MidY - 6, 13, hovered ? palette.Foreground : palette.Muted);
            }
            else if (focused && this.Input() is { } input) TerminalChrome.InputText(canvas, field, input, this.State.font, palette);
            else this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, value, field.Width - 14), field.Left + 7, field.MidY + 6, palette.Foreground);
        }
    }

    private static string UiStyleLabel(string value) => value == "winui3" ? TerminalStrings.UiStyleWinUi3 : TerminalStrings.UiStyleDefault;

    private void DrawAppearanceTransparency(SKCanvas canvas, float left, float right, float top, bool compact, TerminalChromePalette palette)
    {
        var gap = 12f;
        var width = (right - left - gap) / 2;
        var opacity = new SKRect(left + (compact ? 0 : width - 66), top + 2, left + (compact ? 52 : width), top + 24 + this.AppearanceFontExtra / 2);
        var blur = new SKRect(left + width + gap, opacity.Top, right, opacity.Bottom);
        this.State.settingsRects.Add((TerminalIds.BackgroundOpacity, opacity));
        this.State.settingsFieldRects[TerminalIds.BackgroundOpacity] = opacity;
        this.State.settingsRects.Add((TerminalIds.BackgroundBlur, blur));
        this.State.settingsFieldRects[TerminalIds.BackgroundBlur] = blur;
        var opacityLabel = compact ? TerminalStrings.Opacity : TerminalStrings.BackgroundOpacity;
        var blurLabel = compact ? TerminalStrings.Blur : TerminalStrings.BackgroundBlur;
        var opacityLabelX = compact ? opacity.Right + 6 : left;
        var opacityLabelWidth = compact ? left + width - opacityLabelX : opacity.Left - left - 8;
        this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, opacityLabel, opacityLabelWidth), opacityLabelX, opacity.MidY + 4, TerminalChrome.ControlForeground(palette, palette.Background, 4.5), this.State.smallFont);
        this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, blurLabel, blur.Width - 42), blur.Left, blur.MidY + 4, TerminalChrome.ControlForeground(palette, palette.Background, 4.5), this.State.smallFont);
        var focused = this.State.settingField == TerminalIds.BackgroundOpacity;
        TerminalChrome.Surface(canvas, opacity, palette.Background, TerminalChrome.StyleRadius(palette, 5));
        TerminalChrome.Outline(canvas, opacity, this.State.settingsHighlight == TerminalIds.BackgroundOpacity ? palette.Accent : TerminalChrome.SettingsFieldBorder(palette, focused, opacity.Contains(this.State.hover)), TerminalChrome.StyleRadius(palette, 5));
        if (focused && this.Input() is { } input) TerminalChrome.InputText(canvas, opacity, input, this.State.font, palette);
        else this.Text(canvas, this.app.config.BackgroundOpacity.ToString(), opacity.Left + 7, opacity.MidY + 6, palette.Foreground);
        var toggle = new SKRect(blur.Right - 34, blur.MidY - 9, blur.Right, blur.MidY + 9);
        var hovered = blur.Contains(this.State.hover);
        var pressed = this.State.Pressed(blur);
        var colors = TerminalChrome.ButtonColors(palette, primary: this.app.config.BackgroundBlur, hovered: hovered, pressed: pressed);
        if (!this.app.config.BackgroundBlur) colors = colors with { Background = palette.Chrome };
        TerminalChrome.Button(canvas, toggle, colors, 9);
        if (this.State.settingsHighlight == TerminalIds.BackgroundBlur) TerminalChrome.Outline(canvas, toggle, palette.Accent, 9);
        var knob = this.app.config.BackgroundBlur ? toggle.Right - 15 : toggle.Left + 3;
        TerminalChrome.Surface(canvas, new SKRect(knob, toggle.Top + 3, knob + 12, toggle.Bottom - 3), this.app.config.BackgroundBlur ? colors.Foreground : TerminalChrome.ControlForeground(palette, palette.Chrome), 6);
    }

    private int EnvironmentHeight(string label, bool compact)
    {
        var entries = this.Environment(label);
        var count = this.State.settingField == label && this.State.settingsEnvironmentField == label ? this.State.settingsEnvironment.Count : entries?.Count ?? 0;
        if (count == 0) count = 1;
        count = Math.Min(count, compact ? 1 : 4);
        return compact ? 78 + count * 72 : 80 + count * 38;
    }

    private void DrawEnvironment(SKCanvas canvas, SKRect row, string label, bool compact, TerminalChromePalette palette)
    {
        this.State.settingsFieldRects[label] = new SKRect(row.Left + 12, row.Top + 44, row.Right - 12, row.Bottom - 8);
        this.Text(canvas, TerminalChrome.Ellipsis(this.State.settingsLabelFont, SettingsLabel(label), row.Width - 60), row.Left + 12, row.Top + 22, palette.Foreground, this.State.settingsLabelFont);
        var description = TerminalStrings.SettingsDescription(label);
        if (description is not null) this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, description, row.Width - 24), row.Left + 12, row.Top + 39, TerminalChrome.ControlForeground(palette, palette.Chrome, 4.5), this.State.smallFont);
        var add = new SKRect(row.Right - 32, row.Top + 8, row.Right - 10, row.Top + 30);
        this.State.settingsRects.Add((TerminalIds.AddEnvironment, add));
        var addHovered = add.Contains(this.State.hover);
        TerminalChrome.Button(canvas, add, TerminalChrome.SubtleButtonColors(palette, addHovered, this.State.Pressed(add)), 4);
        this.Icon(canvas, TerminalIcon.Plus, add.Left + 4, add.Top + 4, 14, addHovered ? palette.Foreground : TerminalChrome.ControlForeground(palette, palette.Chrome));
        var dictionary = this.Environment(label);
        var entries = this.State.settingField == label && this.State.settingsEnvironmentField == label ? this.State.settingsEnvironment : dictionary?.Select(entry => (Name: entry.Key, entry.Value)).ToList() ?? [];
        if (entries.Count == 0)
        {
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, TerminalStrings.NoEnvironmentVariables, row.Width - 35), row.Left + 12, row.Top + 64, TerminalChrome.ControlForeground(palette, palette.Chrome, 4.5), this.State.smallFont);
            return;
        }
        if (!compact)
        {
            var nameWidth = (row.Width - 62) * 0.36f;
            this.Text(canvas, TerminalStrings.EnvironmentName, row.Left + 12, row.Top + 58, TerminalChrome.ControlForeground(palette, palette.Chrome, 4.5), this.State.smallFont);
            this.Text(canvas, TerminalStrings.EnvironmentValue, row.Left + 20 + nameWidth, row.Top + 58, TerminalChrome.ControlForeground(palette, palette.Chrome, 4.5), this.State.smallFont);
        }
        var limit = compact ? 1 : 4;
        this.State.settingsEnvironmentOffset = Math.Clamp(this.State.settingsEnvironmentOffset, 0, Math.Max(0, entries.Count - limit));
        for (var index = this.State.settingsEnvironmentOffset; index < Math.Min(entries.Count, this.State.settingsEnvironmentOffset + limit); index++)
        {
            var entry = entries[index];
            var y = row.Top + (compact ? 48 : 64) + (index - this.State.settingsEnvironmentOffset) * (compact ? 72 : 38);
            var width = row.Width - 24;
            var name = compact ? new SKRect(row.Left + 12, y, row.Right - 42, y + 30) : new SKRect(row.Left + 12, y, row.Left + 12 + (width - 38) * 0.36f, y + 30);
            var value = compact ? new SKRect(row.Left + 12, y + 34, row.Right - 42, y + 64) : new SKRect(name.Right + 8, y, row.Right - 42, y + 30);
            var remove = new SKRect(row.Right - 34, y + 4, row.Right - 12, y + 26);
            this.DrawEnvironmentField(canvas, name, entry.Name, label, index, false, palette);
            this.DrawEnvironmentField(canvas, value, entry.Value, label, index, true, palette);
            var hit = EnvironmentHit(label, index, "remove");
            this.State.settingsEnvironmentRects.Add((hit, remove));
            var hovered = remove.Contains(this.State.hover);
            TerminalChrome.Button(canvas, remove, TerminalChrome.SubtleButtonColors(palette, hovered, this.State.Pressed(remove)), 4);
            this.Icon(canvas, TerminalIcon.Close, remove.Left + 4, remove.Top + 4, 14, hovered ? palette.Error : TerminalChrome.ControlForeground(palette, palette.Chrome));
        }
        if (entries.Count > limit)
        {
            var track = new SKRect(row.Right - 6, row.Top + 52, row.Right - 4, row.Bottom - 8);
            var thumb = Math.Max(15, track.Height * limit / entries.Count);
            var y = track.Top + (track.Height - thumb) * this.State.settingsEnvironmentOffset / (entries.Count - limit);
            TerminalChrome.Surface(canvas, track, palette.Border, 1);
            TerminalChrome.Surface(canvas, new SKRect(track.Left, y, track.Right, y + thumb), palette.Accent, 1);
        }
    }

    private void DrawEnvironmentField(SKCanvas canvas, SKRect field, string value, string label, int index, bool isValue, TerminalChromePalette palette)
    {
        var hit = EnvironmentHit(label, index, isValue ? "value" : "name");
        this.State.settingsEnvironmentRects.Add((hit, field));
        var active = this.State.settingField == label && this.State.settingsEnvironmentTarget == (index, isValue);
        var hovered = field.Contains(this.State.hover);
        TerminalChrome.Surface(canvas, field, palette.Background, 4);
        TerminalChrome.Outline(canvas, field, TerminalChrome.SettingsFieldBorder(palette, active, hovered), 4);
        if (active && this.Input() is { } input) TerminalChrome.InputText(canvas, field, input, this.State.font, palette);
        else this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, value.Length > 0 ? value : isValue ? TerminalStrings.EnvironmentValue : TerminalStrings.EnvironmentName, field.Width - 14), field.Left + 7, field.MidY + 6, value.Length > 0 ? palette.Foreground : TerminalChrome.ControlForeground(palette, palette.Background, 4.5));
    }

    private void DrawDropdown(SKCanvas canvas, SKRect bounds)
    {
        if (!this.State.settingsVisible || this.State.settingsDropdown is not { } field || this.State.settingsDropdownField.Width <= 0) return;
        if (!this.State.settingsFieldRects.TryGetValue(field, out var anchor)) { this.CloseDropdown(); return; }
        this.State.settingsDropdownField = anchor;
        var options = this.DropdownOptions(field);
        if (options.Length == 0) return;
        var offset = this.State.settingsDropdownOffset = Math.Clamp(this.State.settingsDropdownOffset, 0, Math.Max(0, options.Length - 6));
        var visible = Math.Min(6, options.Length);
        var height = visible * 30 + 8;
        var y = anchor.Bottom + 4 + height <= bounds.Bottom - 8 ? anchor.Bottom + 4 : Math.Max(bounds.Top + 4, anchor.Top - height - 4);
        var popup = new SKRect(anchor.Left, y, anchor.Right, y + height);
        using var shadow = new SKPaint { IsAntialias = true, ImageFilter = SKImageFilter.CreateDropShadow(0, 3, 7, 7, SKColors.Black.WithAlpha(125)), Color = this.State.Palette.Chrome };
        canvas.DrawRoundRect(popup, 5, 5, shadow);
        TerminalChrome.Surface(canvas, popup, this.State.Palette.Chrome, TerminalChrome.StyleRadius(this.State.Palette, 5));
        TerminalChrome.Outline(canvas, popup, this.State.Palette.Border, TerminalChrome.StyleRadius(this.State.Palette, 5));
        this.State.settingsDropdownRects.Clear();
        var current = this.DropdownValue(field);
        var hoverIndex = popup.Contains(this.State.hover) ? (int)((this.State.hover.Y - popup.Top - 4) / 30) : -1;
        for (var index = 0; index < visible; index++)
        {
            var option = options[offset + index];
            var row = new SKRect(popup.Left + 4, popup.Top + 4 + index * 30, popup.Right - 4, popup.Top + 4 + (index + 1) * 30);
            this.State.settingsDropdownRects.Add((option.Value, row));
            var selected = this.State.settingsDropdownKeyboard ? this.State.settingsDropdownSelection == offset + index :
                hoverIndex >= 0 && hoverIndex < visible ? hoverIndex == index : this.State.settingsDropdownSelection == offset + index;
            if (selected) TerminalChrome.Surface(canvas, row, this.State.Palette.Hover, TerminalChrome.StyleRadius(this.State.Palette, 4));
            if (option.Value == current) this.Icon(canvas, TerminalIcon.Check, row.Left + 6, row.Top + 8, 14, this.State.Palette.Accent);
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, option.Label, row.Width - 34), row.Left + 27, row.Top + 21, this.State.Palette.Foreground);
        }
    }

    private void DrawThemeCards(SKCanvas canvas, float left, float top, float right, int visible, TerminalChromePalette palette)
    {
        var spacing = this.AppearanceThemeSpacing;
        const float height = 94;
        var columns = this.State.settingsThemeColumns;
        var width = (right - left - spacing * (columns - 1)) / columns;
        var current = TerminalThemeIds.NormalizeShared(this.app.config.Theme);
        var themes = this.Themes;
        for (var index = this.State.settingsScroll * columns; index < Math.Min(themes.Count, (this.State.settingsScroll + visible) * columns); index++)
        {
            var theme = themes[index];
            var column = index % columns;
            var row = index / columns - this.State.settingsScroll;
            var card = new SKRect(left + column * (width + spacing), top + row * (height + spacing), left + column * (width + spacing) + width, top + row * (height + spacing) + height);
            var hit = TerminalIds.ThemePrefix + theme.Id;
            this.State.settingsRects.Add((hit, card));
            var selected = current == theme.Id;
            var highlighted = this.State.settingsHighlight == hit || card.Contains(this.State.hover);
            TerminalChrome.Surface(canvas, card, palette.Chrome, TerminalChrome.StyleRadius(palette, 7));
            TerminalChrome.Outline(canvas, card, selected || highlighted ? palette.Accent : palette.Border, TerminalChrome.StyleRadius(palette, 7));
            if (selected) TerminalChrome.Outline(canvas, TerminalChrome.Inset(card, 1, 1), palette.Accent, TerminalChrome.StyleRadius(palette, 6));
            var preview = new SKRect(card.Left + 7, card.Top + 7, card.Right - 7, card.Top + height - 31);
            TerminalChrome.Surface(canvas, preview, theme.Palette.Background, 4);
            using (var paint = new SKPaint { IsAntialias = true, Color = theme.Palette.Chrome })
            {
                canvas.DrawRect(preview.Left, preview.Top, preview.Width, 13, paint);
                paint.Color = theme.Palette.Chrome;
                canvas.DrawRect(preview.Left, preview.Top + 13, 24, preview.Height - 13, paint);
            }
            TerminalChrome.Surface(canvas, new SKRect(preview.Left + 6, preview.Top + 5, preview.Left + 10, preview.Top + 9), theme.Palette.Accent, 2);
            TerminalChrome.Surface(canvas, new SKRect(preview.Left + 14, preview.Top + 5, preview.Left + 18, preview.Top + 9), theme.Palette.Muted, 2);
            TerminalChrome.Surface(canvas, new SKRect(preview.Left + 8, preview.Top + 22, preview.Left + 18, preview.Top + 24), theme.Palette.Muted, 1);
            TerminalChrome.Surface(canvas, new SKRect(preview.Left + 8, preview.Top + 31, preview.Left + 15, preview.Top + 33), theme.Palette.Border, 1);
            const string prompt = "> ";
            const string output = "main  ";
            var commandX = preview.Left + 31;
            var promptWidth = this.State.smallFont.MeasureText(prompt);
            var outputWidth = this.State.smallFont.MeasureText(output);
            this.Text(canvas, prompt, commandX, preview.Top + 31, theme.Palette.Foreground, this.State.smallFont);
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, "git status", preview.Width - 42 - promptWidth), commandX + promptWidth, preview.Top + 31, theme.Keyword, this.State.smallFont);
            this.Text(canvas, output, commandX, preview.Top + 47, theme.Palette.Foreground, this.State.smallFont);
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, "~/kazeterm", preview.Width - 42 - outputWidth), commandX + outputWidth, preview.Top + 47, theme.String, this.State.smallFont);
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, theme.Name, card.Width - 42), card.Left + 10, card.Bottom - 13, palette.Foreground, this.State.smallFont);
            if (selected)
            {
                var check = new SKRect(card.Right - 26, card.Bottom - 25, card.Right - 10, card.Bottom - 9);
                TerminalChrome.Surface(canvas, check, palette.Accent, 8);
                this.Icon(canvas, TerminalIcon.Check, check.Left + 3, check.Top + 3, 10, SKColors.White);
            }
        }
    }

    private static bool IsAction(string label) => label is TerminalIds.NewProfile or TerminalIds.DiscoverProfiles or TerminalIds.ImportAlacritty or TerminalIds.CheckUpdate or TerminalIds.InstallUpdate or TerminalIds.ResetKeys;

    private IReadOnlyList<TerminalTheme> Themes => TerminalThemes.Available(this.app.config.Theme, this.app.config.ThemeMode);

    private static bool IsBoolean(string label) => label is TerminalIds.RestoreWorkspace or TerminalIds.CloseLastTab or TerminalIds.VerticalTabs or TerminalIds.TabBarVisible or TerminalIds.FocusOnHover or TerminalIds.HideMouseWhenTyping or TerminalIds.Minimap or TerminalIds.CopyOnSelect or TerminalIds.Bell or TerminalIds.KeyDebug or TerminalIds.Notifications or TerminalIds.BlinkingCursor or TerminalIds.Transitions or TerminalIds.BackgroundBlur or TerminalIds.AutoUpdate or TerminalIds.RemoteControl;

    private static string SettingsLabel(string label) => label.StartsWith(TerminalIds.KeyPrefix, StringComparison.Ordinal)
        ? TerminalStrings.Label(label[TerminalIds.KeyPrefix.Length..]) : TerminalStrings.Label(label);
}
