namespace Kaze.Terminal;

using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

internal sealed class TerminalOverlayComponent(Application app) : TerminalUiComponent(app)
{
    private string? previousOverlay;
    private bool closeApplyFocused = true;

    public override UiElement Render() => Ui.Custom(this.RenderOverlay);

    internal void RenderOverlay(UiRenderContext context) => this.DrawOverlay(context.Canvas, (int)context.Bounds.Width, (int)context.Bounds.Height);

    internal void DrawOverlay(SKCanvas canvas, int width, int height)
    {
        if (this.State.overlay == TerminalIds.CommandPalette)
        {
            this.DrawCommandPalette(canvas, width, height);
            return;
        }
        var palette = TerminalChrome.PopupPalette(this.State.Palette);
        var close = this.State.overlay == TerminalIds.CloseWindow;
        const float cardInset = 20;
        TerminalChrome.Surface(canvas, new SKRect(0, 0, width, height), SKColors.Black.WithAlpha(125), 0);
        var cardWidth = Math.Min(420, width - 32);
        var card = new SKRect((width - cardWidth) / 2, height / 2f - 90, (width + cardWidth) / 2, height / 2f + 90);
        var radius = palette.Style == TerminalUiStyle.WinUi3 ? 12 : 8;
        TerminalChrome.Surface(canvas, card, palette.Chrome, radius); TerminalChrome.Outline(canvas, card, palette.Border, radius);
        this.Text(canvas, this.State.overlay == TerminalIds.About ? TerminalStrings.ApplicationName : TerminalStrings.Label(this.State.overlay ?? ""), card.Left + cardInset, card.Top + 34, palette.Foreground);
        if (close)
        {
            this.FitText(canvas, TerminalStrings.CloseWindowDescription, card.Left + cardInset, card.Top + 65, cardWidth - cardInset * 2, palette.Foreground, this.State.font);
        }
        else if (this.State.overlay == TerminalIds.About) { this.Text(canvas, TerminalStrings.AboutDescription, card.Left + cardInset, card.Top + 65, palette.Muted); this.Text(canvas, TerminalStrings.AboutFeatures, card.Left + cardInset, card.Top + 89, palette.Muted, this.State.smallFont); }
        else
        {
            var input = new SKRect(card.Left + cardInset, card.Top + 57, card.Right - cardInset, card.Top + 94);
            var hovered = input.Contains(this.State.hover);
            var pressed = this.State.Pressed(input);
            this.State.overlayRects.Add((TerminalIds.Input, input));
            TerminalChrome.Surface(canvas, input, pressed ? palette.Active : hovered ? palette.Hover : palette.Background, TerminalChrome.StyleRadius(palette, 4));
            TerminalChrome.Outline(canvas, input, TerminalChrome.SettingsFieldBorder(palette, focused: true, hovered: hovered), TerminalChrome.StyleRadius(palette, 4));
            if (this.Input() is { } text) TerminalChrome.InputText(canvas, input, text, this.State.font, palette, caretWhenSelected: true);
        }
        var action = close ? TerminalStrings.CloseWindow : TerminalStrings.Ok;
        var applyWidth = TerminalChrome.ButtonWidth(this.State.font, action, close ? 110 : 70);
        var cancelWidth = TerminalChrome.ButtonWidth(this.State.font, TerminalStrings.Cancel);
        var buttonTop = card.Bottom - 15 - TerminalChrome.ButtonHeight;
        var apply = new SKRect(card.Right - cardInset - applyWidth, buttonTop, card.Right - cardInset, buttonTop + TerminalChrome.ButtonHeight);
        var cancel = new SKRect(apply.Left - TerminalChrome.ButtonGap - cancelWidth, buttonTop, apply.Left - TerminalChrome.ButtonGap, buttonTop + TerminalChrome.ButtonHeight);
        this.State.overlayRects.Add((TerminalIds.Cancel, cancel)); this.State.overlayRects.Add((TerminalIds.Apply, apply));
        TerminalChrome.TextButton(canvas, cancel, TerminalStrings.Cancel, this.State.font, palette, hovered: cancel.Contains(this.State.hover), pressed: this.State.Pressed(cancel), focused: close && !this.closeApplyFocused);
        TerminalChrome.TextButton(canvas, apply, action, this.State.font, palette, primary: true, hovered: apply.Contains(this.State.hover), pressed: this.State.Pressed(apply), focused: close && this.closeApplyFocused);
    }

