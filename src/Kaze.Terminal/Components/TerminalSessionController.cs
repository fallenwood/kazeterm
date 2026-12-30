namespace Kaze.Terminal;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;

internal sealed class TerminalSessionController(Application app) : TerminalApplicationPart(app)
{
    internal void NewTab(string? profile = null)
    {
        var selected = this.Profile(profile);
        var hasCustomCommand = this.app.options.CommandArguments is { Length: > 0 } || this.app.options.Shell is not null;
        var shell = this.app.options.Shell ?? selected?.Shell;
        var args = this.app.options.CommandArguments is { Length: > 0 } cmdArgs
            ? cmdArgs
            : this.app.options.Shell is null ? selected?.Arguments.ToArray() : null;
        var tab = this.app.layout.Add(this.app.options.Directory ?? selected?.WorkingDirectory ?? this.app.config.WorkingDirectory, shell, args, hasCustomCommand ? null : selected?.Name, environment: this.ProfileEnvironment(selected), shellIntegration: this.app.config.ShellIntegration);
        if (tab.Active?.Session is { } session) this.Configure(session.Buffer);
        this.State.settingsVisible = false;
        this.app.Invalidate();
    }

    internal void Split(bool vertical)
    {
        if (this.app.layout.Active is not { } tab) return;
        var profile = this.Profile();
        var directory = tab.Active?.Session?.WorkingDirectory ?? this.app.options.Directory ?? profile?.WorkingDirectory ?? this.app.config.WorkingDirectory;
        var pane = this.app.layout.Split(tab, vertical, directory, profile?.Shell, profile?.Arguments.ToArray(), this.ProfileEnvironment(profile), shellIntegration: this.app.config.ShellIntegration);
        if (pane.Session is { } session) this.Configure(session.Buffer);
    }

    internal void CloseTab(TerminalTab tab)
    {
        if (tab.Pinned || !this.app.layout.Tabs.Contains(tab)) return;
        if (this.app.layout.Tabs.Count == 1 && this.app.config.CloseOnLastTab)
        {
            this.app.Close();
            return;
        }
        this.ClearTabUiState(tab);
        this.app.layout.CloseTab(tab);
        if (this.app.layout.Tabs.Count == 0) this.NewTab();
    }

    internal void ClosePane(TerminalTab tab, TerminalPane pane)
    {
        if (ReferenceEquals(tab.Root, pane)) this.CloseTab(tab);
        else this.app.layout.ClosePane(tab, pane);
    }

    internal void CloseExitedPane(TerminalTab tab, TerminalPane pane)
    {
        if (this.app.IsCloseRequested || this.app.disposed || !this.app.layout.Tabs.Contains(tab) || !tab.Panes().Contains(pane))
        {
            return;
        }

        if (ReferenceEquals(tab.Root, pane))
        {
            this.CloseTabOnExit(tab);
            return;
        }

        this.app.layout.ClosePane(tab, pane);
        this.app.Invalidate();
    }

    private void CloseTabOnExit(TerminalTab tab)
    {
        if (this.app.layout.Tabs.Count == 1 && this.app.config.CloseOnLastTab)
        {
            this.app.CloseWithoutConfirmation();
            return;
        }

        this.ClearTabUiState(tab);
        this.app.layout.CloseTab(tab);
        if (this.app.layout.Tabs.Count == 0)
        {
            this.NewTab();
        }
        else
        {
            this.app.Invalidate();
        }
    }

    private void ClearTabUiState(TerminalTab tab)
    {
        if (this.app.manager.Drag is { } drag)
        {
            if (ReferenceEquals(drag.Tab, tab))
            {
                this.app.inputController.Mouse.ClearTabDrag(drag);
            }
            else if (ReferenceEquals(drag.Drop.Tab, tab))
            {
                drag.Drop = default;
            }
        }

        if (ReferenceEquals(this.State.contextTab, tab))
        {
            if (this.State.overlay == TerminalIds.RenameTab)
            {
                this.app.ui.Overlay.Cancel();
            }

            if (this.State.menu is "tab" or "groups")
            {
                this.State.menu = null;
            }
        }
    }

    internal void ApplyConfiguration()
    {
        this.State.SyncFonts();
        this.app.inputController.Mouse.RefreshCursor();
        foreach (var tab in this.app.layout.Tabs)
        foreach (var pane in tab.Panes())
        {
            if (pane.Session is { } session) this.Configure(session.Buffer);
            if (this.State.views.TryGetValue(pane, out var view))
            {
                view.ApplyConfiguration(this.app.config);
            }
        }
        if (this.State.editProfile is { } editing && !this.app.config.Profiles.Contains(editing))
            this.State.editProfile = this.app.config.Profiles.FirstOrDefault(profile => profile.Name == editing.Name);
    }

