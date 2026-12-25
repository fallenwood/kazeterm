namespace Kaze.Terminal;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

internal sealed class TerminalChromeComponent(Application app) : TerminalUiComponent(app)
{
    public override UiElement Render() => Ui.Custom(this.RenderChrome);

    internal void DrawTabs(SKCanvas canvas, int width, int height, float verticalWidth)
    {
        var palette = this.State.Palette;
        var vertical = this.app.config.VerticalTabs;
        var visibility = this.State.tabBarVisibility.Value;
        var fullWidth = vertical ? TerminalChrome.ClampTabSidebarWidth(this.State.tabBarWidth, width) : 0;
        if (visibility <= 0) { this.State.indicatorVisible = false; this.State.indicatorTab = null; }
        this.State.tabRects.Clear();
        this.State.tabGroupRects.Clear();
        this.State.tabCloseRects.Clear();
        this.State.paint.Color = palette.Chrome;
        canvas.DrawRect(0, 0, width, TerminalChrome.TitleHeight, this.State.paint);
        TerminalChrome.Line(canvas, 0, TerminalChrome.TitleHeight - 1, width, TerminalChrome.TitleHeight - 1, palette.Border);
        var x = 8f;
        if (vertical || this.State.settingsVisible)
        {
            this.State.tabToggleHit = new SKRect(x, 4, x + 32, 36);
            this.Control(canvas, TerminalIcon.Panel, this.State.tabToggleHit, TerminalIds.ToggleTabBar);
            x += 34;
        }
        if (this.State.settingsVisible)
        {
            this.State.newHit = this.State.dropdownHit = this.State.sidebarDivider = new SKRect();
            this.State.titleDrag = new SKRect(x, 0, Math.Max(x, width - 110), TerminalChrome.TitleHeight);
            this.Text(canvas, TerminalStrings.Settings, x + 4, 26, palette.Foreground);
            this.DrawWindowControls(canvas, width);
            return;
        }
        var tabs = this.app.layout.Tabs.ToArray();
        this.State.sidebarDivider = new SKRect();
        if (verticalWidth > 0)
        {
            canvas.DrawRect(0, TerminalChrome.TitleHeight, verticalWidth, height - TerminalChrome.TitleHeight, this.State.paint);
        }
        var y = TerminalChrome.TitleHeight + 4;
        var available = vertical ? height - 50 : width - x - 222;
        var item = TerminalChrome.TabHeight + 4;
        var tabWidths = tabs.Select(tab => TerminalChrome.TabWidth(this.State.font.MeasureText(tab.DisplayTitle)) + 4).ToArray();
        var activeChanged = !ReferenceEquals(this.State.lastActiveTab, this.app.layout.Active) || this.State.lastActiveIndex != this.app.layout.ActiveIndex || this.State.tabAvailable != available || this.State.lastVerticalTabs != this.app.config.VerticalTabs || this.State.tabCount != tabs.Length;
        this.State.lastActiveTab = this.app.layout.Active; this.State.lastActiveIndex = this.app.layout.ActiveIndex; this.State.tabAvailable = available; this.State.lastVerticalTabs = this.app.config.VerticalTabs; this.State.tabCount = tabs.Length;
        this.State.tabOffset = vertical ? TerminalChrome.VisibleTabs(tabs.Length, available, item, activeChanged ? this.app.layout.ActiveIndex : -1, this.State.tabOffset)
            : TerminalChrome.HorizontalTabOffset(tabWidths, available, activeChanged ? this.app.layout.ActiveIndex : -1, this.State.tabOffset);
        var shift = -8 * (1 - visibility);
        var clip = vertical ? new SKRect(0, TerminalChrome.TitleHeight, verticalWidth, height) : new SKRect(0, 0, width, TerminalChrome.TitleHeight);
        canvas.Save();
        canvas.ClipRect(clip);
        canvas.Translate(shift, 0);
        using var fade = visibility < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * visibility)) } : null;
        if (fade is not null) canvas.SaveLayer(fade);
        SKRect? activeRect = null;
        SKColor indicatorColor = palette.Accent;
        var index = 0;
        foreach (var tab in tabs)
        {
            var current = index++;
            if (current < this.State.tabOffset || vertical && y + item > height) continue;
            var label = tab.DisplayTitle;
            var tabWidth = vertical ? fullWidth - 10 : tabWidths[current] - 4;
            if (!vertical && x + tabWidth > width - 222 && x > 8) break;
            var rect = vertical ? new SKRect(5, y, fullWidth - 5, y + TerminalChrome.TabHeight) : new SKRect(x, 4, x + tabWidth, 38);
            var active = ReferenceEquals(this.app.layout.Active, tab);
            var hit = new SKRect(rect.Left + shift, rect.Top, rect.Right + shift, rect.Bottom);
            if (vertical) hit.Intersect(clip);
            if (this.app.config.TabBarVisible && hit.Width > 0 && visibility > 0) this.State.tabRects.Add((tab, hit));
            var group = tab.Group;
            var grouped = group is not null && (current == 0 || !string.Equals(tabs.ElementAtOrDefault(current - 1)?.Group, group, StringComparison.OrdinalIgnoreCase));
            var content = rect;
            if (group is not null)
            {
                if (vertical) content = new SKRect(rect.Left + 6, rect.Top + (grouped ? 12 : 0), rect.Right, rect.Bottom);
                else content = new SKRect(rect.Left, rect.Top + 8, rect.Right, rect.Bottom);
            }
            var hover = new SKPoint(this.State.hover.X - shift, this.State.hover.Y);
            if (active || rect.Contains(hover)) TerminalChrome.Surface(canvas, content, active ? palette.Active : palette.Hover, TerminalChrome.StyleRadius(palette, 5));
            if (group is not null && this.app.config.TabBarVisible && visibility > 0)
            {
                if (vertical && grouped) this.State.tabGroupRects.Add((group, new SKRect(hit.Left, hit.Top, hit.Right, hit.Top + 12)));
                else if (!vertical)
                {
                    if (grouped) this.State.tabGroupRects.Add((group, new SKRect(hit.Left + 8, hit.Top, hit.Left + 8 + Math.Min(hit.Width - 16, this.State.smallFont.MeasureText(group)), hit.Top + 12)));
                    this.State.tabGroupRects.Add((group, new SKRect(hit.Left, hit.Bottom - 6, hit.Right, hit.Bottom)));
                    if (grouped) this.State.tabGroupRects.Add((group, new SKRect(hit.Left, hit.Top, hit.Left + 8, hit.Bottom)));
                }
            }
            if (group is not null)
            {
                var color = GroupColor(group, palette);
                if (vertical)
                {
                    TerminalChrome.Surface(canvas, new SKRect(rect.Left, rect.Top - 1, rect.Left + 2, rect.Bottom + 1), color, 0);
                    if (grouped) this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, group, rect.Width - 14), rect.Left + 8, rect.Top + 10, palette.Muted, this.State.smallFont);
                }
                else
                {
                    if (grouped)
                    {
                        TerminalChrome.Surface(canvas, new SKRect(rect.Left, rect.Top + 3, rect.Left + 2, rect.Bottom - 3), color, 0);
                        this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, group, rect.Width - 16), rect.Left + 8, rect.Top + 10, palette.Muted, this.State.smallFont);
                    }
                    TerminalChrome.Line(canvas, rect.Left + 2, rect.Bottom - 3, rect.Right - 2, rect.Bottom - 3, color, 1);
                }
            }
            if (active)
            {
                activeRect = palette.Style == TerminalUiStyle.WinUi3
                    ? vertical ? new SKRect(content.Left + 2, content.MidY - 8, content.Left + 5, content.MidY + 8)
                        : new SKRect(content.MidX - 9, content.Bottom - 3, content.MidX + 9, content.Bottom)
                    : vertical ? new SKRect(content.Left, content.Top + 4, content.Left + 2, content.Bottom - 4)
                        : new SKRect(content.Left, content.Bottom - 2, content.Right, content.Bottom);
                indicatorColor = tab.Group is null ? palette.Accent : palette.Foreground;
            }
            var (icon, iconColor) = TabIcon(tab, palette, active);
            this.Icon(canvas, icon, content.Left + 8, content.Top + (content.Height - 15) / 2, 15, iconColor);
            var textX = content.Left + 30; var textWidth = content.Width - 60;
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, label, textWidth), textX, content.Top + content.Height / 2 + 5, active ? palette.Foreground : palette.Muted);
            if (tab.Pinned) this.Icon(canvas, TerminalIcon.Pin, content.Right - 24, content.Top + (content.Height - 14) / 2, 14, palette.Accent);
            else if (active || rect.Contains(hover))
            {
                var close = new SKRect(content.Right - 28, content.Top + 4, content.Right - 4, content.Bottom - 4);
                var closeHit = new SKRect(close.Left + shift, close.Top, close.Right + shift, close.Bottom);
                if (vertical) closeHit.Intersect(clip);
                if (this.app.config.TabBarVisible && closeHit.Width > 0 && visibility > 0) this.State.tabCloseRects.Add((tab, closeHit));
                var closeColors = TerminalChrome.DangerButtonColors(palette, close.Contains(hover), this.State.Pressed(closeHit));
                if (closeColors.Background.Alpha > 0) TerminalChrome.Button(canvas, close, closeColors, 4);
                this.Icon(canvas, TerminalIcon.Close, close.MidX - 7, close.MidY - 7, 14, closeColors.Background.Alpha > 0 ? closeColors.Foreground : palette.Muted);
            }
            if (vertical) y += item; else x += tabWidth + 4;
        }
        if (activeRect is { } activeIndicator && visibility > 0)
        {
            this.State.UpdateIndicator(this.app.layout.Active!, activeIndicator, TerminalUiState.Now);
            if (palette.Style == TerminalUiStyle.WinUi3) TerminalChrome.StyleIndicator(canvas, this.State.Indicator, indicatorColor);
            else
            {
                this.State.paint.Color = indicatorColor;
                canvas.DrawRect(this.State.Indicator, this.State.paint);
            }
        }
        if (fade is not null) canvas.Restore();
        canvas.Restore();
        this.State.tabAreaEnd = vertical ? verticalWidth : x;
        if (vertical)
        {
            if (this.app.config.TabBarVisible && verticalWidth > 0) this.State.sidebarDivider = new SKRect(verticalWidth - 3, TerminalChrome.TitleHeight, verticalWidth + 3, height);
            var dividerColor = this.State.sidebarDragging || this.State.sidebarDivider.Contains(this.State.hover) ? palette.Accent : palette.Border;
            if (verticalWidth > 0) TerminalChrome.Surface(canvas, new SKRect(verticalWidth - 1, TerminalChrome.TitleHeight, verticalWidth, height), dividerColor, 0);
            this.State.newHit = new SKRect(x, 4, x + 32, 36);
            this.State.dropdownHit = new SKRect(x + 34, 4, x + 66, 36);
        }
        else
        {
            if (x + 100 > width - 118) x = Math.Max(8, width - 218);
            x = 8 + (x - 8) * visibility;
            this.State.tabToggleHit = new SKRect(x, 4, x + 32, 36);
            this.Control(canvas, TerminalIcon.Panel, this.State.tabToggleHit, TerminalIds.ToggleTabBar);
            x += 34;
            this.State.newHit = new SKRect(x, 4, x + 32, 36);
            this.State.dropdownHit = new SKRect(x + 34, 4, x + 66, 36);
        }
        this.Control(canvas, TerminalIcon.Plus, this.State.newHit, TerminalIds.NewTab);
        this.Control(canvas, TerminalIcon.Chevron, this.State.dropdownHit, TerminalIds.Profiles);
        this.State.titleDrag = new SKRect(0, 0, width, TerminalChrome.TitleHeight);
        this.DrawWindowControls(canvas, width);
    }

    internal void DrawWindowControls(SKCanvas canvas, int width)
    {
        if (width < 140) return;
        var palette = this.State.Palette;
        var x = width - 34 * 3 - 8;
        this.Control(canvas, TerminalIcon.Minimize, new SKRect(x, 3, x + 32, 37), TerminalIds.Minimize);
        x += 34;
        this.Control(canvas, this.app.window.WindowState == Silk.NET.Windowing.WindowState.Maximized ? TerminalIcon.Restore : TerminalIcon.Maximize, new SKRect(x, 3, x + 32, 37), TerminalIds.Maximize);
        x += 34;
        this.Control(canvas, TerminalIcon.Close, new SKRect(x, 3, x + 32, 37), TerminalIds.CloseWindow);
    }

    internal void DrawTabDrag(SKCanvas canvas, float width, float height)
    {
        if (this.app.manager.Drag is not { Started: true } drag || drag.Target != this.app) return;
        var palette = this.State.Palette;
        var vertical = this.app.config.VerticalTabs;
        if (drag.Drop.Kind == TerminalTabDropKind.NewWindow)
        {
            var point = this.app.LayoutPosition(drag.Point.X - this.app.window.Position.X, drag.Point.Y - this.app.window.Position.Y);
            var cardWidth = Math.Min(220, width - 16);
            if (cardWidth < 80 || height < 70) return;
            var x = Math.Clamp(point.X + 12, 8, width - cardWidth - 8);
            var y = Math.Clamp(point.Y + 12, 8, height - 60);
            var card = new SKRect(x, y, x + cardWidth, y + 52);
            TerminalChrome.Surface(canvas, card, palette.Chrome, 6);
            TerminalChrome.Outline(canvas, card, palette.Accent, 6);
            this.Icon(canvas, TerminalIcon.Window, card.Left + 10, card.Top + 10, 18, palette.Accent);
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, drag.Tab.DisplayTitle, cardWidth - 44), card.Left + 36, card.Top + 21, palette.Foreground);
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, TerminalStrings.NewWindow, cardWidth - 44), card.Left + 36, card.Top + 39, TerminalChrome.ControlForeground(palette, palette.Chrome, 4.5), this.State.smallFont);
            return;
        }
        var rect = this.State.tabRects.FirstOrDefault(value => value.Tab == drag.Drop.Tab).Rect;
        if (drag.Drop.Kind == TerminalTabDropKind.End && this.State.tabRects.Count > 0) rect = this.State.tabRects[^1].Rect;
        if (drag.Drop.Kind == TerminalTabDropKind.Group && rect.Width > 0 && rect.Height > 0)
        {
            if (drag.Drop.Tab?.Group is { } group)
            {
                var index = this.State.tabRects.FindIndex(value => value.Tab == drag.Drop.Tab);
                var first = index;
                var last = index;
                while (first > 0 && string.Equals(this.State.tabRects[first - 1].Tab.Group, group, StringComparison.OrdinalIgnoreCase)) first--;
                while (last + 1 < this.State.tabRects.Count && string.Equals(this.State.tabRects[last + 1].Tab.Group, group, StringComparison.OrdinalIgnoreCase)) last++;
                rect = new SKRect(this.State.tabRects[first].Rect.Left, this.State.tabRects[first].Rect.Top, this.State.tabRects[last].Rect.Right, this.State.tabRects[last].Rect.Bottom);
            }
            TerminalChrome.Outline(canvas, TerminalChrome.Inset(rect, 1, 1), palette.Accent, 5);
            return;
        }
        if (drag.Drop.Kind is not (TerminalTabDropKind.Before or TerminalTabDropKind.After or TerminalTabDropKind.End)) return;
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            rect = vertical ? new SKRect(5, TerminalChrome.TitleHeight + 4, Math.Min(width, this.State.tabBarWidth) - 5, TerminalChrome.TitleHeight + 4) : new SKRect(8, 4, 8, 38);
        }
        var after = drag.Drop.Kind is TerminalTabDropKind.After or TerminalTabDropKind.End;
        if (vertical)
        {
            var y = after ? rect.Bottom + 1 : rect.Top - 1;
            TerminalChrome.Line(canvas, rect.Left, y, rect.Right, y, palette.Accent, 3);
        }
        else
        {
            var x = after ? rect.Right + 1 : rect.Left - 1;
            TerminalChrome.Line(canvas, x, rect.Top, x, rect.Bottom, palette.Accent, 3);
        }
    }

    internal void Control(SKCanvas canvas, TerminalIcon icon, SKRect rect, string label)
    {
        this.State.settingsRects.Add((label, rect));
        var hovered = rect.Contains(this.State.hover);
        var pressed = this.State.Pressed(rect);
        var colors = label == TerminalIds.CloseWindow ? TerminalChrome.DangerButtonColors(this.State.Palette, hovered, pressed)
            : TerminalChrome.SubtleButtonColors(this.State.Palette, hovered, pressed);
        TerminalChrome.Button(canvas, rect, colors, TerminalChrome.StyleRadius(this.State.Palette, 5));
        this.Icon(canvas, icon, rect.Left + 8, rect.Top + 8, 16, colors.Foreground);
    }

    internal static TerminalIcon ShellIcon(TerminalTab tab)
    {
        var name = tab.Active?.Session?.Shell ?? tab.DisplayTitle;
        if (name.Contains("pwsh", StringComparison.OrdinalIgnoreCase) || name.Contains("powershell", StringComparison.OrdinalIgnoreCase)) return TerminalIcon.Shell;
        if (name.Contains("bash", StringComparison.OrdinalIgnoreCase) || name.Contains("wsl", StringComparison.OrdinalIgnoreCase) || name.Contains("ssh", StringComparison.OrdinalIgnoreCase)) return TerminalIcon.Terminal;
        return TerminalIcon.Shell;
    }

    internal static (TerminalIcon Icon, SKColor Color) TabIcon(TerminalTab tab, TerminalChromePalette palette, bool active)
    {
        var status = tab.Panes().SelectMany(pane => pane.Session?.Buffer.Protocols.Statuses.Values ?? []).OrderByDescending(value => value.State).FirstOrDefault();
        if (status.Id is null) return (ShellIcon(tab), active ? palette.Foreground : palette.Muted);
        return status.State switch
        {
            TerminalProgramState.Error => (TerminalIcon.Error, palette.Error),
            TerminalProgramState.Blocked => (TerminalIcon.Warning, palette.Warning),
            TerminalProgramState.Done => (TerminalIcon.Check, palette.Success),
            _ => (TerminalIcon.Spinner, palette.Accent)
        };
    }

    internal static SKColor GroupColor(string group, TerminalChromePalette palette)
    {
        var color = group.ToLowerInvariant() switch
        {
            "red" => palette.Error, "green" => palette.Success, "yellow" => palette.Warning,
            "purple" => new(180, 124, 215), "cyan" => new(101, 192, 200), _ => SKColors.Transparent
        };
        if (color.Alpha > 0) return color;
        var hash = group.Aggregate(0, (value, character) => unchecked(value * 31 + char.ToLowerInvariant(character)));
        SKColor[] colors = [palette.Accent, palette.Success, palette.Warning, palette.Error, new(180, 124, 215), new(101, 192, 200)];
        return colors[(uint)hash % colors.Length];
    }

    internal void RenderChrome(UiRenderContext context)
        => this.DrawTabs(context.Canvas, (int)context.Bounds.Width, (int)context.Bounds.Height, this.app.TabWidth(context.Bounds.Width));
}
