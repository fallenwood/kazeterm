namespace Kaze.Terminal;

using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

internal sealed class TerminalMenuComponent(Application app) : TerminalUiComponent(app)
{
    private const string Separator = "\0";
    private const float SeparatorHeight = 9;
    private const float MenuPadding = 8;
    private enum ProfileGroup { Local, Container, Ssh }

    public override UiElement Render() => Ui.Custom(this.RenderMenu);

    internal void RenderMenu(UiRenderContext context) => this.DrawMenu(context.Canvas, (int)context.Bounds.Width, (int)context.Bounds.Height);

    private (string Label, TerminalIcon Icon, string Hint)[] Items() => this.State.menu switch
    {
        "profiles" => this.ProfileItems(),
        "tab" => new[] { (TerminalIds.RenameTab, TerminalIcon.Pencil, "F2"), (TerminalIds.PinUnpin, TerminalIcon.Pin, ""), (TerminalIds.SetGroup, TerminalIcon.Folder, ">"), (TerminalIds.DuplicateTab, TerminalIcon.Copy, ""), (TerminalIds.SplitRight, TerminalIcon.SplitRight, ""), (TerminalIds.SplitDown, TerminalIcon.SplitDown, ""), (TerminalIds.CloseTab, TerminalIcon.Close, "") }
            .Concat((this.State.contextGroup ?? this.State.contextTab?.Group) is not null ? [(TerminalIds.RenameGroup, TerminalIcon.Pencil, ""), (TerminalIds.DissolveGroup, TerminalIcon.Close, "")] : []).ToArray(),
        "group" => [(TerminalIds.RenameGroup, TerminalIcon.Pencil, ""), (TerminalIds.DissolveGroup, TerminalIcon.Close, "")],
        "groups" => new[] { (TerminalIds.NoGroup, this.State.contextTab?.Group is null ? TerminalIcon.Check : TerminalIcon.None, "") }
            .Concat(this.app.layout.Groups.Select(group => (TerminalIds.GroupPrefix + group, string.Equals(this.State.contextTab?.Group, group, StringComparison.OrdinalIgnoreCase) ? TerminalIcon.Check : TerminalIcon.None, ""))).ToArray(),
        "pane" => this.PaneItems(),
        _ => new[] { (TerminalIds.NewTab, TerminalIcon.Plus, "Ctrl+Shift+T"), (TerminalIds.NewWindow, TerminalIcon.Window, ""), (TerminalIds.SplitRight, TerminalIcon.SplitRight, ""), (TerminalIds.SplitDown, TerminalIcon.SplitDown, ""), (TerminalIds.Search, TerminalIcon.Search, "Ctrl+Shift+F"), (TerminalIds.Settings, TerminalIcon.Settings, ""), (TerminalIds.ToggleTabBar, TerminalIcon.Panel, ""), (TerminalIds.VerticalTabs, TerminalIcon.Panel, ""), (TerminalIds.Quit, TerminalIcon.Close, "") }
    };

    private (string Label, TerminalIcon Icon, string Hint)[] PaneItems()
    {
        var baseItems = new List<(string Label, TerminalIcon Icon, string Hint)>
        {
            (TerminalIds.Copy, TerminalIcon.Copy, "Ctrl+Shift+C"),
            (TerminalIds.Paste, TerminalIcon.Paste, "Ctrl+Shift+V"),
            (TerminalIds.SelectAll, TerminalIcon.Check, ""),
            (TerminalIds.Search, TerminalIcon.Search, "Ctrl+Shift+F"),
            (TerminalIds.SplitRight, TerminalIcon.SplitRight, ""),
            (TerminalIds.SplitDown, TerminalIcon.SplitDown, ""),
            (TerminalIds.SwapPanes, TerminalIcon.Swap, ""),
            (TerminalIds.HidePane, TerminalIcon.Hide, ""),
            (TerminalIds.ShowHiddenPanes, TerminalIcon.ShowHidden, ""),
            (TerminalIds.ClosePane, TerminalIcon.Close, "")
        };
        if (this.app.layout.ActiveSession?.Buffer.Protocols.ShellIntegration.FindLastOutputBlock() is not null)
        {
            baseItems.Insert(3, (TerminalIds.CopyLastOutput, TerminalIcon.Copy, "Ctrl+Shift+O"));
            baseItems.Insert(4, (TerminalIds.SelectLastOutput, TerminalIcon.Check, ""));
        }
        return baseItems.ToArray();
    }

