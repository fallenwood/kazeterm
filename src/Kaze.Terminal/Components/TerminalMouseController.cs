namespace Kaze.Terminal;

using System.Diagnostics;
using System.Numerics;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using SkiaSharp;

internal sealed class TerminalMouseController(Application app) : TerminalApplicationPart(app)
{
    private IMouse? pointer;
    private IKeyboard? modifierKeyboard;
    private bool pointerHidden;
    internal Action<Uri> OpenLink { get; set; } = uri => { using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); };

    internal void MouseDown(IMouse mouse, MouseButton button)
    {
        this.pointer = mouse;
        this.ShowPointer();
        var point = this.app.LayoutPosition(mouse.Position.X, mouse.Position.Y);
        if (button == MouseButton.Left && !this.State.mousePressed)
        {
            this.State.mousePressed = true;
            this.State.mousePressOrigin = point;
            this.app.Invalidate();
        }
        if (button == MouseButton.Left && this.HandleWindowResize(point)) return;
        if (this.State.overlay is not null)
        {
            if (button == MouseButton.Left && this.State.settingsRects.Any(value => value.Label == TerminalIds.CloseWindow && value.Rect.Contains(point)))
            {
                this.app.Close();
                return;
            }
            this.HandleOverlayClick(point, button);
            return;
        }
        if (button == MouseButton.Right)
        {
            if (!this.State.settingsVisible && !this.ShiftPressed() && this.ApplicationPaneMouse(point, button)) return;
            this.HandleRightClick(point);
            return;
        }
        if (button == MouseButton.Middle)
        {
            if (!this.State.settingsVisible)
            {
                if (!this.ShiftPressed() && this.ApplicationPaneMouse(point, button)) return;
                this.app.sessions.PastePrimary();
            }
            return;
        }
        if (button != MouseButton.Left) return;
        if (this.HandleMenuClick(point)) return;
        if (this.State.settingsVisible)
        {
            if (this.HandleSidebarDrag(mouse, point)) return;
            this.HandleSettingsClick(point);
            return;
        }
        if (this.HandleSidebarDrag(mouse, point) || this.HandleChromeClick(point) || this.HandleSearchClick(point) || this.HandleTabClick(point) || this.HandleWindowDrag(point) || this.HandleScrollbarClick(point)) return;
        this.HandlePaneClick(mouse, point);
    }

    internal void Typing()
    {
        if (!this.app.config.HideMouseWhenTyping || this.State.settingsVisible || this.State.overlay is not null || this.State.menu is not null || this.State.searchFocused) return;
        if (this.pointerHidden || this.pointer?.Cursor is not { } cursor || !cursor.IsSupported(CursorMode.Hidden)) return;
        this.pointerHidden = true;
        this.RefreshCursor();
    }

    private void ShowPointer()
    {
        if (!this.pointerHidden) return;
        this.pointerHidden = false;
        this.RefreshCursor();
    }

    internal void RefreshCursor()
    {
        if (this.pointer is { } mouse) this.UpdateCursor(mouse, this.State.hover);
    }

    private bool ShiftPressed() => (this.app.keyboard ?? this.modifierKeyboard) is { } keyboard && (keyboard.IsKeyPressed(Key.ShiftLeft) || keyboard.IsKeyPressed(Key.ShiftRight));

    private bool AltPressed() => (this.app.keyboard ?? this.modifierKeyboard) is { } keyboard && (keyboard.IsKeyPressed(Key.AltLeft) || keyboard.IsKeyPressed(Key.AltRight));

    private static bool ControlPressed(IKeyboard keyboard) => keyboard.IsKeyPressed(Key.ControlLeft) || keyboard.IsKeyPressed(Key.ControlRight);

    internal bool ControlPressed() => this.app.keyboard is { } keyboard && ControlPressed(keyboard) || this.modifierKeyboard is { } modifier && ControlPressed(modifier);

    internal void ControlChanged(IKeyboard keyboard)
    {
        this.modifierKeyboard = keyboard;
        this.app.Invalidate();
        if (this.pointer is { } mouse) this.UpdateCursor(mouse, this.State.hover);
    }

    internal (int Column, int Row)? HyperlinkHover(TerminalPane pane, SKRect rect, SKPoint? hover = null)
    {
        var point = hover ?? this.State.hover;
        if (!this.ControlPressed() || this.State.settingsVisible || this.State.overlay is not null || this.State.menu is not null || this.State.searchVisible && this.State.searchCard.Contains(point) || !rect.Contains(point) || pane.Session is not { } session) return null;
        return this.app.sessions.View(pane).CellAt(point.X, point.Y, rect.Left, rect.Top, session.Buffer);
    }

    private bool HyperlinkHovered(SKPoint point)
    {
        var pane = this.State.paneRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (pane.Pane?.Session is not { } session) return false;
        var content = TerminalScrollBarGeometry.Content(pane.Rect, this.app.config.ShowMinimap);
        return this.HyperlinkHover(pane.Pane, content, point) is { } position && this.app.sessions.View(pane.Pane).HyperlinkAt(session.Buffer, position) is not null;
    }

    private int MouseModifiers()
    {
        if ((this.app.keyboard ?? this.modifierKeyboard) is not { } keyboard) return 0;
        return (this.ShiftPressed() ? 4 : 0) +
            (keyboard.IsKeyPressed(Key.AltLeft) || keyboard.IsKeyPressed(Key.AltRight) ? 8 : 0) +
            (ControlPressed(keyboard) ? 16 : 0);
    }

    private static int MouseButtonCode(MouseButton button) => button == MouseButton.Middle ? 1 : button == MouseButton.Right ? 2 : 0;

    private bool ApplicationPaneMouse(SKPoint point, MouseButton button)
    {
        var pane = this.State.paneRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (pane.Pane?.Session is not { } session || !session.Buffer.ApplicationMouse) return false;
        if (this.State.scrollbars.Any(value => ReferenceEquals(value.Pane, pane.Pane) && value.Geometry.Contains(point))) return false;
        this.State.dragPane = pane.Pane;
        this.State.selectionDragPosition = null;
        this.State.applicationMouseButton = button;
        this.ReportPaneMouse(pane.Pane, pane.Rect, point, MouseButtonCode(button) | this.MouseModifiers());
        return true;
    }

    private void ReportPaneMouse(TerminalPane pane, SKRect rect, SKPoint point, int button, bool release = false, bool motion = false)
    {
        if (pane.Session is not { } session || rect.Width <= 0) return;
        var view = this.app.sessions.View(pane);
        var position = view.CellAt(point.X, point.Y, rect.Left, rect.Top, session.Buffer);
        if (motion)
        {
            if (this.State.applicationMousePosition is { } previous && ReferenceEquals(previous.Pane, pane) && previous.Column == position.Column && previous.Row == position.Row) return;
            this.State.applicationMousePosition = (pane, position.Column, position.Row);
        }
        session.Mouse(position.Column, position.Row, button, release);
    }

    private bool HandleScrollbarClick(SKPoint point)
    {
        var hit = this.State.scrollbars.FirstOrDefault(value => value.Geometry.Contains(point));
        if (hit.Pane?.Session is not { } session) return false;
        if (this.app.layout.Active is { } active) this.app.layout.Focus(active, hit.Pane);
        this.State.searchFocused = false;
        this.State.dragPane = null;
        this.State.scrollPane = hit.Pane;
        this.State.scrollDrag = hit.Geometry.Begin(session.Buffer, point.Y);
        this.app.Invalidate();
        return true;
    }

    internal void MouseDoubleClick(IMouse mouse, MouseButton button, Vector2 position)
    {
        if (button != MouseButton.Left) return;
        if (this.State.overlay is not null)
        {
            var overlayPoint = this.app.LayoutPosition(position.X, position.Y);
            if (this.State.overlayRects.Any(value => value.Label == TerminalIds.Input && value.Rect.Contains(overlayPoint))) this.app.ui.Overlay.CaretAt(overlayPoint, word: true);
            return;
        }
        var point = this.app.LayoutPosition(position.X, position.Y);
        if (this.State.settingsVisible && this.State.settingsInputDragging) { this.app.ui.Settings.CaretAt(point, word: true); return; }
        if (this.State.settingsVisible && this.State.settingsFieldRects.Any(value => value.Key == this.State.settingField && value.Value.Contains(point))) { this.app.ui.Settings.CaretAt(point, word: true); return; }
        if (!this.IsTitleBar(point) || this.State.menu is not null && this.State.menuRect.Contains(point)) return;
        this.State.windowDragging = false;
        this.app.ToggleMaximize();
    }

    private void HandleOverlayClick(SKPoint point, MouseButton button)
    {
        if (this.State.overlay == TerminalIds.CloseWindow && button != MouseButton.Left) return;
        if (this.State.overlay == TerminalIds.CommandPalette && button == MouseButton.Left)
        {
            var hit = this.State.paletteRects.FirstOrDefault(value => value.Rect.Contains(point));
            if (hit.Action is not null)
            {
                this.app.ui.Overlay.Cancel();
                this.app.inputController.Keyboard.ExecuteAction(hit.Action);
                this.app.Invalidate();
                return;
            }
            if (!this.State.overlayRects.Any(value => value.Rect.Contains(point)))
            {
                this.app.ui.Overlay.Cancel();
                this.app.Invalidate();
                return;
            }
        }
        var action = this.State.overlayRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (action.Label == TerminalIds.Cancel) this.app.ui.Overlay.Cancel();
        if (action.Label == TerminalIds.Apply) this.app.ui.Overlay.Apply();
        if (action.Label == TerminalIds.Input && button == MouseButton.Left)
        {
            this.State.overlayInputDragging = true;
            this.app.ui.Overlay.CaretAt(point);
        }
        this.app.Invalidate();
    }

    private void HandleRightClick(SKPoint point)
    {
        if (this.State.settingsVisible && this.State.settingsPage == TerminalSettingsPage.Keybindings)
        {
            var binding = this.State.settingsRects.FirstOrDefault(value => value.Rect.Contains(point));
            if (binding.Label?.StartsWith(TerminalIds.KeyPrefix, StringComparison.Ordinal) == true) { this.app.config.KeyBindings[binding.Label[TerminalIds.KeyPrefix.Length..]] = ""; this.app.ui.Settings.SaveSettings(); return; }
        }
        if (this.State.settingsVisible && point.Y < TerminalChrome.TitleHeight) return;
        if (this.State.newHit.Contains(point) || this.State.dropdownHit.Contains(point)) { this.ShowProfilesMenu(); return; }
        if (this.app.layout.Active?.Active is null) return;
        var group = this.State.tabGroupRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (group.Group is not null)
        {
            this.State.contextTab = null;
            this.State.contextGroup = group.Group;
            this.app.ui.Menu.ShowMenu("group", point, false);
            return;
        }
        var targetTab = this.State.tabRects.FirstOrDefault(item => item.Rect.Contains(point));
        this.State.contextTab = targetTab.Tab;
        this.State.contextGroup = targetTab.Tab?.Group;
        if (targetTab.Tab is not null) this.app.layout.Activate(this.app.layout.Tabs.ToList().IndexOf(targetTab.Tab));
        this.app.ui.Menu.ShowMenu(targetTab.Tab is not null ? "tab" : "pane", point, false);
    }

    private bool HandleMenuClick(SKPoint point)
    {
        if (this.State.menu is null) return false;
        var item = this.State.menuRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (item.Label is not null) { this.app.ui.Menu.ExecuteMenu(item.Label); if (item.Label != TerminalIds.SetGroup) this.State.menu = null; this.app.Invalidate(); return true; }
        if (this.State.menuSeparators.Any(rect => rect.Contains(point))) return true;
        this.State.menu = null; this.State.contextTab = null; this.State.contextGroup = null;
        return false;
    }

    private void HandleSettingsClick(SKPoint point)
    {
        if (this.HandleTitleDrag(point)) return;
        if (this.State.settingsDropdown is { } dropdown)
        {
            var option = this.State.settingsDropdownRects.FirstOrDefault(value => value.Rect.Contains(point));
            if (option.Value is not null) { this.app.ui.Settings.SelectDropdownOption(dropdown, option.Value); return; }
            if (this.State.settingsFieldRects.TryGetValue(dropdown, out var field) && field.Contains(point)) { this.app.ui.Settings.ToggleDropdown(dropdown); return; }
            this.app.ui.Settings.CloseDropdown();
        }
        var environment = this.State.settingsEnvironmentRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (environment.Label is not null)
        {
            this.app.ui.Settings.EnvironmentAction(environment.Label);
            if (!environment.Label.EndsWith(":remove", StringComparison.Ordinal)) { this.State.settingsInputDragging = true; this.app.ui.Settings.CaretAt(point); }
            return;
        }
        if (this.State.settingsRects.Any(value => value.Label == TerminalIds.AddEnvironment && value.Rect.Contains(point)))
        {
            this.app.ui.Settings.EnvironmentAction(TerminalIds.AddEnvironment);
            return;
        }
        if (this.State.fontDropdownOpen && this.State.fontOptionRects.FirstOrDefault(value => value.Rect.Contains(point)).Label is { } font)
        {
            this.app.ui.Font.SelectFont(font);
            return;
        }
        if (this.State.fontArrowHit.Contains(point))
        {
            var label = this.State.fontFieldLabel ?? TerminalIds.FontFamily;
            if (this.State.settingField != label) this.app.ui.Font.FocusFont(label);
            else if (this.State.fontDropdownOpen) this.State.fontDropdownOpen = false;
            else this.app.ui.Font.RefreshFonts();
            this.app.Invalidate();
            return;
        }
        var setting = this.State.settingsRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (setting.Label is not null)
        {
            if (setting.Label is TerminalIds.Close or TerminalIds.Back)
            {
                this.app.ui.Settings.Setting(setting.Label);
                return;
            }
            if (TerminalSettingsComponent.IsDropdown(setting.Label)) { this.app.ui.Settings.ToggleDropdown(setting.Label); return; }
            if (TerminalSettingsComponent.IsFontField(setting.Label))
            {
                this.HandleFontFieldClick(point, setting.Label);
                return;
            }
            if (this.State.settingField is not null && this.State.settingField != setting.Label && !this.app.ui.Settings.FinishField()) return;
            if (this.ChromeAction(setting.Label)) return;
            if (setting.Label != TerminalIds.SettingsSearch && setting.Label != TerminalIds.ClearSearch) this.State.settingsSearch = false;
            this.app.ui.Settings.Setting(setting.Label);
            if (this.State.settingsFieldRects.TryGetValue(setting.Label, out var field) && field.Contains(point) && this.app.ui.Settings.Input() is not null)
            {
                this.State.settingsInputDragging = true;
                this.app.ui.Settings.CaretAt(point);
            }
        }
        else
        {
            this.app.ui.Settings.FinishField();
            this.State.settingsSearch = false;
        }
        this.app.Invalidate();
    }

    private void HandleFontFieldClick(SKPoint point, string label)
    {
        if (this.State.settingField != label)
        {
            if (!this.app.ui.Settings.FinishField()) return;
            this.app.ui.Settings.Setting(label);
        }
        else if (this.State.fontFieldHit.Contains(point))
        {
            this.State.fontText.SetCaretAt(point.X - this.State.fontFieldHit.Left - 7, value => this.State.font.MeasureText(value), this.State.fontFieldHit.Width - 40);
            if (!this.State.fontDropdownOpen) this.app.ui.Font.RefreshFonts();
        }
        this.app.Invalidate();
    }

    private bool HandleChromeClick(SKPoint point)
    {
        var chrome = this.State.settingsRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (chrome.Label is not null && this.ChromeAction(chrome.Label)) return true;
        if (this.State.newHit.Contains(point)) { this.app.sessions.NewTab(); return true; }
        if (this.State.dropdownHit.Contains(point)) { this.ShowProfilesMenu(); return true; }
        return false;
    }

    private void ShowProfilesMenu() => this.app.ui.Menu.ShowMenu("profiles", new SKPoint(this.State.newHit.Left, TerminalChrome.TitleHeight - 2));

    private bool HandleSearchClick(SKPoint point)
    {
        if (!this.State.searchVisible) return false;
        if (this.State.searchRects.FirstOrDefault(value => value.Rect.Contains(point)).Label is { } searchAction)
        {
            if (searchAction == TerminalIds.Close) this.app.ui.Search.ToggleSearch();
            else if (this.app.layout.Active?.Active is { } searchPane && searchPane.Session is { } searchSession)
            {
                if (searchAction is TerminalIds.Previous or TerminalIds.Next) { this.app.ui.Search.SearchNext(searchAction == TerminalIds.Previous); return true; }
                var search = this.app.sessions.Search(searchPane);
                if (searchAction == TerminalIds.Case) search.MatchCase = !search.MatchCase;
                if (searchAction == TerminalIds.Word) search.WholeWord = !search.WholeWord;
                if (searchAction == TerminalIds.Regex) search.RegexMode = !search.RegexMode;
                search.Reset(); search.Find(searchSession.Buffer); if (search.Matches.Count > 0) search.Next(); this.app.sessions.View(searchPane).SetMatches(search.Matches, search.Selected); this.app.Invalidate();
            }
            return true;
        }
        if (this.State.inputHit.Contains(point)) { this.State.searchFocused = true; this.app.Invalidate(); return true; }
        if (this.State.searchCard.Contains(point)) { this.State.searchDragging = true; this.State.searchDragOrigin = new SKPoint(point.X - this.State.searchPosition.X, point.Y - this.State.searchPosition.Y); return true; }
        return false;
    }

    private bool HandleTabClick(SKPoint point)
    {
        var groupHeader = this.State.tabGroupRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (groupHeader.Group is not null)
        {
            var first = this.app.layout.Tabs.FirstOrDefault(value => string.Equals(value.Group, groupHeader.Group, StringComparison.OrdinalIgnoreCase));
            if (first is not null && !string.Equals(this.app.layout.Active?.Group, groupHeader.Group, StringComparison.OrdinalIgnoreCase))
            {
                this.app.layout.Activate(this.app.layout.Tabs.ToList().IndexOf(first));
            }
            return true;
        }
        var tab = this.State.tabRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (tab.Tab is not null)
        {
            if (this.State.tabCloseRects.Any(value => value.Tab == tab.Tab && value.Rect.Contains(point)))
            {
                if (this.app.manager.Drag is { } drag && drag.Tab == tab.Tab) this.ClearTabDrag(drag);
                this.app.sessions.CloseTab(tab.Tab);
                return true;
            }
            this.app.layout.Activate(this.app.layout.Tabs.ToList().IndexOf(tab.Tab));
            this.State.dragTab = tab.Tab;
            var screen = this.app.ScreenPosition(point.X, point.Y);
            this.app.manager.Drag = new(this.app, tab.Tab, new SKPoint(screen.X, screen.Y));
            return true;
        }
        return false;
    }

    private bool HandleSidebarDrag(IMouse mouse, SKPoint point)
    {
        var divider = this.State.settingsVisible ? this.State.settingsSidebarDivider : this.State.sidebarDivider;
        if (point.Y < TerminalChrome.TitleHeight || divider.Width <= 0 || !divider.Contains(point)) return false;
        if (this.State.settingsVisible) this.State.settingsSidebarDragging = true;
        else this.State.sidebarDragging = true;
        this.State.sidebarDragOrigin = point.X - divider.MidX;
        this.UpdateCursor(mouse, point);
        this.app.Invalidate();
        return true;
    }

    private bool HandleWindowDrag(SKPoint point)
    {
        if (this.HandleTitleDrag(point)) return true;
        var divider = this.State.dividerRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (divider.Pane is not null) { this.State.dividerDrag = divider.Pane; return true; }
        return false;
    }

    private bool HandleWindowResize(SKPoint point)
    {
        if (this.State.overlay is null && this.State.menu is null && !this.State.settingsVisible
            && this.State.scrollbars.Any(value => value.Geometry.Contains(point) && (value.Geometry.Track.Bottom < this.app.LayoutHeight - 3 || point.Y < this.app.LayoutHeight - 3))) return false;
        var edge = this.WindowResizeHit(point);
        if (edge == NativeWindowChrome.ResizeEdge.None) return false;
        var handle = OperatingSystem.IsWindows() ? this.app.WindowHandle : 0;
        if (handle != 0)
        {
            NativeWindowChrome.BeginResize(handle, (nint)edge);
            return true;
        }

        if (OperatingSystem.IsLinux() && WaylandWindowMove.IsWayland(this.app.window.Native?.Glfw ?? 0))
        {
            this.State.windowResize = edge;
            return true;
        }
        var screen = this.app.ScreenPosition(point.X, point.Y);
        var window = this.app.window;
        this.State.windowResize = edge;
        this.State.windowResizeOrigin = new SKPoint(screen.X, screen.Y);
        this.State.windowResizeBounds = (window.Position.X, window.Position.Y, window.Size.X, window.Size.Y);
        return true;
    }

    private NativeWindowChrome.ResizeEdge WindowResizeHit(SKPoint point)
    {
        var window = this.app.window;
        return NativeWindowChrome.HitResize(point.X, point.Y, 0, 0, this.app.LayoutWidth, this.app.LayoutHeight, window.IsInitialized && window.WindowState == WindowState.Maximized);
    }

    internal static (int X, int Y, int Width, int Height) WindowResizeBounds((int X, int Y, int Width, int Height) bounds, NativeWindowChrome.ResizeEdge edge, int dx, int dy, int minimumWidth = TerminalConfiguration.MinimumWindowWidth, int minimumHeight = TerminalConfiguration.MinimumWindowHeight)
    {
        var (x, y, width, height) = bounds;
        if (edge is NativeWindowChrome.ResizeEdge.Left or NativeWindowChrome.ResizeEdge.TopLeft or NativeWindowChrome.ResizeEdge.BottomLeft)
        {
            width = Math.Max(minimumWidth, bounds.Width - dx);
            x += bounds.Width - width;
        }
        else if (edge is NativeWindowChrome.ResizeEdge.Right or NativeWindowChrome.ResizeEdge.TopRight or NativeWindowChrome.ResizeEdge.BottomRight)
            width = Math.Max(minimumWidth, bounds.Width + dx);
        if (edge is NativeWindowChrome.ResizeEdge.Top or NativeWindowChrome.ResizeEdge.TopLeft or NativeWindowChrome.ResizeEdge.TopRight)
        {
            height = Math.Max(minimumHeight, bounds.Height - dy);
            y += bounds.Height - height;
        }
        else if (edge is NativeWindowChrome.ResizeEdge.Bottom or NativeWindowChrome.ResizeEdge.BottomLeft or NativeWindowChrome.ResizeEdge.BottomRight)
            height = Math.Max(minimumHeight, bounds.Height + dy);
        return (x, y, width, height);
    }

    private bool HandleTitleDrag(SKPoint point)
    {
        if (!this.IsTitleBar(point)) return false;
        if (OperatingSystem.IsWindows() && this.app.WindowHandle is var handle && handle != 0) NativeWindowChrome.BeginMove(handle);
        else
        {
            this.State.windowDragging = true;
            this.State.windowDragOrigin = point;
        }
        return true;
    }

    private bool IsTitleBar(SKPoint point)
    {
        if (!this.State.titleDrag.Contains(point)) return false;
        if (this.State.settingsRects.Any(value => value.Rect.Contains(point) && value.Label is TerminalIds.Minimize or TerminalIds.Maximize or TerminalIds.CloseWindow or TerminalIds.ToggleTabBar or TerminalIds.NewTab or TerminalIds.Profiles)) return false;
        if (this.State.newHit.Contains(point) || this.State.dropdownHit.Contains(point)) return false;
        return this.State.settingsVisible || (!this.State.tabRects.Any(value => value.Rect.Contains(point)) && !this.State.tabGroupRects.Any(value => value.Rect.Contains(point)));
    }

    private void HandlePaneClick(IMouse mouse, SKPoint point)
    {
        var pane = this.State.paneRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (pane.Pane?.Session is not { } session || this.app.layout.Active is not { } active) return;
        this.app.layout.Focus(active, pane.Pane);
        this.State.searchFocused = false;
        if (this.State.hintsActive) this.app.inputController.Keyboard.CloseHints();
        var view = this.app.sessions.View(pane.Pane);
        var position = view.CellAt(point.X, point.Y, pane.Rect.Left, pane.Rect.Top, session.Buffer);
        if (this.ControlPressed() && view.HyperlinkAt(session.Buffer, position) is { } link)
        {
            this.State.lastClick = 0;
            this.State.clickCount = 0;
            this.OpenTarget(link, session.WorkingDirectory);
            return;
        }
        if (session.Buffer.ApplicationMouse && !this.ShiftPressed()) { this.ApplicationPaneMouse(point, MouseButton.Left); return; }
        this.State.selectionDragPosition = position;
        var now = Environment.TickCount64;
        var sameSpot = now - this.State.lastClick < 500 && (Math.Abs(point.X - this.State.lastPoint.X) + Math.Abs(point.Y - this.State.lastPoint.Y)) < 8;
        if (!this.ShiftPressed() && !sameSpot && !this.AltPressed()
            && session.TryClickPromptCursor(position.Column, position.Row))
        {
            view.ClearSelection();
            this.State.lastClick = now;
            this.State.lastPoint = point;
            this.State.clickCount = 1;
            this.State.dragPane = pane.Pane;
            this.app.Invalidate();
            return;
        }
        this.State.clickCount = sameSpot ? Math.Min(3, Math.Max(1, this.State.clickCount) + 1) : 1;
        if (this.State.clickCount == 3)
        {
            view.LineAt(session.Buffer, position.Row);
            if (this.app.config.CopyOnSelect) this.app.sessions.Copy(pane.Pane);
            this.app.sessions.SyncPrimarySelection(pane.Pane);
        }
        else if (this.State.clickCount == 2)
        {
            view.WordAt(session.Buffer, position);
            if (this.app.config.CopyOnSelect) this.app.sessions.Copy(pane.Pane);
            this.app.sessions.SyncPrimarySelection(pane.Pane);
        }
        else
        {
            var block = this.AltPressed();
            var extend = !block && mouse.IsButtonPressed(MouseButton.Left) && this.ShiftPressed();
            view.Select(session.Buffer, position, extend, block);
        }
        this.State.lastClick = now;
        this.State.lastPoint = point;
        this.State.dragPane = pane.Pane;
        this.app.Invalidate();
    }

    internal void OpenTarget(string target, string? workingDirectory = null)
    {
        try
        {
            if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto" or "file")
            {
                this.OpenLink(uri);
                return;
            }
            if (TerminalHints.TryParseFileLocation(target, out var filePath, out var line, out var column))
            {
                var resolved = filePath;
                if (resolved.StartsWith("~/", StringComparison.Ordinal))
                    resolved = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), resolved[2..]);
                else if (!Path.IsPathRooted(resolved) && !string.IsNullOrEmpty(workingDirectory))
                    resolved = Path.GetFullPath(Path.Combine(workingDirectory, resolved));
                var fileUri = new UriBuilder(Uri.UriSchemeFile, string.Empty)
                {
                    Path = resolved.Replace('\\', '/'),
                    Fragment = line is { } l ? (column is { } c ? $"L{l}:{c}" : $"L{l}") : string.Empty
                }.Uri;
                this.OpenLink(fileUri);
                return;
            }
            if (Uri.TryCreate(target, UriKind.Absolute, out var fallbackUri)) this.OpenLink(fallbackUri);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or UriFormatException or ArgumentException)
        {
            this.State.error = exception.Message;
            this.app.Invalidate();
        }
    }

    internal void MouseMove(IMouse mouse, Vector2 position)
    {
        this.pointer = mouse;
        var point = this.app.LayoutPosition(position.X, position.Y);
        var moved = point != this.State.hover;
        if (moved) this.ShowPointer();
        if (this.State.mousePressed && !mouse.IsButtonPressed(MouseButton.Left))
        {
            this.State.mousePressed = false;
            this.State.overlayInputDragging = false;
            this.State.settingsInputDragging = false;
            this.State.scrollPane = null;
            this.State.scrollDrag = null;
            this.app.Invalidate();
        }
        if (moved)
        {
            var redraw = this.HoverChanged(this.State.hover, point);
            this.State.hover = point;
            this.State.menuSelection = -1;
            this.State.settingsDropdownKeyboard = false;
            if (redraw) this.app.Invalidate();
        }
        this.UpdateCursor(mouse, point);
        if (this.State.overlay is not null)
        {
            if (this.State.overlayInputDragging && mouse.IsButtonPressed(MouseButton.Left)) this.app.ui.Overlay.CaretAt(point, true);
            else this.State.overlayInputDragging = false;
            return;
        }
        if (this.State.settingsVisible && this.State.settingsInputDragging)
        {
            if (mouse.IsButtonPressed(MouseButton.Left)) this.app.ui.Settings.CaretAt(point, true);
            else this.State.settingsInputDragging = false;
            return;
        }
        if (this.app.manager.Drag is { } drag)
        {
            if (mouse.IsButtonPressed(MouseButton.Left)) this.UpdateTabDrag(drag, point);
            else if (drag.Source == this.app) this.ClearTabDrag(drag);
            return;
        }
        if (this.State.scrollPane is not null)
        {
            if (this.State.scrollDrag is { } scroll) scroll.Move(point.Y);
            this.app.Invalidate();
            return;
        }
        if (this.State.windowResize != NativeWindowChrome.ResizeEdge.None)
        {
            if (!mouse.IsButtonPressed(MouseButton.Left)) { this.State.windowResize = NativeWindowChrome.ResizeEdge.None; this.UpdateCursor(mouse, point); }
            else if (OperatingSystem.IsLinux() && WaylandWindowMove.IsWayland(this.app.window.Native?.Glfw ?? 0))
            {
                if (WaylandWindowMove.BeginResize(this.app.window.Native?.Glfw ?? 0, this.State.windowResize))
                    this.State.windowResize = NativeWindowChrome.ResizeEdge.None;
            }
            else
            {
                var screen = this.app.ScreenPosition(point.X, point.Y);
                var (minimumWidth, minimumHeight) = this.app.MinimumSize;
                var bounds = WindowResizeBounds(this.State.windowResizeBounds, this.State.windowResize, screen.X - (int)this.State.windowResizeOrigin.X, screen.Y - (int)this.State.windowResizeOrigin.Y, minimumWidth, minimumHeight);
                var window = this.app.window;
                if (window.Position.X != bounds.X || window.Position.Y != bounds.Y) window.Position = new Vector2D<int>(bounds.X, bounds.Y);
                if (window.Size.X != bounds.Width || window.Size.Y != bounds.Height) window.Size = new Vector2D<int>(bounds.Width, bounds.Height);
            }
            return;
        }
        if (this.State.windowDragging)
        {
            if (!mouse.IsButtonPressed(MouseButton.Left)) this.State.windowDragging = false;
            else if (OperatingSystem.IsLinux() && WaylandWindowMove.BeginMove(this.app.window.Native?.Glfw ?? 0))
                this.State.windowDragging = false;
            else
            {
                if (OperatingSystem.IsLinux() && WaylandWindowMove.IsWayland(this.app.window.Native?.Glfw ?? 0)) return;
                var window = this.app.window.Position;
                this.app.window.Position = new Vector2D<int>(window.X + TerminalDisplayScale.Pixels(point.X - this.State.windowDragOrigin.X, this.app.LayoutScale), window.Y + TerminalDisplayScale.Pixels(point.Y - this.State.windowDragOrigin.Y, this.app.LayoutScale));
            }
            return;
        }
        if (this.State.sidebarDragging || this.State.settingsSidebarDragging)
        {
            if (!mouse.IsButtonPressed(MouseButton.Left) || this.State.settingsSidebarDragging && !this.State.settingsVisible || this.State.sidebarDragging && this.State.settingsVisible)
            {
                this.State.sidebarDragging = this.State.settingsSidebarDragging = false;
                this.UpdateCursor(mouse, point);
            }
            else if (this.State.settingsSidebarDragging)
            {
                var width = TerminalChrome.SettingsSidebarWidth(this.app.LayoutWidth, point.X - this.State.sidebarDragOrigin);
                this.State.settingsSidebarPreferredWidth = width;
                this.State.settingsSidebarWidth = width;
                this.app.Invalidate();
            }
            else
            {
                this.State.customTabBarWidth = true;
                this.State.tabBarWidth = (int)TerminalChrome.ClampTabSidebarWidth(point.X - this.State.sidebarDragOrigin, this.app.LayoutWidth);
                this.app.Invalidate();
            }
            return;
        }
        if (this.State.searchDragging) { this.State.searchPosition = new SKPoint(point.X - this.State.searchDragOrigin.X, point.Y - this.State.searchDragOrigin.Y); this.app.Invalidate(); return; }
        if (this.State.dividerDrag is { } divider)
        {
            var rect = this.State.paneRects.FirstOrDefault(value => value.Pane == divider.First || value.Pane == divider.Second);
            var bounds = this.State.paneRects.Where(value => divider.Panes().Contains(value.Pane)).ToArray();
            if (bounds.Length > 0)
            {
                var left = bounds.Min(value => value.Rect.Left);
                var top = bounds.Min(value => value.Rect.Top);
                var right = bounds.Max(value => value.Rect.Right);
                var bottom = bounds.Max(value => value.Rect.Bottom);
                this.app.layout.SetRatio(divider, divider.Vertical ? (point.X - left) / (right - left) : (point.Y - top) / (bottom - top));
            }
            return;
        }
        if (this.State.applicationMouseButton is { } button && this.State.dragPane is { } pressedPane)
        {
            if (!mouse.IsButtonPressed(button))
            {
                var rect = this.State.paneRects.FirstOrDefault(value => ReferenceEquals(value.Pane, pressedPane)).Rect;
                this.ReportPaneMouse(pressedPane, rect, point, MouseButtonCode(button) | this.MouseModifiers(), true);
                this.State.applicationMouseButton = null;
                this.State.applicationMousePosition = null;
                this.State.dragPane = null;
            }
            else if (pressedPane.Session?.Buffer.MouseTracking is 1002 or 1003)
            {
                var rect = this.State.paneRects.FirstOrDefault(value => ReferenceEquals(value.Pane, pressedPane)).Rect;
                this.ReportPaneMouse(pressedPane, rect, point, 32 | MouseButtonCode(button) | this.MouseModifiers(), motion: true);
            }
            return;
        }
        if (this.State.dragPane?.Session is { } session)
        {
            var pane = this.State.paneRects.FirstOrDefault(value => ReferenceEquals(value.Pane, this.State.dragPane));
            if (pane.Rect.Width > 0)
            {
                var view = this.app.sessions.View(this.State.dragPane);
                var cell = view.CellAt(point.X, point.Y, pane.Rect.Left, pane.Rect.Top, session.Buffer);
                if (this.State.selectionDragPosition != cell)
                {
                    this.State.selectionDragPosition = cell;
                    if (this.State.clickCount >= 2 && view.SelectionContains(session.Buffer, cell)) return;
                    view.Select(session.Buffer, cell, extend: true, block: this.AltPressed());
                    this.app.Invalidate();
                }
            }
        }
        if (!this.State.settingsVisible && !this.ShiftPressed() && this.State.menu is null && this.State.dragPane is null)
        {
            var pane = this.State.paneRects.FirstOrDefault(value => value.Rect.Contains(point));
            if (pane.Pane?.Session?.Buffer.MouseTracking == 1003 && !this.State.scrollbars.Any(value => ReferenceEquals(value.Pane, pane.Pane) && value.Geometry.Contains(point)))
            {
                this.ReportPaneMouse(pane.Pane, pane.Rect, point, 35 | this.MouseModifiers(), motion: true);
            }
            else this.State.applicationMousePosition = null;
        }
        if (moved && this.app.config.FocusOnHover && !this.State.settingsVisible && this.State.menu is null && this.State.dragPane is null && this.app.layout.Active is { } active)
        {
            var pane = this.State.paneRects.FirstOrDefault(value => value.Rect.Contains(point));
            if (pane.Pane is not null && !ReferenceEquals(pane.Pane, active.Active)) this.app.layout.Focus(active, pane.Pane);
        }
    }

    private bool HoverChanged(SKPoint previous, SKPoint next)
    {
        if (this.State.settingsVisible || this.State.overlay is not null || this.State.menu is not null ||
            this.State.searchVisible && (this.State.searchCard.Contains(previous) || this.State.searchCard.Contains(next))) return true;
        if (this.State.scrollbars.Any(value => value.Geometry.Contains(previous) != value.Geometry.Contains(next)) ||
            this.State.dividerRects.Any(value => value.Rect.Contains(previous) != value.Rect.Contains(next)) ||
            this.State.sidebarDivider.Contains(previous) != this.State.sidebarDivider.Contains(next)) return true;
        var pane = this.State.paneRects.FirstOrDefault(value => value.Rect.Contains(previous));
        if (pane.Pane is null || !ReferenceEquals(pane.Pane, this.State.paneRects.FirstOrDefault(value => value.Rect.Contains(next)).Pane)) return true;
        if (this.ControlPressed() && pane.Pane.Session is { } session)
        {
            var view = this.app.sessions.View(pane.Pane);
            var content = TerminalScrollBarGeometry.Content(pane.Rect, this.app.config.ShowMinimap);
            return view.CellAt(previous.X, previous.Y, content.Left, content.Top, session.Buffer) != view.CellAt(next.X, next.Y, content.Left, content.Top, session.Buffer);
        }
        return false;
    }

    private void UpdateTabDrag(TerminalTabDrag drag, SKPoint point)
    {
        var screen = this.app.ScreenPosition(point.X, point.Y);
        drag.Point = new SKPoint(screen.X, screen.Y);
        if (!drag.Started && Math.Abs(screen.X - drag.Origin.X) + Math.Abs(screen.Y - drag.Origin.Y) >= TerminalDisplayScale.Pixels(6, drag.Source.LayoutScale)) drag.Started = true;
        if (!drag.Started) return;
        var previous = drag.Target;
        var owner = this.app.manager.Applications.FirstOrDefault(value => value.HitScreen(screen.X, screen.Y));
        if (owner is null && point.X >= 0 && point.Y >= 0 && point.X < this.app.LayoutWidth && point.Y < this.app.LayoutHeight) owner = this.app;
        if (owner is null || owner == drag.Source)
        {
            var target = owner ?? drag.Source;
            var local = owner is null ? point : target.LayoutPosition(screen.X - target.window.Position.X, screen.Y - target.window.Position.Y);
            drag.Target = target;
            drag.Drop = target.HitTabBar(local.X, local.Y) ? this.TabDrop(target, drag.Tab, local) : new(TerminalTabDropKind.NewWindow);
        }
        else
        {
            drag.Target = owner;
            var local = owner.LayoutPosition(screen.X - owner.window.Position.X, screen.Y - owner.window.Position.Y);
            drag.Drop = owner.HitTabBar(local.X, local.Y) ? this.TabDrop(owner, drag.Tab, local) : default;
        }
        if (drag.Target is { } destination && drag.Drop.Kind is not TerminalTabDropKind.None and not TerminalTabDropKind.NewWindow) this.ScrollTabDrag(drag, destination, destination.LayoutPosition(screen.X - destination.window.Position.X, screen.Y - destination.window.Position.Y));
        if (previous is not null && previous != drag.Target) previous.Invalidate();
        drag.Target?.Invalidate();
        drag.Source.Invalidate();
    }

    private TerminalTabDrop TabDrop(Application target, TerminalTab tab, SKPoint point)
    {
        var state = target.State;
        var vertical = target.config.VerticalTabs;
        var headerHit = state.tabGroupRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (headerHit.Group is { } headerGroup)
        {
            var firstMember = target.layout.Tabs.FirstOrDefault(value => string.Equals(value.Group, headerGroup, StringComparison.OrdinalIgnoreCase));
            var headerPos = vertical ? (point.Y - headerHit.Rect.Top) / headerHit.Rect.Height : (point.X - headerHit.Rect.Left) / headerHit.Rect.Width;
            if (headerPos < 0.25f && firstMember is not null)
            {
                return new(TerminalTabDropKind.Before, firstMember, Ungroup: string.Equals(tab.Group, headerGroup, StringComparison.OrdinalIgnoreCase));
            }
            var member = target.layout.Tabs.LastOrDefault(value => value != tab && string.Equals(value.Group, headerGroup, StringComparison.OrdinalIgnoreCase));
            return member is null ? default : new(TerminalTabDropKind.Group, member, true);
        }
        var hit = state.tabRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (hit.Tab is not null)
        {
            if (ReferenceEquals(hit.Tab, tab)) return default;
            var rect = hit.Rect;
            var position = vertical ? (point.Y - rect.Top) / rect.Height : (point.X - rect.Left) / rect.Width;
            if (hit.Tab.Group is { } hitGroup && !string.Equals(tab.Group, hitGroup, StringComparison.OrdinalIgnoreCase))
            {
                var hitIndex = target.layout.Tabs.ToList().IndexOf(hit.Tab);
                var isLastInGroup = hitIndex + 1 >= target.layout.Tabs.Count || !string.Equals(target.layout.Tabs[hitIndex + 1].Group, hitGroup, StringComparison.OrdinalIgnoreCase);
                if (position < 0.25f) return new(TerminalTabDropKind.Group, hit.Tab, false);
                if (position > 0.75f) return isLastInGroup ? new(TerminalTabDropKind.After, hit.Tab) : new(TerminalTabDropKind.Group, hit.Tab, true);
                return new(TerminalTabDropKind.Group, hit.Tab, position >= 0.5f);
            }
            if (position < 0.25f) return new(TerminalTabDropKind.Before, hit.Tab);
            if (position > 0.75f) return new(TerminalTabDropKind.After, hit.Tab);
            return new(TerminalTabDropKind.Group, hit.Tab, position >= 0.5f);
        }
        if (this.TryGapDrop(target, tab, point, out var gapDrop)) return gapDrop;
        if (state.newHit.Contains(point) || state.dropdownHit.Contains(point) || state.tabToggleHit.Contains(point) ||
            state.settingsRects.Any(value => value.Rect.Contains(point) && value.Label is TerminalIds.Minimize or TerminalIds.Maximize or TerminalIds.CloseWindow)) return default;
        return new(TerminalTabDropKind.End);
    }

    private bool TryGapDrop(Application target, TerminalTab tab, SKPoint point, out TerminalTabDrop drop)
    {
        drop = default;
        var rects = target.State.tabRects;
        if (rects.Count == 0) return false;
        var vertical = target.config.VerticalTabs;
        for (var index = 0; index < rects.Count; index++)
        {
            var current = rects[index];
            if (current.Tab.Group is not { } group) continue;
            var header = target.State.tabGroupRects.FirstOrDefault(value => string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase)).Rect;
            var isFirstVisibleInGroup = index == 0 || !string.Equals(rects[index - 1].Tab.Group, group, StringComparison.OrdinalIgnoreCase);
            if (index + 1 < rects.Count && string.Equals(rects[index + 1].Tab.Group, group, StringComparison.OrdinalIgnoreCase))
            {
                var next = rects[index + 1];
                var inGap = vertical
                    ? point.Y >= current.Rect.Bottom && point.Y <= next.Rect.Top && point.X >= 4 && point.X <= Math.Max(current.Rect.Right, next.Rect.Right) + 2
                    : point.X >= current.Rect.Right && point.X <= next.Rect.Left && point.Y >= 3 && point.Y <= 39;
                if (inGap)
                {
                    if (ReferenceEquals(current.Tab, tab) || ReferenceEquals(next.Tab, tab)) return true;
                    drop = new(TerminalTabDropKind.Group, current.Tab, true);
                    return true;
                }
            }
            if (!vertical)
            {
                if (header.Width > 0 && isFirstVisibleInGroup &&
                    point.X >= header.Left - 6 && point.X < header.Left + header.Width * 0.25f && point.Y >= 3 && point.Y <= 39)
                {
                    var firstMember = target.layout.Tabs.FirstOrDefault(value => string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase));
                    if (firstMember is null) return true;
                    drop = new(TerminalTabDropKind.Before, firstMember, Ungroup: string.Equals(tab.Group, group, StringComparison.OrdinalIgnoreCase));
                    return true;
                }
                if (header.Width > 0 && point.X >= header.Left - 2 && point.X <= current.Rect.Right + 2 && point.Y >= 3 && point.Y <= 39 &&
                    (point.X <= current.Rect.Left || point.Y < current.Rect.Top || point.Y > current.Rect.Bottom))
                {
                    var member = isFirstVisibleInGroup && point.X >= header.Right && point.X <= current.Rect.Left
                        ? (ReferenceEquals(current.Tab, tab) ? null : current.Tab)
                        : target.layout.Tabs.LastOrDefault(value => value != tab && string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase));
                    if (member is null) return true;
                    drop = isFirstVisibleInGroup && point.X >= header.Right && point.X <= current.Rect.Left
                        ? new(TerminalTabDropKind.Group, member, false)
                        : new(TerminalTabDropKind.Group, member, true);
                    return true;
                }
            }
            else
            {
                var groupTop = header.Height > 0 ? header.Top - 2 : current.Rect.Top - 2;
                if (header.Height > 0 && isFirstVisibleInGroup &&
                    point.Y >= groupTop - 4 && point.Y < header.Top + header.Height * 0.25f && point.X >= 4 && point.X <= current.Rect.Right + 2)
                {
                    var firstMember = target.layout.Tabs.FirstOrDefault(value => string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase));
                    if (firstMember is null) return true;
                    drop = new(TerminalTabDropKind.Before, firstMember, Ungroup: string.Equals(tab.Group, group, StringComparison.OrdinalIgnoreCase));
                    return true;
                }
                var inHeaderGap = header.Height > 0 && isFirstVisibleInGroup && point.Y >= header.Bottom && point.Y <= current.Rect.Top && point.X >= 4 && point.X <= current.Rect.Right + 2;
                if (inHeaderGap)
                {
                    if (ReferenceEquals(current.Tab, tab)) return true;
                    drop = new(TerminalTabDropKind.Group, current.Tab, false);
                    return true;
                }
                var inHeaderRow = header.Height > 0 && isFirstVisibleInGroup && point.Y >= groupTop && point.Y <= header.Bottom && point.X >= 4 && point.X <= current.Rect.Right + 2;
                var inRail = point.Y >= current.Rect.Top && point.Y <= current.Rect.Bottom + 2 && point.X >= 4 && point.X <= current.Rect.Right + 2;
                if (inHeaderRow || inRail)
                {
                    var member = target.layout.Tabs.LastOrDefault(value => value != tab && string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase));
                    if (member is null) return true;
                    drop = new(TerminalTabDropKind.Group, member, true);
                    return true;
                }
            }
        }
        return false;
    }

    private void ScrollTabDrag(TerminalTabDrag drag, Application target, SKPoint point)
    {
        var state = target.State;
        var vertical = target.config.VerticalTabs;
        var position = vertical ? point.Y : point.X;
        var end = vertical ? target.LayoutHeight : Math.Min(state.tabAreaEnd, target.LayoutWidth - 110);
        var start = vertical ? TerminalChrome.TitleHeight : 8;
        var direction = position < start + 16 ? -1 : position > end - 16 ? 1 : 0;
        if (direction == 0 || TerminalUiState.Now - drag.LastScroll < 160) return;
        var offset = Math.Max(0, state.tabOffset + direction);
        if (offset == state.tabOffset) return;
        state.tabOffset = offset;
        drag.LastScroll = TerminalUiState.Now;
        target.Invalidate();
    }

    private void FinishTabDrag(TerminalTabDrag drag)
    {
        var source = drag.Source;
        if (!drag.Started || !source.layout.Tabs.Contains(drag.Tab))
        {
            this.ClearTabDrag(drag);
            return;
        }
        var target = drag.Target;
        if (drag.Drop.Kind == TerminalTabDropKind.NewWindow)
        {
            var x = (int)drag.Point.X - TerminalDisplayScale.Pixels(36, source.LayoutScale);
            var y = (int)drag.Point.Y - TerminalDisplayScale.Pixels(20, source.LayoutScale);
            source.NewWindow(drag.Tab, (x, y));
        }
        else if (target is not null && drag.Drop.Kind != TerminalTabDropKind.None)
        {
            if (target != source)
            {
                if (source.layout.DetachTab(drag.Tab)) target.layout.AttachTab(drag.Tab);
                else { this.ClearTabDrag(drag); return; }
            }
            if (drag.Drop.Ungroup && drag.Drop.Kind == TerminalTabDropKind.Before && drag.Drop.Tab is { } beforeTarget)
            {
                if (ReferenceEquals(drag.Tab, beforeTarget))
                {
                    target.layout.SetTabGroup(drag.Tab, null);
                }
                else
                {
                    target.layout.SetTabGroup(drag.Tab, null);
                    target.layout.PlaceTab(drag.Tab, beforeTarget, TerminalTabPlacement.Before);
                }
            }
            else
            {
                var placement = drag.Drop.Kind switch
                {
                    TerminalTabDropKind.Before => TerminalTabPlacement.Before,
                    TerminalTabDropKind.After => TerminalTabPlacement.After,
                    TerminalTabDropKind.Group => TerminalTabPlacement.Group,
                    _ => TerminalTabPlacement.End
                };
                target.layout.PlaceTab(drag.Tab, drag.Drop.Tab, placement, drag.Drop.After);
            }
            if (target != source && target.IsInitialized) target.Focus();
        }
        if (source.layout.Tabs.Count == 0 && (drag.Drop.Kind == TerminalTabDropKind.NewWindow || target is not null && target != source && drag.Drop.Kind != TerminalTabDropKind.None)) source.CloseWithoutConfirmation();
        this.ClearTabDrag(drag);
    }

    internal void ClearTabDrag(TerminalTabDrag drag)
    {
        drag.Source.State.dragTab = null;
        if (this.app.manager.Drag == drag) this.app.manager.Drag = null;
        drag.Source.Invalidate();
        if (drag.Target is not null && drag.Target != drag.Source) drag.Target.Invalidate();
    }

    private void UpdateCursor(IMouse mouse, SKPoint point)
    {
        if (mouse.Cursor is not { } cursor) return;
        if (!this.app.config.HideMouseWhenTyping) this.pointerHidden = false;
        if (this.pointerHidden)
        {
            if (cursor.IsSupported(CursorMode.Hidden) && cursor.CursorMode != CursorMode.Hidden) cursor.CursorMode = CursorMode.Hidden;
            return;
        }
        if (cursor.CursorMode == CursorMode.Hidden && cursor.IsSupported(CursorMode.Normal)) cursor.CursorMode = CursorMode.Normal;
        var edge = this.State.windowResize != NativeWindowChrome.ResizeEdge.None ? this.State.windowResize : this.WindowResizeHit(point);
        var divider = this.State.dividerDrag ?? this.State.dividerRects.FirstOrDefault(value => value.Rect.Contains(point)).Pane;
        var scrollbar = this.State.scrollPane is not null || this.State.scrollbars.Any(value => value.Geometry.Contains(point) && (value.Geometry.Track.Bottom < this.app.LayoutHeight - 3 || point.Y < this.app.LayoutHeight - 3));
        var sidebar = this.State.settingsVisible ? this.State.settingsSidebarDivider : this.State.sidebarDivider;
        var sidebarDragging = this.State.settingsVisible ? this.State.settingsSidebarDragging : this.State.sidebarDragging;
        var desired = edge switch
        {
            NativeWindowChrome.ResizeEdge.Left or NativeWindowChrome.ResizeEdge.Right => StandardCursor.HResize,
            NativeWindowChrome.ResizeEdge.Top or NativeWindowChrome.ResizeEdge.Bottom => StandardCursor.VResize,
            NativeWindowChrome.ResizeEdge.TopLeft or NativeWindowChrome.ResizeEdge.BottomRight => StandardCursor.NwseResize,
            NativeWindowChrome.ResizeEdge.TopRight or NativeWindowChrome.ResizeEdge.BottomLeft => StandardCursor.NeswResize,
            _ when this.State.overlay is not null => this.State.overlayInputDragging || this.State.overlayRects.Any(value => value.Label == TerminalIds.Input && value.Rect.Contains(point)) ? StandardCursor.IBeam : StandardCursor.Default,
            _ when this.State.settingsVisible && (this.State.settingsInputDragging || this.State.settingsEnvironmentRects.Any(value => value.Rect.Contains(point) && !value.Label.EndsWith(":remove", StringComparison.Ordinal)) || this.State.settingsFieldRects.Any(value => value.Value.Contains(point) && TerminalSettingsComponent.IsEditable(value.Key) && value.Key is not (TerminalIds.EnvironmentVariables or TerminalIds.ProfileEnvironment))) => StandardCursor.IBeam,
            _ when scrollbar => StandardCursor.Default,
            _ when sidebarDragging || point.Y >= TerminalChrome.TitleHeight && sidebar.Width > 0 && sidebar.Contains(point) => StandardCursor.HResize,
            _ when this.State.menu is not null && this.State.menuRects.Count > 0 && this.State.menuRect.Contains(point) => StandardCursor.Default,
            _ when this.State.searchVisible && this.State.searchCard.Contains(point) => this.State.inputHit.Contains(point) ? StandardCursor.IBeam : StandardCursor.Default,
            _ when divider is not null => divider.Vertical ? StandardCursor.HResize : StandardCursor.VResize,
            _ when !this.State.settingsVisible && this.HyperlinkHovered(point) => StandardCursor.Hand,
            _ when !this.State.settingsVisible && this.State.paneRects.Any(value => value.Rect.Contains(point)) => StandardCursor.IBeam,
            _ => StandardCursor.Default
        };
        if (!cursor.IsSupported(desired))
        {
            desired = StandardCursor.Default;
        }
        if (!cursor.IsSupported(desired)) return;
        if (cursor.Type != CursorType.Standard || cursor.StandardCursor != desired)
        {
            cursor.Type = CursorType.Standard;
            cursor.StandardCursor = desired;
        }
    }

    internal void MouseUp(IMouse mouse, MouseButton button)
    {
        if (this.State.applicationMouseButton == button && this.State.dragPane is { } pressedPane)
        {
            var pressedPoint = this.app.LayoutPosition(mouse.Position.X, mouse.Position.Y);
            var rect = this.State.paneRects.FirstOrDefault(value => ReferenceEquals(value.Pane, pressedPane)).Rect;
            this.ReportPaneMouse(pressedPane, rect, pressedPoint, MouseButtonCode(button) | this.MouseModifiers(), true);
            this.State.applicationMouseButton = null;
            this.State.applicationMousePosition = null;
            this.State.dragPane = null;
            this.State.selectionDragPosition = null;
            if (button == MouseButton.Left && this.State.mousePressed) { this.State.mousePressed = false; this.app.Invalidate(); }
            return;
        }
        if (button != MouseButton.Left) return;
        var point = this.app.LayoutPosition(mouse.Position.X, mouse.Position.Y);
        if (this.State.mousePressed) { this.State.mousePressed = false; this.app.Invalidate(); }
        this.State.overlayInputDragging = false;
        this.State.settingsInputDragging = false;
        if (this.app.manager.Drag is { } drag)
        {
            this.UpdateTabDrag(drag, point);
            this.FinishTabDrag(drag);
            this.UpdateCursor(mouse, point);
            return;
        }
        if (this.State.scrollPane is not null)
        {
            this.State.scrollPane = null;
            this.State.scrollDrag = null;
            this.UpdateCursor(mouse, point);
            return;
        }
        this.State.searchDragging = false; this.State.sidebarDragging = false; this.State.settingsSidebarDragging = false; this.State.windowDragging = false; this.State.windowResize = NativeWindowChrome.ResizeEdge.None;
        this.UpdateCursor(mouse, point);
        if (this.State.dragPane?.Session is { } session)
        {
            if (this.app.config.CopyOnSelect) this.app.sessions.Copy(this.State.dragPane);
            this.app.sessions.SyncPrimarySelection(this.State.dragPane);
        }
        this.State.dividerDrag = null;
        this.State.dragPane = null;
        this.State.selectionDragPosition = null;
    }

    internal void MouseScroll(IMouse mouse, ScrollWheel wheel)
    {
        this.pointer = mouse;
        this.ShowPointer();
        var point = this.app.LayoutPosition(mouse.Position.X, mouse.Position.Y);
        if (this.State.menu is not null && this.State.menuRect.Contains(point))
        {
            if (wheel.Y != 0) this.app.ui.Menu.Scroll(-Math.Sign(wheel.Y) * Math.Max(1, (int)Math.Round(Math.Abs(wheel.Y) * 3)));
            return;
        }
        if (this.State.fontDropdownOpen && this.State.fontDropdownRect.Contains(point))
        {
            var visible = Math.Max(1, (int)((this.State.fontDropdownRect.Height - 6) / this.app.ui.Font.RowHeight));
            this.State.fontOptionOffset = Math.Clamp(this.State.fontOptionOffset - (int)Math.Sign(wheel.Y), 0, Math.Max(0, this.State.fontSuggestions.Count - visible));
            if (this.State.fontOptionIndex >= 0 && (this.State.fontOptionIndex < this.State.fontOptionOffset || this.State.fontOptionIndex >= this.State.fontOptionOffset + visible)) this.State.fontOptionIndex = -1;
            this.app.Invalidate(); return;
        }
        if (this.app.config.TabBarVisible && !this.State.settingsVisible && (this.app.config.VerticalTabs ? point.X < this.State.tabBarWidth && point.Y >= TerminalChrome.TitleHeight : point.Y < TerminalChrome.TitleHeight && point.X < this.State.tabAreaEnd))
        {
            this.State.tabOffset = Math.Max(0, this.State.tabOffset - (int)Math.Sign(wheel.Y));
            this.app.Invalidate(); return;
        }
        if (this.State.settingsVisible)
        {
            if (this.State.settingsNavigationRect.Contains(point))
                this.State.settingsNavigationScroll = Math.Clamp(this.State.settingsNavigationScroll - (int)Math.Round(wheel.Y * 3) * 28, 0, this.State.settingsNavigationMax);
            else if (this.State.settingsDropdown is { } dropdown && this.State.settingsDropdownRects.Any(value => value.Rect.Contains(point)))
            {
                var count = this.app.ui.Settings.DropdownOptions(dropdown).Length;
                this.State.settingsDropdownOffset = Math.Clamp(this.State.settingsDropdownOffset - (int)Math.Sign(wheel.Y), 0, Math.Max(0, count - 6));
            }
            else if (this.app.ui.Settings.IsEnvironmentHit(point) && this.app.ui.Settings.EnvironmentScroll(point, wheel.Y)) { }
            else this.State.settingsScroll = Math.Max(0, this.State.settingsScroll - (int)Math.Round(wheel.Y * (this.State.settingsPage == TerminalSettingsPage.Appearance && this.State.settingsQuery.Length == 0 ? 1 : 3)));
            this.app.Invalidate(); return;
        }
        if (this.ControlPressed())
        {
            this.app.config.FontSize = Math.Clamp(this.app.config.FontSize + Math.Sign(wheel.Y), 8, 40);
            this.app.MarkSettingsDirty();
            this.app.Invalidate();
            return;
        }
        var hit = this.State.paneRects.FirstOrDefault(value => value.Rect.Contains(point));
        if (hit.Pane?.Session is not { } session) return;
        var scrollbar = this.State.scrollbars.Any(value => ReferenceEquals(value.Pane, hit.Pane) && value.Geometry.Track.Width > 0 && value.Geometry.Track.Contains(point));
        if (session.Buffer.ApplicationMouse && !scrollbar)
        {
            var position = this.app.sessions.View(hit.Pane).CellAt(point.X, point.Y, hit.Rect.Left, hit.Rect.Top, session.Buffer);
            if (wheel.Y != 0)
            {
                var button = (wheel.Y > 0 ? 64 : 65) | this.MouseModifiers();
                var count = Math.Clamp((int)Math.Round(Math.Abs(wheel.Y) * 3), 1, 100);
                for (var index = 0; index < count; index++) session.Mouse(position.Column, position.Row, button);
            }
        }
        else session.Buffer.Scroll((int)Math.Round(wheel.Y * 3));
        this.app.Invalidate();
    }

    internal bool ChromeAction(string label)
    {
        switch (label)
        {
            case TerminalIds.Minimize: if (OperatingSystem.IsWindows()) NativeWindowChrome.Minimize(this.app.WindowHandle); else this.app.window.WindowState = WindowState.Minimized; return true;
            case TerminalIds.Maximize: this.app.ToggleMaximize(); return true;
            case TerminalIds.CloseWindow: this.app.Close(); return true;
            case TerminalIds.ToggleTabBar: this.app.config.TabBarVisible = !this.app.config.TabBarVisible; this.app.MarkSettingsDirty(); return true;
            case TerminalIds.NewTab: this.app.sessions.NewTab(); return true;
            case TerminalIds.Profiles: this.ShowProfilesMenu(); return true;
            default: return false;
        }
    }
}
