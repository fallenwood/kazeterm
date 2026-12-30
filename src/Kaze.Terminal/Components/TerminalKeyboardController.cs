namespace Kaze.Terminal;

using Silk.NET.Input;
using Silk.NET.Windowing;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;

internal sealed class TerminalKeyboardController(Application app) : TerminalApplicationPart(app)
{
    internal const int InitialRepeatDelay = 350;
    internal const int RepeatInterval = 45;
    private (IKeyboard Keyboard, Key Key, long Next)? repeat;

    internal void KeyChar(IKeyboard keyboard, char value)
    {
        if (this.State.overlay == TerminalIds.CloseWindow) return;
        if (char.IsControl(value) || keyboard.IsKeyPressed(Key.ControlLeft) || keyboard.IsKeyPressed(Key.ControlRight)) return;
        this.app.inputController.Mouse.Typing();
        if (this.State.hintsActive)
        {
            var copyMode = keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight);
            this.HandleHintChar(value, copyMode);
            return;
        }
        if (this.app.ui.Overlay.Input() is not null) { this.app.ui.Overlay.Type(value.ToString()); return; }
        if (this.State.settingsVisible && this.State.settingsDropdown is not null) { this.app.ui.Settings.DropdownType(value); return; }
        if (this.State.settingsSearch) { this.State.settingsQuery += value; this.State.settingsScroll = 0; this.State.settingsSearchIndex = 0; this.app.Invalidate(); return; }
        if (this.State.settingsVisible && TerminalSettingsComponent.IsFontField(this.State.settingField))
        {
            this.State.fontText.Insert(value.ToString()); this.State.settingValue = this.State.fontText.Value; this.app.ui.Font.RefreshFonts(this.State.settingValue); this.app.Invalidate(); return;
        }
        if (this.State.settingsVisible)
        {
            if (this.app.ui.Settings.Input() is not null) { this.app.ui.Settings.Type(value.ToString()); return; }
            if (this.State.settingField is not null) { this.State.settingValue += value; this.app.Invalidate(); }
            return;
        }
        if (this.State.searchVisible && this.State.searchFocused && this.app.layout.Active?.Active is { } pane && pane.Session is { } session)
        {
            var search = this.app.sessions.Search(pane);
            search.Query += value; search.Reset(); search.Find(session.Buffer); if (search.Matches.Count > 0) search.Next();
            this.app.sessions.View(pane).SetMatches(search.Matches, search.Selected);
            this.app.Invalidate();
            return;
        }
        if (this.State.settingField is not null) { this.State.settingValue += value; this.app.Invalidate(); return; }
        var shift = keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight);
        var alt = keyboard.IsKeyPressed(Key.AltLeft) || keyboard.IsKeyPressed(Key.AltRight);
        var super = keyboard.IsKeyPressed(Key.SuperLeft) || keyboard.IsKeyPressed(Key.SuperRight);
        this.app.layout.ActiveSession?.SendText(value.ToString(), false, shift, alt, TerminalKeyEventType.Press, super);
        if (this.app.layout.Active?.Active is { } active) this.app.sessions.View(active).ClearSelection();
        this.app.Invalidate();
    }

    internal void KeyDown(IKeyboard keyboard, Key key, int scancode)
    {
        if (key is Key.ControlLeft or Key.ControlRight) this.app.inputController.Mouse.ControlChanged(keyboard);
        if (key is not (Key.ControlLeft or Key.ControlRight or Key.ShiftLeft or Key.ShiftRight or Key.AltLeft or Key.AltRight or Key.SuperLeft or Key.SuperRight)) this.app.inputController.Mouse.Typing();
        if (this.repeat is { } current && current.Key == key && ReferenceEquals(current.Keyboard, keyboard)) return;
        if (key is not (Key.ControlLeft or Key.ControlRight or Key.ShiftLeft or Key.ShiftRight or Key.AltLeft or Key.AltRight or Key.SuperLeft or Key.SuperRight)) this.StopRepeat();
        var control = keyboard.IsKeyPressed(Key.ControlLeft) || keyboard.IsKeyPressed(Key.ControlRight);
        var shift = keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight);
        var alt = keyboard.IsKeyPressed(Key.AltLeft) || keyboard.IsKeyPressed(Key.AltRight);
        var super = keyboard.IsKeyPressed(Key.SuperLeft) || keyboard.IsKeyPressed(Key.SuperRight);
        if (this.ShouldRepeat(key, control, shift, alt, super))
        {
            this.repeat = (keyboard, key, TerminalUiState.Now + InitialRepeatDelay);
        }
        this.ProcessKeyDown(keyboard, key, scancode);
    }

    internal void KeyUp(IKeyboard keyboard, Key key, int _)
    {
        if (key is Key.ControlLeft or Key.ControlRight) this.app.inputController.Mouse.ControlChanged(keyboard);
        if (this.repeat is { } current && current.Key == key && ReferenceEquals(current.Keyboard, keyboard)) this.StopRepeat();
        if (!this.State.settingsVisible && this.State.overlay is null && this.State.menu is null && this.State.settingField is null && !this.State.searchFocused
            && this.app.layout.ActiveSession is { } session
            && (session.Buffer.KittyKeyboardFlags & TerminalKittyKeyboardFlags.ReportEventTypes) != 0)
        {
            var control = keyboard.IsKeyPressed(Key.ControlLeft) || keyboard.IsKeyPressed(Key.ControlRight);
            var shift = keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight);
            var alt = keyboard.IsKeyPressed(Key.AltLeft) || keyboard.IsKeyPressed(Key.AltRight);
            var super = keyboard.IsKeyPressed(Key.SuperLeft) || keyboard.IsKeyPressed(Key.SuperRight);
            if (key == Key.KeypadEnter) session.SendKey(TerminalKey.Enter, control, shift, alt, TerminalKeyEventType.Release, super);
            else if (Enum.TryParse<TerminalKey>(key.ToString(), out var terminalKey)) session.SendKey(terminalKey, control, shift, alt, TerminalKeyEventType.Release, super);
        }
    }

    internal void StopRepeat() => this.repeat = null;

    internal int RepeatDelay(long now) => this.repeat is { } current ? (int)Math.Clamp(current.Next - now, 0, InitialRepeatDelay) : int.MaxValue;

    internal void Repeat(long now)
    {
        if (this.repeat is not { } current || now < current.Next) return;
        if (!current.Keyboard.IsKeyPressed(current.Key)) { this.StopRepeat(); return; }
        var control = current.Keyboard.IsKeyPressed(Key.ControlLeft) || current.Keyboard.IsKeyPressed(Key.ControlRight);
        var shift = current.Keyboard.IsKeyPressed(Key.ShiftLeft) || current.Keyboard.IsKeyPressed(Key.ShiftRight);
        var alt = current.Keyboard.IsKeyPressed(Key.AltLeft) || current.Keyboard.IsKeyPressed(Key.AltRight);
        var super = current.Keyboard.IsKeyPressed(Key.SuperLeft) || current.Keyboard.IsKeyPressed(Key.SuperRight);
        if (!this.ShouldRepeat(current.Key, control, shift, alt, super)) { this.StopRepeat(); return; }
        this.repeat = (current.Keyboard, current.Key, now + RepeatInterval);
        this.ProcessKeyDown(current.Keyboard, current.Key, 0, TerminalKeyEventType.Repeat);
    }

    private bool ShouldRepeat(Key key, bool control, bool shift, bool alt, bool super = false)
    {
        if (this.State.overlay == TerminalIds.CloseWindow || this.State.hintsActive) return false;
        if (this.State.keyCapture is not null) return false;
        if (this.State.settingsVisible && this.State.settingsDropdown is not null && key is Key.Up or Key.Down or Key.Home or Key.End) return true;
        if (TerminalKeyBindings.Resolve(this.app.config.KeyBindings, TerminalKeyBindings.Key(key.ToString(), control, shift, alt, super)) is not null) return false;
        if (key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            return this.State.menu is not null || !this.State.settingsVisible || this.State.settingsSearch || this.State.settingField is not null || key is Key.PageUp or Key.PageDown or Key.Home or Key.End;
        }
        if (key is Key.Backspace or Key.Delete) return !this.State.settingsVisible || this.State.settingsSearch || this.State.settingField is not null;
        if (key is Key.Enter or Key.KeypadEnter or Key.Tab)
        {
            return !this.State.settingsVisible && this.State.menu is null && this.State.settingField is null && !this.State.searchFocused;
        }
        if (control && !shift && !alt && key is >= Key.A and <= Key.Z && !this.State.settingsVisible && this.State.menu is null && this.State.settingField is null && !this.State.searchFocused)
        {
            if (key == Key.V) return false;
            if (key == Key.C && this.app.layout.Active?.Active is { } pane && pane.Session is { } session)
            {
                return this.app.sessions.View(pane).SelectedText(session.Buffer).Length == 0;
            }
            return true;
        }
        return false;
    }

    private void ProcessKeyDown(IKeyboard keyboard, Key key, int _, TerminalKeyEventType eventType = TerminalKeyEventType.Press)
    {
        var control = keyboard.IsKeyPressed(Key.ControlLeft) || keyboard.IsKeyPressed(Key.ControlRight);
        var shift = keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight);
        var alt = keyboard.IsKeyPressed(Key.AltLeft) || keyboard.IsKeyPressed(Key.AltRight);
        var super = keyboard.IsKeyPressed(Key.SuperLeft) || keyboard.IsKeyPressed(Key.SuperRight);
        if (this.app.config.KeyDebug) { this.State.debugKey = (control ? "Ctrl+" : "") + (shift ? "Shift+" : "") + (alt ? "Alt+" : "") + (super ? "Super+" : "") + key; this.app.Invalidate(); }
        if (this.State.hintsActive)
        {
            if (key == Key.Escape) { this.CloseHints(); return; }
            if (key == Key.Backspace)
            {
                if (this.State.hintInput.Length > 0) this.State.hintInput = this.State.hintInput[..^1];
                else this.CloseHints();
                this.app.Invalidate();
                return;
            }
            if (key is Key.ControlLeft or Key.ControlRight or Key.ShiftLeft or Key.ShiftRight or Key.AltLeft or Key.AltRight or Key.SuperLeft or Key.SuperRight) return;
            if (!control && !alt && !super && key is >= Key.A and <= Key.Z)
            {
                this.HandleHintChar((char)('a' + (key - Key.A)), shift);
                return;
            }
            this.CloseHints();
            return;
        }
        if (this.State.overlay == TerminalIds.CloseWindow)
        {
            this.app.ui.Overlay.HandleKey(keyboard, key, control, shift);
            return;
        }
        if (key == Key.Escape && this.app.manager.Drag is { } drag) { this.app.inputController.Mouse.ClearTabDrag(drag); return; }
        if (this.State.settingsVisible && this.State.settingsDropdown is not null && this.app.ui.Settings.DropdownKey(key)) return;
        if (this.app.ui.Overlay.Input() is not null && key != Key.Escape)
        {
            this.app.ui.Overlay.HandleKey(keyboard, key, control, shift);
            return;
        }
        if (this.State.settingsSearch && key == Key.Backspace) { if (this.State.settingsQuery.Length > 0) this.State.settingsQuery = this.State.settingsQuery[..^1]; this.State.settingsScroll = 0; this.State.settingsSearchIndex = 0; this.app.Invalidate(); return; }
        if (this.State.settingsSearch && key == Key.Escape) { this.State.settingsSearch = false; this.State.settingsQuery = ""; this.State.settingsScroll = 0; this.app.Invalidate(); return; }
        if (this.State.settingsSearch && key is Key.Down or Key.Up) { this.app.ui.Settings.SearchIndex(key == Key.Down ? 1 : -1); return; }
        if (this.State.settingsSearch && key is Key.Enter or Key.KeypadEnter) { this.app.ui.Settings.OpenSearchResult(); return; }
        if (this.State.settingsVisible && control && key == Key.F)
        {
            if (this.app.ui.Settings.FinishField()) { this.State.settingsSearch = true; this.State.keyCapture = null; }
            this.app.Invalidate(); return;
        }
        if (this.State.keyCapture is { } capture)
        {
            if (key is Key.ControlLeft or Key.ControlRight or Key.ShiftLeft or Key.ShiftRight or Key.AltLeft or Key.AltRight or Key.SuperLeft or Key.SuperRight) return;
            if (key == Key.Escape) { this.State.keyCapture = null; this.app.Invalidate(); return; }
            var shortcut = TerminalKeyBindings.Key(key.ToString(), control, shift, alt, super);
            if (TerminalKeyBindings.TrySet(this.app.config.KeyBindings, capture, shortcut, out var keyError)) { this.State.keyCapture = null; this.State.error = null; this.app.ui.Settings.SaveSettings(); }
            else this.State.error = keyError;
            this.app.Invalidate(); return;
        }
        if (key is Key.ControlLeft or Key.ControlRight or Key.ShiftLeft or Key.ShiftRight or Key.AltLeft or Key.AltRight or Key.SuperLeft or Key.SuperRight) return;
        if (key == Key.Escape)
        {
            if (this.State.overlay is not null)
            {
                this.app.ui.Overlay.Cancel();
            }
            else if (this.State.menu is not null) { this.State.menu = null; this.State.contextTab = null; this.State.contextGroup = null; }
            else if (this.State.settingsVisible && TerminalSettingsComponent.IsFontField(this.State.settingField) && this.State.fontDropdownOpen) this.State.fontDropdownOpen = false;
            else if (this.State.settingsVisible && this.State.settingField is not null) this.app.ui.Settings.DiscardField();
            else if (this.State.settingsVisible) this.app.ui.Settings.CloseSettings();
            else if (this.State.searchVisible) { this.State.searchVisible = false; this.State.searchFocused = false; }
            else this.app.layout.ActiveSession?.SendKey(TerminalKey.Escape);
            this.app.Invalidate(); return;
        }
        if (this.State.menu is not null && this.app.ui.Menu.HandleKey(key)) return;
        if (!this.State.settingsVisible && this.State.searchVisible && this.State.searchFocused && this.app.layout.Active?.Active is { } searchPane && searchPane.Session is { } searchSession)
        {
            var search = this.app.sessions.Search(searchPane);
            if (key == Key.Backspace && search.Query.Length > 0) search.Query = search.Query[..^1];
            else if (key == Key.Enter || key == Key.KeypadEnter) { this.app.ui.Search.SearchNext(shift); return; }
            else if (key == Key.F3) { this.app.ui.Search.SearchNext(shift); return; }
            if (key == Key.Backspace) search.Reset();
            search.Find(searchSession.Buffer);
            if (key == Key.Backspace && search.Matches.Count > 0) search.Next();
            this.app.sessions.View(searchPane).SetMatches(search.Matches, search.Selected);
            this.app.Invalidate();
            if (key == Key.Backspace) return;
        }
        if (this.State.settingField is not null)
        {
            if (TerminalSettingsComponent.IsFontField(this.State.settingField) && this.State.settingsVisible) { this.app.ui.Font.FontKey(key, control, shift, keyboard); this.app.Invalidate(); return; }
            if (this.app.ui.Settings.Input() is not null) { this.app.ui.Settings.InputKey(keyboard, key, control, shift); return; }
            if (key == Key.Backspace && this.State.settingValue.Length > 0) this.State.settingValue = this.State.settingValue[..^1];
            if (key == Key.Enter || key == Key.KeypadEnter)
            {
                if (this.app.ui.Settings.ApplySetting()) { this.State.settingField = null; this.State.overlay = null; }
            }
            this.app.Invalidate(); return;
        }
        if (this.State.settingsVisible && key is Key.PageUp or Key.PageDown or Key.Home or Key.End)
        {
            this.State.settingsScroll = key == Key.Home ? 0 : key == Key.End ? int.MaxValue : Math.Max(0, this.State.settingsScroll + (key == Key.PageDown ? this.State.settingsVisibleRows : -this.State.settingsVisibleRows));
            this.app.Invalidate(); return;
        }
        var action = TerminalKeyBindings.Resolve(this.app.config.KeyBindings, TerminalKeyBindings.Key(key.ToString(), control, shift, alt, super));
        if (this.State.settingsVisible && action is TerminalIds.Copy or TerminalIds.Paste) return;
        if (action is not null && this.ExecuteAction(action)) return;
        if (control && !shift && key >= Key.Number1 && key <= Key.Number9) { this.app.layout.Activate(Math.Min(this.app.layout.Tabs.Count - 1, key - Key.Number1)); return; }
        if (this.State.settingsVisible) return;
        if (control && !shift && key == Key.C && this.app.layout.Active?.Active is { } copyPane && copyPane.Session is { } copySession && this.app.sessions.View(copyPane).SelectedText(copySession.Buffer).Length > 0)
        {
            this.app.sessions.Copy(); return;
        }
        if (control && !shift && key == Key.V) { this.app.sessions.Paste(); return; }
        if (key == Key.KeypadEnter) this.app.layout.ActiveSession?.SendKey(TerminalKey.Enter, control, shift, alt, eventType, super);
        else if (Enum.TryParse<TerminalKey>(key.ToString(), out var terminalKey)) this.app.layout.ActiveSession?.SendKey(terminalKey, control, shift, alt, eventType, super);
        if (this.app.layout.Active?.Active is { } activePane) this.app.sessions.View(activePane).ClearSelection();
        this.app.Invalidate();
    }

    internal bool ExecuteAction(string action)
    {
        switch (action)
        {
            case TerminalIds.NewTab: this.app.sessions.NewTab(); break;
            case TerminalIds.NewWindow: this.app.NewWindow(); break;
            case TerminalIds.ClosePane: if (this.app.layout.Active?.Active is { } close && this.app.layout.Active is { } closeTab) this.app.sessions.ClosePane(closeTab, close); break;
            case TerminalIds.SplitRight: this.app.sessions.Split(true); break;
            case TerminalIds.SplitDown: this.app.sessions.Split(false); break;
            case TerminalIds.Search: this.app.ui.Search.ToggleSearch(); break;
            case TerminalIds.Copy: this.app.sessions.Copy(); break;
            case TerminalIds.Paste: this.app.sessions.Paste(); break;
            case TerminalIds.ToggleTabBar: this.app.config.TabBarVisible = !this.app.config.TabBarVisible; this.app.MarkSettingsDirty(); break;
            case TerminalIds.SwapPanes: if (this.app.layout.Active is { } swap) this.app.layout.Swap(swap); break;
            case TerminalIds.Settings: this.app.ui.Settings.ToggleSettings(); break;
            case TerminalIds.Fullscreen: this.app.window.WindowState = this.app.window.WindowState == WindowState.Fullscreen ? WindowState.Normal : WindowState.Fullscreen; break;
            case TerminalIds.NextPane: if (this.app.layout.Active is { } next) this.app.layout.NextPane(next); break;
            case TerminalIds.PreviousPane: if (this.app.layout.Active is { } previous) this.app.layout.NextPane(previous, true); break;
            case TerminalIds.NextTab: this.app.layout.NextTab(); break;
            case TerminalIds.PreviousTab: this.app.layout.NextTab(true); break;
            case TerminalIds.FocusLeft: case TerminalIds.FocusRight: case TerminalIds.FocusUp: case TerminalIds.FocusDown: if (this.app.layout.Active is { } focus) this.app.inputController.FocusDirection(focus, action == TerminalIds.FocusLeft ? Key.Left : action == TerminalIds.FocusRight ? Key.Right : action == TerminalIds.FocusUp ? Key.Up : Key.Down); break;
            case TerminalIds.RenameTab: if (this.app.layout.Active is { } rename) this.app.ui.Overlay.RenameTab(rename); break;
            case TerminalIds.NextMatch: this.app.ui.Search.SearchNext(); break;
            case TerminalIds.PreviousMatch: this.app.ui.Search.SearchNext(true); break;
            case TerminalIds.PreviousPrompt: this.app.sessions.JumpToPrompt(previous: true); break;
            case TerminalIds.NextPrompt: this.app.sessions.JumpToPrompt(previous: false); break;
            case TerminalIds.SelectLastOutput: this.app.sessions.SelectLastCommandOutput(copy: false); break;
            case TerminalIds.CopyLastOutput: this.app.sessions.SelectLastCommandOutput(copy: true); break;
            case TerminalIds.Hints: this.ToggleHints(); break;
            case TerminalIds.ZoomPane: if (this.app.layout.Active is { } zoomTab) this.app.layout.ToggleZoom(zoomTab); break;
            case TerminalIds.EqualizePanes: if (this.app.layout.Active is { } eqTab) this.app.layout.Equalize(eqTab); break;
            case TerminalIds.ResizePaneLeft: if (this.app.layout.Active is { } rlTab) this.app.layout.ResizePane(rlTab, vertical: true, delta: -0.05f); break;
            case TerminalIds.ResizePaneRight: if (this.app.layout.Active is { } rrTab) this.app.layout.ResizePane(rrTab, vertical: true, delta: 0.05f); break;
            case TerminalIds.ResizePaneUp: if (this.app.layout.Active is { } ruTab) this.app.layout.ResizePane(ruTab, vertical: false, delta: -0.05f); break;
            case TerminalIds.ResizePaneDown: if (this.app.layout.Active is { } rdTab) this.app.layout.ResizePane(rdTab, vertical: false, delta: 0.05f); break;
            case TerminalIds.CommandPalette:
                if (this.State.overlay == TerminalIds.CommandPalette) this.app.ui.Overlay.Cancel();
                else this.app.ui.Overlay.OpenCommandPalette();
                break;
            case TerminalIds.IncreaseFont: this.app.config.FontSize = Math.Min(40, this.app.config.FontSize + 1); this.app.MarkSettingsDirty(); break;
            case TerminalIds.DecreaseFont: this.app.config.FontSize = Math.Max(8, this.app.config.FontSize - 1); this.app.MarkSettingsDirty(); break;
            case TerminalIds.ResetFont: this.app.config.FontSize = 18; this.app.MarkSettingsDirty(); break;
            default: return false;
        }
        return true;
    }

    internal void ToggleHints()
    {
        if (this.State.hintsActive) { this.CloseHints(); return; }
        if (this.app.layout.Active?.Active?.Session is not { } session) return;
        var hints = TerminalHints.Scan(session.Buffer, this.app.config.HintRules, this.app.config.HintAlphabet);
        if (hints.Count == 0) return;
        this.State.hintsActive = true;
        this.State.activeHints = hints;
        this.State.hintInput = string.Empty;
        this.app.Invalidate();
    }

    internal void CloseHints()
    {
        this.State.hintsActive = false;
        this.State.activeHints = [];
        this.State.hintInput = string.Empty;
        this.app.Invalidate();
    }

    private void HandleHintChar(char value, bool forceCopy)
    {
        if (!this.State.hintsActive) return;
        var ch = char.ToLowerInvariant(value);
        var next = this.State.hintInput + ch;
        var exact = default(TerminalHint?);
        var prefixCount = 0;
        foreach (var hint in this.State.activeHints)
        {
            if (hint.Label.Equals(next, StringComparison.OrdinalIgnoreCase)) exact = hint;
            if (hint.Label.StartsWith(next, StringComparison.OrdinalIgnoreCase)) prefixCount++;
        }
        if (exact is { } matched && prefixCount == 1)
        {
            var workingDir = this.app.layout.Active?.Active?.Session?.WorkingDirectory;
            this.CloseHints();
            if (forceCopy || string.Equals(matched.Action, "copy", StringComparison.OrdinalIgnoreCase))
                TerminalClipboard.Write(this.app.keyboard, matched.Target);
            else
                this.app.inputController.Mouse.OpenTarget(matched.Target, workingDir);
            return;
        }
        if (prefixCount == 0)
        {
            this.CloseHints();
            return;
        }
        this.State.hintInput = next;
        this.app.Invalidate();
    }
}