    private (string Label, TerminalIcon Icon, string Hint)[] ProfileItems()
    {
        var items = new List<(string Label, TerminalIcon Icon, string Hint)>();
        ProfileGroup? previous = null;
        foreach (var profile in this.app.services.Profiles.OrderBy(Group))
        {
            var group = Group(profile);
            if (previous is not null && previous != group) items.Add((Separator, TerminalIcon.None, ""));
            items.Add((profile.Name, TerminalIcon.Shell, ""));
            previous = group;
        }
        if (previous is not null) items.Add((Separator, TerminalIcon.None, ""));
        items.AddRange([(TerminalIds.Settings, TerminalIcon.Settings, ""), (TerminalIds.OpenConfigPath, TerminalIcon.Folder, ""), (TerminalIds.OpenConfigFile, TerminalIcon.File, ""), (TerminalIds.ImportAlacrittyConfig, TerminalIcon.Folder, ""), (TerminalIds.NewWindow, TerminalIcon.Window, ""), (TerminalIds.About, TerminalIcon.Info, "")]);
        return items.ToArray();
    }

    private static ProfileGroup Group(TerminalProfile profile)
    {
        var shell = Path.GetFileNameWithoutExtension(profile.Shell.Replace('\\', '/'));
        if (shell.Equals("docker", StringComparison.OrdinalIgnoreCase) || shell.Equals("podman", StringComparison.OrdinalIgnoreCase) ||
            profile.Name.StartsWith("docker ", StringComparison.OrdinalIgnoreCase) || profile.Name.StartsWith("podman ", StringComparison.OrdinalIgnoreCase)) return ProfileGroup.Container;
        if (shell.Equals("ssh", StringComparison.OrdinalIgnoreCase) || profile.Name.StartsWith("SSH ", StringComparison.OrdinalIgnoreCase)) return ProfileGroup.Ssh;
        return ProfileGroup.Local;
    }