    internal void ConfirmClose()
    {
        if (this.State.overlay == TerminalIds.CloseWindow) return;
        this.previousOverlay = this.State.overlay;
        this.closeApplyFocused = true;
        this.State.overlay = TerminalIds.CloseWindow;
        this.app.inputController.Keyboard.StopRepeat();
        this.app.Invalidate();
    }

    internal void DismissClose()
    {
        if (this.State.overlay != TerminalIds.CloseWindow) return;
        this.State.overlay = null;
        this.previousOverlay = null;
    }

    internal void RenameTab(TerminalTab tab)
    {
        this.State.contextTab = tab;
        this.State.contextGroup = null;
        this.Open(TerminalIds.RenameTab, TerminalIds.TabTitle, tab.DisplayTitle);
    }

    internal void RenameGroup(string group)
    {
        this.State.contextTab = null;
        this.State.contextGroup = group;
        this.Open(TerminalIds.RenameGroup, TerminalIds.RenameGroup, group);
    }

    private void Open(string overlay, string field, string value)
    {
        this.State.overlay = overlay;
        this.State.settingField = field;
        this.State.settingValue = this.State.settingsOriginal = value;
        this.State.overlayText = new TerminalTextInput(value, true);
        this.State.overlayInputDragging = false;
        this.app.Invalidate();
    }

    internal void OpenCommandPalette()
    {
        this.State.menu = null;
        this.State.overlay = TerminalIds.CommandPalette;
        this.State.paletteQuery = string.Empty;
        this.State.paletteIndex = 0;
        this.State.paletteRects.Clear();
        this.State.overlayText = new TerminalTextInput(string.Empty);
        this.State.overlayInputDragging = false;
        this.app.Invalidate();
    }

