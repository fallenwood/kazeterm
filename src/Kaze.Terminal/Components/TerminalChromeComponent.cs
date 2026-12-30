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
        var y = TerminalChrome.TitleHeight + 6;
        var available = vertical ? height - TerminalChrome.TitleHeight - 10 : width - x - 222;
        var item = TerminalChrome.TabHeight + 4;
        const float verticalGroupHeaderHeight = 22f;
        const float verticalGroupHeaderGap = 4f;
        const float horizontalGroupGap = 6f;
        var tabWidths = tabs.Select((tab, current) =>
        {
            var tabWidth = TerminalChrome.TabWidth(this.State.font.MeasureText(tab.DisplayTitle)) + 4;
            if (tab.Group is { } group && IsGroupStart(tabs, current))
            {
                tabWidth += TerminalChrome.GroupHeaderWidth(this.State.smallFont, group) + 6;
            }
            if (tab.Group is not null && IsGroupEnd(tabs, current) && current + 1 < tabs.Length)
            {
                tabWidth += horizontalGroupGap;
            }
            return tabWidth;
        }).ToArray();
        var tabHeights = tabs.Select((tab, current) =>
        {
            var rowHeight = item;
            if (tab.Group is not null && IsGroupStart(tabs, current))
            {
                rowHeight += verticalGroupHeaderHeight + verticalGroupHeaderGap + (current > 0 ? 4 : 0);
            }
            return rowHeight;
        }).ToArray();
        var activeChanged = !ReferenceEquals(this.State.lastActiveTab, this.app.layout.Active) || this.State.lastActiveIndex != this.app.layout.ActiveIndex || this.State.tabAvailable != available || this.State.lastVerticalTabs != this.app.config.VerticalTabs || this.State.tabCount != tabs.Length;
        this.State.lastActiveTab = this.app.layout.Active; this.State.lastActiveIndex = this.app.layout.ActiveIndex; this.State.tabAvailable = available; this.State.lastVerticalTabs = this.app.config.VerticalTabs; this.State.tabCount = tabs.Length;
        this.State.tabOffset = vertical ? TerminalChrome.VerticalTabOffset(tabHeights, available, activeChanged ? this.app.layout.ActiveIndex : -1, this.State.tabOffset)
            : TerminalChrome.HorizontalTabOffset(tabWidths, available, activeChanged ? this.app.layout.ActiveIndex : -1, this.State.tabOffset);
        var shift = -8 * (1 - visibility);
        var clip = vertical ? new SKRect(0, TerminalChrome.TitleHeight, verticalWidth, height) : new SKRect(0, 0, width, TerminalChrome.TitleHeight);
        canvas.Save();
        canvas.ClipRect(clip);
        canvas.Translate(shift, 0);
        using var fade = visibility < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * visibility)) } : null;
        if (fade is not null) canvas.SaveLayer(fade);
        var hover = new SKPoint(this.State.hover.X - shift, this.State.hover.Y);
        var visibleEntries = new List<(int Index, TerminalTab Tab, SKRect Rect, SKRect? HeaderRect)>();
        for (var current = this.State.tabOffset; current < tabs.Length; current++)
        {
            var tab = tabs[current];
            var group = tab.Group;
            var groupStart = group is not null && (current == this.State.tabOffset || IsGroupStart(tabs, current));
            if (vertical)
            {
                var top = y;
                if (groupStart && current > this.State.tabOffset) top += 4;
                SKRect? headerRect = null;
                if (groupStart)
                {
                    if (top + verticalGroupHeaderHeight + verticalGroupHeaderGap + TerminalChrome.TabHeight > height) break;
                    var badgeWidth = Math.Min(fullWidth - 16, TerminalChrome.GroupHeaderWidth(this.State.smallFont, group!));
                    headerRect = new SKRect(8, top, 8 + badgeWidth, top + verticalGroupHeaderHeight);
                    top = headerRect.Value.Bottom + verticalGroupHeaderGap;
                }
                else if (top + TerminalChrome.TabHeight > height) break;
                var rect = group is not null
                    ? new SKRect(16, top, fullWidth - 6, top + TerminalChrome.TabHeight)
                    : new SKRect(5, top, fullWidth - 5, top + TerminalChrome.TabHeight);
                visibleEntries.Add((current, tab, rect, headerRect));
                y = rect.Bottom + 4;
            }
            else
            {
                var tabWidth = TerminalChrome.TabWidth(this.State.font.MeasureText(tab.DisplayTitle));
                var headerWidth = groupStart ? TerminalChrome.GroupHeaderWidth(this.State.smallFont, group!) : 0f;
                var totalWidth = headerWidth + (groupStart ? 6 : 0) + tabWidth;
                if (x + totalWidth > width - 222 && x > 8) break;
                SKRect? headerRect = null;
                if (groupStart)
                {
                    headerRect = new SKRect(x + 2, 8, x + 2 + headerWidth, 32);
                    x = headerRect.Value.Right + 4;
                }
                var rect = new SKRect(x, 4, x + tabWidth, 38);
                visibleEntries.Add((current, tab, rect, headerRect));
                x = rect.Right + 4 + (group is not null && IsGroupEnd(tabs, current) ? horizontalGroupGap : 0);
            }
        }
        if (!vertical)
        {
            var entryIndex = 0;
            while (entryIndex < visibleEntries.Count)
            {
                var group = visibleEntries[entryIndex].Tab.Group;
                if (group is null) { entryIndex++; continue; }
                var end = entryIndex;
                while (end + 1 < visibleEntries.Count && string.Equals(visibleEntries[end + 1].Tab.Group, group, StringComparison.OrdinalIgnoreCase)) end++;
                var color = GroupColor(group, palette);
                var left = (visibleEntries[entryIndex].HeaderRect?.Left ?? visibleEntries[entryIndex].Rect.Left) - 2;
                var right = visibleEntries[end].Rect.Right + 2;
                var container = new SKRect(left, 3, right, 39);
                var radius = TerminalChrome.StyleRadius(palette, 6);
                TerminalChrome.Surface(canvas, container, TerminalChrome.GroupTint(palette, color), radius);
                TerminalChrome.Line(canvas, container.Left + 4, container.Bottom - 1.5f, container.Right - 4, container.Bottom - 1.5f, color, 2);
                entryIndex = end + 1;
            }
        }
        else
        {
            var entryIndex = 0;
            while (entryIndex < visibleEntries.Count)
            {
                var group = visibleEntries[entryIndex].Tab.Group;
                if (group is null) { entryIndex++; continue; }
                var end = entryIndex;
                while (end + 1 < visibleEntries.Count && string.Equals(visibleEntries[end + 1].Tab.Group, group, StringComparison.OrdinalIgnoreCase)) end++;
                var color = GroupColor(group, palette);
                var blockTop = (visibleEntries[entryIndex].HeaderRect?.Top ?? visibleEntries[entryIndex].Rect.Top) - 2;
                var blockBottom = visibleEntries[end].Rect.Bottom + 2;
                var block = new SKRect(4, blockTop, fullWidth - 4, blockBottom);
                TerminalChrome.Surface(canvas, block, TerminalChrome.GroupTint(palette, color), TerminalChrome.StyleRadius(palette, 6));
                var railTop = (visibleEntries[entryIndex].HeaderRect?.Bottom ?? visibleEntries[entryIndex].Rect.Top) + 2;
                var railBottom = visibleEntries[end].Rect.Bottom - 2;
                if (railBottom > railTop)
                {
                    TerminalChrome.Surface(canvas, new SKRect(9, railTop, 11.5f, railBottom), color, 1.25f);
                }
                entryIndex = end + 1;
            }
        }
        SKRect? activeRect = null;
        SKColor indicatorColor = palette.Accent;
        foreach (var entry in visibleEntries)
        {
            var tab = entry.Tab;
            var rect = entry.Rect;
            var active = ReferenceEquals(this.app.layout.Active, tab);
            var hit = new SKRect(rect.Left + shift, rect.Top, rect.Right + shift, rect.Bottom);
            if (vertical) hit.Intersect(clip);
            if (this.app.config.TabBarVisible && hit.Width > 0 && visibility > 0) this.State.tabRects.Add((tab, hit));
            var group = tab.Group;
            if (entry.HeaderRect is { } header && group is not null)
            {
                var headerHit = new SKRect(header.Left + shift, header.Top, header.Right + shift, header.Bottom);
                if (vertical) headerHit.Intersect(clip);
                if (this.app.config.TabBarVisible && headerHit.Width > 0 && visibility > 0) this.State.tabGroupRects.Add((group, headerHit));
                var color = GroupColor(group, palette);
                var headerHovered = header.Contains(hover);
                var pillRadius = TerminalChrome.StyleRadius(palette, 5);
                TerminalChrome.Surface(canvas, header, color, pillRadius);
                if (headerHovered) TerminalChrome.Outline(canvas, header, TerminalChrome.GroupLabelForeground(color).WithAlpha(160), pillRadius);
                var labelText = TerminalChrome.Ellipsis(this.State.smallFont, group, header.Width - 14);
                this.Text(canvas, labelText, header.Left + 7, header.MidY + this.State.smallFont.Size / 3 + 0.5f, TerminalChrome.GroupLabelForeground(color), this.State.smallFont);
            }
            var content = rect;
            var tabRadius = TerminalChrome.StyleRadius(palette, 5);
            if (active || rect.Contains(hover)) TerminalChrome.Surface(canvas, content, active ? palette.Active : palette.Hover, tabRadius);
            if (active)
            {
                activeRect = palette.Style == TerminalUiStyle.WinUi3
                    ? vertical ? new SKRect(content.Left + 2, content.MidY - 8, content.Left + 5, content.MidY + 8)
                        : new SKRect(content.MidX - 9, content.Bottom - 3, content.MidX + 9, content.Bottom)
                    : vertical ? new SKRect(content.Left, content.Top + 4, content.Left + 2, content.Bottom - 4)
                        : new SKRect(content.Left, content.Bottom - 2, content.Right, content.Bottom);
                indicatorColor = tab.Group is null ? palette.Accent : palette.Foreground;
            }
            var label = tab.DisplayTitle;
            var (icon, iconColor) = TabIcon(tab, palette, active);
            this.Icon(canvas, icon, content.Left + 8, content.Top + (content.Height - 15) / 2, 15, iconColor);
            var textX = content.Left + 30; var textWidth = content.Width - 60;
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, label, textWidth), textX, content.Top + content.Height / 2 + 5, active ? palette.Foreground : palette.Muted);
            if (tab.Active?.Session?.Buffer.Protocols.Progress is { State: not TerminalProgressState.None } progress)
            {
                var barColor = progress.State switch
                {
                    TerminalProgressState.Error => new SKColor(232, 80, 80),
                    TerminalProgressState.Paused => new SKColor(235, 190, 60),
                    _ => palette.Accent
                };
                var fraction = progress.State == TerminalProgressState.Indeterminate
                    ? 0.35f
                    : Math.Clamp(progress.Value / 100f, 0.05f, 1f);
                var barX = content.Left + 4;
                var barW = MathF.Max(0, (content.Width - 8) * fraction);
                if (progress.State == TerminalProgressState.Indeterminate)
                {
                    var phase = (TerminalUiState.Now % 1200) / 1200f;
                    barX = content.Left + 4 + (content.Width - 8 - barW) * phase;
                }
                this.State.paint.Color = barColor;
                canvas.DrawRect(barX, content.Bottom - 2.5f, barW, 2.5f, this.State.paint);
            }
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
                var targetRect = rect;
                var index = this.State.tabRects.FindIndex(value => value.Tab == drag.Drop.Tab);
                var first = index;
                var last = index;
                while (first > 0 && string.Equals(this.State.tabRects[first - 1].Tab.Group, group, StringComparison.OrdinalIgnoreCase)) first--;
                while (last + 1 < this.State.tabRects.Count && string.Equals(this.State.tabRects[last + 1].Tab.Group, group, StringComparison.OrdinalIgnoreCase)) last++;
                rect = new SKRect(this.State.tabRects[first].Rect.Left, this.State.tabRects[first].Rect.Top, this.State.tabRects[last].Rect.Right, this.State.tabRects[last].Rect.Bottom);
                var header = this.State.tabGroupRects.FirstOrDefault(value => string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase)).Rect;
                if (header.Width > 0 && header.Height > 0) rect = SKRect.Union(rect, header);
                var color = GroupColor(group, palette);
                TerminalChrome.Outline(canvas, TerminalChrome.Inset(rect, -2, -2), color, TerminalChrome.StyleRadius(palette, 6));
                if (vertical)
                {
                    var y = drag.Drop.After ? targetRect.Bottom + 1 : targetRect.Top - 1;
                    TerminalChrome.Line(canvas, targetRect.Left, y, targetRect.Right, y, color, 2.5f);
                }
                else
                {
                    var x = drag.Drop.After ? targetRect.Right + 1 : targetRect.Left - 1;
                    TerminalChrome.Line(canvas, x, targetRect.Top, x, targetRect.Bottom, color, 2.5f);
                }
                return;
            }
            TerminalChrome.Outline(canvas, TerminalChrome.Inset(rect, 1, 1), palette.Accent, TerminalChrome.StyleRadius(palette, 5));
            return;
        }
        if (drag.Drop.Kind is not (TerminalTabDropKind.Before or TerminalTabDropKind.After or TerminalTabDropKind.End)) return;
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            rect = vertical ? new SKRect(5, TerminalChrome.TitleHeight + 4, Math.Min(width, this.State.tabBarWidth) - 5, TerminalChrome.TitleHeight + 4) : new SKRect(8, 4, 8, 38);
        }
        var after = drag.Drop.Kind is TerminalTabDropKind.After or TerminalTabDropKind.End;
        if (!after && drag.Drop.Kind == TerminalTabDropKind.Before && drag.Drop.Tab?.Group is { } beforeGroup)
        {
            var beforeIndex = this.State.tabRects.FindIndex(value => value.Tab == drag.Drop.Tab);
            var isFirstVisible = beforeIndex == 0 || (beforeIndex > 0 && !string.Equals(this.State.tabRects[beforeIndex - 1].Tab.Group, beforeGroup, StringComparison.OrdinalIgnoreCase));
            var header = this.State.tabGroupRects.FirstOrDefault(value => string.Equals(value.Group, beforeGroup, StringComparison.OrdinalIgnoreCase)).Rect;
            if (isFirstVisible && header.Width > 0 && header.Height > 0 && (drag.Drop.Ungroup || !string.Equals(drag.Tab.Group, beforeGroup, StringComparison.OrdinalIgnoreCase)))
            {
                rect = vertical
                    ? new SKRect(4, header.Top - 2, Math.Max(rect.Right, header.Right) + 2, rect.Bottom)
                    : new SKRect(header.Left - 2, rect.Top, rect.Right, rect.Bottom);
            }
        }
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

    private static bool IsGroupStart(TerminalTab[] tabs, int index)
        => tabs[index].Group is { } group && (index == 0 || !string.Equals(tabs[index - 1].Group, group, StringComparison.OrdinalIgnoreCase));

    private static bool IsGroupEnd(TerminalTab[] tabs, int index)
        => tabs[index].Group is { } group && (index + 1 >= tabs.Length || !string.Equals(tabs[index + 1].Group, group, StringComparison.OrdinalIgnoreCase));

    internal void RenderChrome(UiRenderContext context)
        => this.DrawTabs(context.Canvas, (int)context.Bounds.Width, (int)context.Bounds.Height, this.app.TabWidth(context.Bounds.Width));
}