    internal void Configure(TerminalBuffer buffer)
    {
        buffer.SetScrollbackMode(this.app.config.ScrollbackMode);
        buffer.SetScrollbackLimit(this.app.config.Scrollback);
        buffer.Protocols.PaletteProvider = () =>
        {
            var palette = this.State.Palette;
            var ansi = this.State.AnsiColors();
            var converted = new TerminalColor[ansi.Length];
            for (var i = 0; i < ansi.Length; i++) converted[i] = new(ansi[i].Red, ansi[i].Green, ansi[i].Blue);
            var bg = palette.Background;
            var dark = (0.299f * bg.Red + 0.587f * bg.Green + 0.114f * bg.Blue) < 128f;
            return new(
                new(palette.Foreground.Red, palette.Foreground.Green, palette.Foreground.Blue),
                new(bg.Red, bg.Green, bg.Blue),
                new(palette.Accent.Red, palette.Accent.Green, palette.Accent.Blue),
                converted,
                dark);
        };
    }

    internal TerminalProfile? Profile(string? name = null) => this.app.config.Profile(name) ??
        (name is null ? null : this.app.services.SshProfiles.FirstOrDefault(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)));

    internal Dictionary<string, string> ProfileEnvironment(TerminalProfile? profile)
    {
        var environment = new Dictionary<string, string>(this.app.config.Environment, StringComparer.Ordinal);
        if (profile is not null) foreach (var value in profile.Environment) environment[value.Key] = value.Value;
        return environment;
    }

    internal TerminalView View(TerminalPane pane)
    {
        if (!this.State.views.TryGetValue(pane, out var value))
        {
            value = new TerminalView(this.app.config.FontSize, this.app.config.FontFamily);
            this.State.views[pane] = value;
        }
        value.ApplyConfiguration(this.app.config);
        return value;
    }

    internal TerminalSearch Search(TerminalPane pane)
    {
        if (!this.State.searches.TryGetValue(pane, out var value)) this.State.searches[pane] = value = new TerminalSearch();
        return value;
    }

    internal void Copy(TerminalPane? pane = null)
    {
        pane ??= this.app.layout.Active?.Active;
        if (pane?.Session is not { } session || this.app.keyboard is null) return;
        var selection = this.View(pane).SelectedText(session.Buffer);
        if (selection.Length > 0) TerminalClipboard.Write(this.app.keyboard, selection);
    }

    internal void SyncPrimarySelection(TerminalPane? pane = null)
    {
        pane ??= this.app.layout.Active?.Active;
        if (pane?.Session is not { } session) return;
        var selection = this.View(pane).SelectedText(session.Buffer);
        if (selection.Length > 0) TerminalClipboard.WritePrimary(selection);
    }

    internal void PastePrimary(TerminalPane? pane = null)
    {
        pane ??= this.app.layout.Active?.Active;
        if (pane?.Session is not { } session) return;
        var text = OperatingSystem.IsLinux()
            ? TerminalClipboard.ReadPrimary(this.app.keyboard, this.app.window.Handle)
            : this.app.ClipboardText;
        session.Paste(text);
    }

    internal bool SelectLastCommandOutput(TerminalPane? pane = null, bool copy = false)
    {
        pane ??= this.app.layout.Active?.Active;
        if (pane?.Session is not { } session) return false;
        if (!session.Buffer.TryGetLastCommandOutput(out var text, out var start, out var end)) return false;
        var view = this.View(pane);
        view.SelectAbsoluteRange(session.Buffer, start, end);
        if (copy && this.app.keyboard is not null && text.Length > 0) TerminalClipboard.Write(this.app.keyboard, text);
        this.app.Invalidate();
        return true;
    }

    internal bool JumpToPrompt(bool previous, TerminalPane? pane = null)
    {
        pane ??= this.app.layout.Active?.Active;
        if (pane?.Session is not { } session) return false;
        var moved = previous ? session.Buffer.JumpToPreviousPrompt() : session.Buffer.JumpToNextPrompt();
        if (moved) this.app.Invalidate();
        return moved;
    }

    internal void Paste(TerminalPane? pane = null)
    {
        pane ??= this.app.layout.Active?.Active;
        pane?.Session?.Paste(this.app.ClipboardText);
    }
}