    internal List<(string Action, string Label, string Shortcut)> FilteredCommands(string query)
    {
        var results = new List<(string Action, string Label, string Shortcut, int Score)>();
        var q = (query ?? string.Empty).Trim();
        foreach (var entry in TerminalKeyBindings.Defaults)
        {
            var action = entry.Key;
            var label = TerminalStrings.Label(action);
            var shortcut = this.app.config.KeyBindings.TryGetValue(action, out var bound) ? bound : entry.Value;
            if (q.Length == 0)
            {
                results.Add((action, label, shortcut, 0));
                continue;
            }
            var score = FuzzyScore(label, q);
            if (score < 0) score = FuzzyScore(action, q);
            if (score >= 0) results.Add((action, label, shortcut, score));
        }
        results.Sort(static (a, b) => a.Score != b.Score ? a.Score.CompareTo(b.Score) : string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
        var list = new List<(string Action, string Label, string Shortcut)>(results.Count);
        foreach (var item in results) list.Add((item.Action, item.Label, item.Shortcut));
        return list;
    }

    internal static int FuzzyScore(string text, string query)
    {
        var exact = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (exact >= 0) return exact;
        var qi = 0;
        var gaps = 0;
        var last = -1;
        for (var ti = 0; ti < text.Length && qi < query.Length; ti++)
        {
            if (char.ToLowerInvariant(text[ti]) == char.ToLowerInvariant(query[qi]))
            {
                if (last >= 0) gaps += ti - last - 1;
                last = ti;
                qi++;
            }
        }
        return qi == query.Length ? 100 + gaps : -1;
    }

    private void DrawCommandPalette(SKCanvas canvas, int width, int height)
    {
        var palette = TerminalChrome.PopupPalette(this.State.Palette);
        const float cardInset = 14;
        const float rowHeight = 32;
        const int maxVisible = 8;
        this.State.paletteRects.Clear();
        TerminalChrome.Surface(canvas, new SKRect(0, 0, width, height), SKColors.Black.WithAlpha(110), 0);
        var items = this.FilteredCommands(this.State.paletteQuery);
        var visibleCount = Math.Min(maxVisible, items.Count);
        var cardWidth = Math.Min(520, Math.Max(280, width - 48));
        var cardHeight = 68f + Math.Max(1, visibleCount) * rowHeight + 12f;
        var top = Math.Max(48f, height * 0.14f);
        var card = new SKRect((width - cardWidth) / 2f, top, (width + cardWidth) / 2f, Math.Min(height - 24f, top + cardHeight));
        var radius = palette.Style == TerminalUiStyle.WinUi3 ? 12 : 8;
        TerminalChrome.Surface(canvas, card, palette.Chrome, radius);
        TerminalChrome.Outline(canvas, card, palette.Border, radius);
        this.State.overlayRects.Add((TerminalIds.CommandPalette, card));

        var input = new SKRect(card.Left + cardInset, card.Top + 14, card.Right - cardInset, card.Top + 50);
        this.State.overlayRects.Add((TerminalIds.Input, input));
        TerminalChrome.Surface(canvas, input, palette.Background, TerminalChrome.StyleRadius(palette, 4));
        TerminalChrome.Outline(canvas, input, TerminalChrome.SettingsFieldBorder(palette, focused: true, hovered: input.Contains(this.State.hover)), TerminalChrome.StyleRadius(palette, 4));
        if (this.Input() is { } text) TerminalChrome.InputText(canvas, input, text, this.State.font, palette, caretWhenSelected: true);

        if (items.Count == 0)
        {
            this.Text(canvas, TerminalStrings.NoMatches, card.Left + cardInset + 4, input.Bottom + 24, palette.Muted, this.State.smallFont);
            return;
        }
        this.State.paletteIndex = Math.Clamp(this.State.paletteIndex, 0, items.Count - 1);
        var scroll = Math.Max(0, this.State.paletteIndex - maxVisible + 1);
        for (var i = 0; i < visibleCount && scroll + i < items.Count; i++)
        {
            var idx = scroll + i;
            var item = items[idx];
            var rowRect = new SKRect(card.Left + 8, input.Bottom + 8 + i * rowHeight, card.Right - 8, input.Bottom + 8 + (i + 1) * rowHeight - 2);
            this.State.paletteRects.Add((item.Action, item.Label, item.Shortcut, rowRect));
            var selected = idx == this.State.paletteIndex;
            var hovered = rowRect.Contains(this.State.hover);
            if (selected || hovered)
                TerminalChrome.Surface(canvas, rowRect, selected ? palette.Active : palette.Hover, TerminalChrome.StyleRadius(palette, 4));
            this.Text(canvas, item.Label, rowRect.Left + 10, rowRect.Top + 21, palette.Foreground, this.State.font);
            if (!string.IsNullOrEmpty(item.Shortcut))
            {
                var sw = this.State.smallFont.MeasureText(item.Shortcut);
                this.Text(canvas, item.Shortcut, rowRect.Right - 10 - sw, rowRect.Top + 20, palette.Muted, this.State.smallFont);
            }
        }
    }

    internal TerminalTextInput? Input()
    {
        if (this.State.overlay == TerminalIds.CommandPalette)
        {
            if (this.State.overlayText is null || this.State.overlayText.Value != this.State.paletteQuery)
                this.State.overlayText = new TerminalTextInput(this.State.paletteQuery);
            return this.State.overlayText;
        }
        if (this.State.overlay is not (TerminalIds.RenameTab or TerminalIds.RenameGroup) || this.State.settingField is not (TerminalIds.TabTitle or TerminalIds.RenameGroup)) return null;
        if (this.State.overlayText is null || this.State.overlayText.Value != this.State.settingValue) this.State.overlayText = new TerminalTextInput(this.State.settingValue);
        return this.State.overlayText;
    }

    internal void Type(string value)
    {
        if (this.Input() is not { } input) return;
        input.Insert(value);
        if (this.State.overlay == TerminalIds.CommandPalette)
        {
            this.State.paletteQuery = input.Value;
            this.State.paletteIndex = 0;
        }
        else this.State.settingValue = input.Value;
        this.app.Invalidate();
    }

    internal void HandleKey(IKeyboard keyboard, Key key, bool control, bool shift)
    {
        if (this.State.overlay == TerminalIds.CloseWindow)
        {
            if (key == Key.Escape) this.Cancel();
            else if (key is Key.Enter or Key.KeypadEnter)
            {
                if (this.closeApplyFocused) this.Apply();
                else this.Cancel();
            }
            else if (key is Key.Tab or Key.Left or Key.Right)
            {
                this.closeApplyFocused = key == Key.Tab ? !this.closeApplyFocused : key == Key.Right;
                this.app.Invalidate();
            }
            return;
        }
        if (this.State.overlay == TerminalIds.CommandPalette)
        {
            var items = this.FilteredCommands(this.State.paletteQuery);
            if (key == Key.Down && items.Count > 0) { this.State.paletteIndex = (this.State.paletteIndex + 1) % items.Count; this.app.Invalidate(); return; }
            if (key == Key.Up && items.Count > 0) { this.State.paletteIndex = (this.State.paletteIndex - 1 + items.Count) % items.Count; this.app.Invalidate(); return; }
            if (key is Key.Enter or Key.KeypadEnter)
            {
                if (items.Count > 0)
                {
                    var chosen = items[Math.Clamp(this.State.paletteIndex, 0, items.Count - 1)].Action;
                    this.Cancel();
                    this.app.inputController.Keyboard.ExecuteAction(chosen);
                }
                else this.Cancel();
                this.app.Invalidate();
                return;
            }
        }
        if (this.Input() is not { } input) return;
        if (control && key == Key.A) input.SelectAll();
        else if (control && key == Key.C) { if (input.HasSelection) TerminalClipboard.Write(keyboard, input.Value[input.SelectionStart..input.SelectionEnd]); }
        else if (control && key == Key.X)
        {
            if (input.HasSelection) { TerminalClipboard.Write(keyboard, input.Value[input.SelectionStart..input.SelectionEnd]); input.Insert(string.Empty); }
        }
        else if (control && key == Key.V) input.Insert(TerminalClipboard.Read(keyboard, this.app.window.Handle) ?? "");
        else if (key == Key.Backspace) input.Backspace();
        else if (key == Key.Delete) input.Delete();
        else if (key == Key.Left) input.Move(false, shift);
        else if (key == Key.Right) input.Move(true, shift);
        else if (key == Key.Home) input.Home(shift);
        else if (key == Key.End) input.End(shift);
        else if (key is Key.Enter or Key.KeypadEnter) this.Apply();
        if (this.State.overlay == TerminalIds.CommandPalette)
        {
            this.State.paletteQuery = input.Value;
            this.State.paletteIndex = 0;
        }
        else this.State.settingValue = input.Value;
        this.app.Invalidate();
    }

    internal void CaretAt(SKPoint point, bool select = false, bool word = false)
    {
        if (this.Input() is not { } input) return;
        var rect = this.State.overlayRects.FirstOrDefault(value => value.Label == TerminalIds.Input).Rect;
        if (rect.Width <= 0) return;
        input.SetCaretAt(point.X - rect.Left - 7, value => this.State.font.MeasureText(value), rect.Width - 14, select);
        if (word) input.SelectWord();
        this.app.Invalidate();
    }

    internal void Apply()
    {
        if (this.State.overlay == TerminalIds.CloseWindow)
        {
            this.app.CloseWithoutConfirmation();
            return;
        }
        if (!this.app.ui.Settings.ApplySetting()) return;
        this.State.overlay = null;
        this.State.settingField = null;
        this.State.overlayText = null;
        this.State.overlayInputDragging = false;
    }

    internal void Cancel()
    {
        if (this.State.overlay == TerminalIds.CloseWindow)
        {
            this.State.overlay = this.previousOverlay;
            this.previousOverlay = null;
            this.app.Invalidate();
            return;
        }
        if (this.State.overlay == TerminalIds.RenameGroup && this.State.error == TerminalStrings.InvalidGroupName) this.State.error = null;
        this.State.overlay = null;
        this.State.settingField = null;
        this.State.contextTab = null;
        this.State.contextGroup = null;
        this.State.overlayText = null;
        this.State.overlayInputDragging = false;
    }
}