    internal void DrawMenu(SKCanvas canvas, int width, int height)
    {
        var items = this.Items();
        var actions = new List<int>();
        var positions = new float[items.Length];
        var contentHeight = 0f;
        var rowHeight = Math.Max(TerminalChrome.MenuRow, this.State.font.Size + 12);
        for (var index = 0; index < items.Length; index++)
        {
            positions[index] = contentHeight;
            if (items[index].Label == Separator) contentHeight += SeparatorHeight;
            else { actions.Add(index); contentHeight += rowHeight; }
        }
        const int margin = 4;
        const int minimumWidth = 260;
        var maximumWidth = this.State.menu == "profiles" ? 720 : 640;
        const int textInset = 34;
        const int rightInset = 10;
        const int hintGap = 12;
        var menuWidth = (float)Math.Min(maximumWidth, Math.Max(0, width - margin * 2));
        var contentWidth = items.Where(item => item.Label != Separator).Select(item =>
        {
            var label = TerminalStrings.Label(item.Label);
            var hintWidth = item.Hint.Length == 0 ? 0 : this.State.smallFont.MeasureText(item.Hint);
            return textInset + this.State.font.MeasureText(label) + rightInset + (hintWidth > 0 ? hintGap + hintWidth : 0);
        }).DefaultIfEmpty(0).Max();
        menuWidth = Math.Min(menuWidth, Math.Max(minimumWidth, (float)Math.Ceiling(contentWidth)));
        var fullHeight = contentHeight + MenuPadding;
        var maximumHeight = Math.Max(0, height - margin * 2);
        var below = Math.Max(0, height - margin - this.State.menuAnchor.Y);
        var above = Math.Max(0, this.State.menuAnchor.Y - margin);
        var preferBelow = this.State.menu == "profiles" && below >= rowHeight + 8;
        var openAbove = fullHeight > maximumHeight && this.State.menu != "profiles" && above > below;
        var availableHeight = fullHeight > maximumHeight && (preferBelow || openAbove) ? (openAbove ? above : below) : maximumHeight;
        var availableContent = availableHeight - MenuPadding;
        var maximumOffset = 0;
        if (actions.Count > 0)
        {
            var last = actions[^1];
            for (var index = actions.Count - 1; index >= 0; index--)
            {
                if (positions[last] + rowHeight - positions[actions[index]] > availableContent) break;
                maximumOffset = index;
            }
        }
        this.State.menuItemCount = actions.Count;
        this.State.menuMaximumOffset = maximumOffset;
        this.State.menuOffset = Math.Clamp(this.State.menuOffset, 0, maximumOffset);
        int VisibleRows(int offset)
        {
            var end = offset;
            while (end < actions.Count && positions[actions[end]] + rowHeight - positions[actions[offset]] <= availableContent) end++;
            return end - offset;
        }
        if (this.State.menuSelection < 0 || this.State.menuSelection >= actions.Count) this.State.menuSelection = -1;
        if (this.State.menuSelection >= 0 && this.State.menuSelection < this.State.menuOffset) this.State.menuOffset = this.State.menuSelection;
        var visibleRows = actions.Count == 0 ? 0 : VisibleRows(this.State.menuOffset);
        while (this.State.menuSelection >= this.State.menuOffset + visibleRows && this.State.menuOffset < maximumOffset)
        {
            this.State.menuOffset++;
            visibleRows = VisibleRows(this.State.menuOffset);
        }
        var menuHeight = MenuPadding;
        if (visibleRows > 0) menuHeight += positions[actions[this.State.menuOffset + visibleRows - 1]] + rowHeight - positions[actions[this.State.menuOffset]];
        var x = Math.Clamp(this.State.menuAnchor.X, margin, Math.Max(margin, width - menuWidth - margin));
        var y = Math.Clamp(openAbove ? this.State.menuAnchor.Y - menuHeight : this.State.menuAnchor.Y, margin, Math.Max(margin, height - menuHeight - margin));
        var palette = TerminalChrome.PopupPalette(this.State.Palette);
        this.State.menuRects.Clear();
        this.State.menuSeparators.Clear();
        this.State.menuVisibleRows = visibleRows;
        var rect = new SKRect(x, y, x + menuWidth, y + menuHeight);
        this.State.menuRect = rect;
        using var shadow = new SKPaint { IsAntialias = true, ImageFilter = SKImageFilter.CreateDropShadow(0, 3, 8, 8, SKColors.Black.WithAlpha(145)), Color = palette.Chrome };
        canvas.DrawRoundRect(rect, 6, 6, shadow);
        TerminalChrome.Surface(canvas, rect, palette.Chrome, TerminalChrome.StyleRadius(palette, 6));
        TerminalChrome.Outline(canvas, rect, palette.Border, TerminalChrome.StyleRadius(palette, 6));
        for (var index = 0; index < visibleRows; index++)
        {
            var action = this.State.menuOffset + index;
            var itemIndex = actions[action];
            var top = y + MenuPadding / 2 + positions[itemIndex] - positions[actions[this.State.menuOffset]];
            if (index > 0 && items[itemIndex - 1].Label == Separator)
            {
                var separator = new SKRect(x + 10, top - SeparatorHeight, x + menuWidth - 10, top);
                this.State.menuSeparators.Add(separator);
                TerminalChrome.Line(canvas, separator.Left, separator.MidY, separator.Right, separator.MidY, palette.Border);
            }
            var (label, icon, hint) = items[itemIndex];
            var row = new SKRect(x + 4, top, x + menuWidth - 4, top + rowHeight);
            this.State.menuRects.Add((label, row));
            if (action == this.State.menuSelection || this.State.menuSelection < 0 && row.Contains(this.State.hover)) TerminalChrome.Surface(canvas, row, palette.Hover, TerminalChrome.StyleRadius(palette, 4));
            this.Icon(canvas, icon, x + 10, row.MidY - 8, 15, palette.Muted);
            var hintWidth = hint.Length == 0 ? 0 : this.State.smallFont.MeasureText(hint);
            var available = menuWidth - textInset - rightInset - (hintWidth > 0 ? hintGap + hintWidth : 0);
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, TerminalStrings.Label(label), available), x + textInset, row.MidY + 5, palette.Foreground);
            if (hint.Length > 0) this.Text(canvas, hint, x + menuWidth - rightInset - hintWidth, row.MidY + 5, palette.Muted, this.State.smallFont);
        }
        if (visibleRows < actions.Count && visibleRows > 0)
        {
            var track = new SKRect(rect.Right - 6, rect.Top + 6, rect.Right - 4, rect.Bottom - 6);
            var thumbHeight = Math.Max(20, track.Height * visibleRows / actions.Count);
            var travel = track.Height - thumbHeight;
            var thumbTop = track.Top + (maximumOffset > 0 ? travel * this.State.menuOffset / maximumOffset : 0);
            TerminalChrome.Surface(canvas, track, palette.Border, 1);
            TerminalChrome.Surface(canvas, new SKRect(track.Left, thumbTop, track.Right, thumbTop + thumbHeight), palette.Muted, 1);
        }
    }

    internal void Scroll(int rows)
    {
        this.State.menuOffset = Math.Clamp(this.State.menuOffset + rows, 0, this.State.menuMaximumOffset);
        this.State.menuSelection = -1;
        this.app.Invalidate();
    }

    internal bool HandleKey(Key key)
    {
        if (key is not (Key.Up or Key.Down or Key.Right or Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Enter or Key.KeypadEnter)) return false;
        var items = this.Items().Where(item => item.Label != Separator).ToArray();
        if (items.Length == 0) return true;
        var selected = this.State.menuSelection;
        var visible = Math.Max(1, this.State.menuVisibleRows);
        if (key == Key.Right && this.State.menu == "tab" && selected >= 0 && items[selected].Label == TerminalIds.SetGroup)
        {
            this.ExecuteMenu(TerminalIds.SetGroup);
        }
        else if (key is Key.Enter or Key.KeypadEnter)
        {
            var label = items[Math.Clamp(selected < 0 ? 0 : selected, 0, items.Length - 1)].Label;
            this.ExecuteMenu(label);
            if (label != TerminalIds.SetGroup) this.State.menu = null;
        }
        else if (key != Key.Right)
        {
            selected = key switch
            {
                Key.Up => selected < 0 ? items.Length - 1 : selected - 1,
                Key.Down => selected < 0 ? 0 : selected + 1,
                Key.PageUp => selected < 0 ? 0 : selected - visible,
                Key.PageDown => selected < 0 ? visible - 1 : selected + visible,
                Key.Home => 0,
                _ => items.Length - 1
            };
            this.State.menuSelection = Math.Clamp(selected, 0, items.Length - 1);
            if (this.State.menuSelection < this.State.menuOffset) this.State.menuOffset = this.State.menuSelection;
            if (this.State.menuSelection >= this.State.menuOffset + visible) this.State.menuOffset = this.State.menuSelection - visible + 1;
        }
        this.app.Invalidate();
        return true;
    }

    internal void ExecuteMenu(string label)
    {
        var tab = this.State.contextTab ?? this.app.layout.Active;
        var group = this.State.contextGroup ?? tab?.Group;
        if (label != TerminalIds.SetGroup && (label != TerminalIds.Quit || this.State.overlay is null)) { this.State.contextTab = null; this.State.contextGroup = null; }
        switch (label)
        {
            case TerminalIds.NewTab: this.app.sessions.NewTab(); break;
            case TerminalIds.NewWindow: this.app.NewWindow(); break;
            case TerminalIds.SplitRight: this.app.sessions.Split(true); break;
            case TerminalIds.SplitDown: this.app.sessions.Split(false); break;
            case TerminalIds.SwapPanes: if (tab is not null) this.app.layout.Swap(tab); break;
            case TerminalIds.HidePane: if (tab?.Active is { } hidden) { hidden.Hidden = !hidden.Hidden; this.app.layout.NextPane(tab); } break;
            case TerminalIds.ShowHiddenPanes: if (tab is not null) this.app.layout.ShowPanes(tab); break;
            case TerminalIds.ClosePane: if (tab?.Active is { } close) this.app.sessions.ClosePane(tab, close); break;
            case TerminalIds.CloseTab: if (tab is not null) this.app.sessions.CloseTab(tab); break;
            case TerminalIds.PinUnpin: if (tab is not null) { tab.Pinned = !tab.Pinned; this.app.layout.Notify(); } break;
            case TerminalIds.RenameTab: if (tab is not null) this.app.ui.Overlay.RenameTab(tab); break;
            case TerminalIds.SetGroup:
                if (tab is not null)
                {
                    var row = this.State.menuRects.FirstOrDefault(value => value.Label == TerminalIds.SetGroup).Rect;
                    var anchor = row.Width > 0 ? new SKPoint(row.Right + 4, row.Top - 4) : this.State.menuAnchor;
                    this.State.contextTab = tab;
                    this.ShowMenu("groups", anchor, false);
                }
                break;
            case TerminalIds.RenameGroup: if (group is not null) this.app.ui.Overlay.RenameGroup(group); break;
            case TerminalIds.DissolveGroup: if (group is not null) this.app.layout.DissolveGroup(group); break;
            case TerminalIds.NoGroup: if (tab is not null) this.app.layout.SetTabGroup(tab, null); break;
            case TerminalIds.DuplicateTab: if (tab is not null) { var source = tab.Active?.Session; this.app.layout.Add(source?.WorkingDirectory, source?.Shell, source?.Arguments, TerminalStrings.DuplicateTabTitle(tab.DisplayTitle), tab.Group); } break;
            case TerminalIds.Copy: this.app.sessions.Copy(); break;
            case TerminalIds.Paste: this.app.sessions.Paste(); break;
            case TerminalIds.SelectAll: if (tab?.Active is { } all && all.Session is { } session) this.app.sessions.View(all).SelectAll(session.Buffer); break;
            case TerminalIds.SelectLastOutput: this.app.sessions.SelectLastCommandOutput(tab?.Active, copy: false); break;
            case TerminalIds.CopyLastOutput: this.app.sessions.SelectLastCommandOutput(tab?.Active, copy: true); break;
            case TerminalIds.Search: this.State.searchVisible = true; this.State.searchFocused = true; break;
            case TerminalIds.Settings: this.app.ui.Settings.ToggleSettings(); break;
            case TerminalIds.ToggleTabBar: this.app.config.TabBarVisible = !this.app.config.TabBarVisible; this.app.MarkSettingsDirty(); break;
            case TerminalIds.VerticalTabs: this.app.config.VerticalTabs = !this.app.config.VerticalTabs; this.app.MarkSettingsDirty(); break;
            case TerminalIds.OpenConfigPath: this.app.services.OpenFile(Path.GetDirectoryName(this.app.options.Config ?? TerminalConfiguration.ConfigurationPath) ?? ""); break;
            case TerminalIds.OpenConfigFile: this.app.services.OpenConfigFile(); break;
            case TerminalIds.ImportAlacrittyConfig: this.State.settingsVisible = true; this.State.settingsPage = TerminalSettingsPage.Imports; break;
            case TerminalIds.About: this.State.overlay = TerminalIds.About; break;
            case TerminalIds.Quit: this.app.Close(); break;
            case TerminalIds.NewProfile: this.app.config.Profiles.Add(new TerminalProfile { Name = TerminalStrings.NewProfileName(this.app.config.Profiles.Count + 1), Shell = TerminalSession.DefaultShell() }); this.app.MarkSettingsDirty(); break;
            default:
                if (label.StartsWith(TerminalIds.GroupPrefix, StringComparison.Ordinal) && tab is not null)
                {
                    if (!this.app.layout.SetTabGroup(tab, label[TerminalIds.GroupPrefix.Length..])) this.State.error = TerminalStrings.InvalidGroupName;
                }
                else if (this.app.services.Profiles.Any(value => value.Name == label)) this.app.sessions.NewTab(label);
                break;
        }
    }

    internal void ShowMenu(string name, SKPoint anchor, bool toggle = true)
    {
        if (this.State.menu != name || this.State.menuAnchor != anchor) { this.State.menuOffset = 0; this.State.menuSelection = -1; }
        this.State.menuAnchor = anchor;
        this.State.menu = toggle && this.State.menu == name ? null : name;
        if (name is not ("tab" or "group" or "groups")) { this.State.contextTab = null; this.State.contextGroup = null; }
        if (this.State.menu == "profiles") this.app.services.RefreshSshProfiles();
        this.app.Invalidate();
    }
}
