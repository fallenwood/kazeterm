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
        var palette = this.State.Palette;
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

    internal TerminalTextInput? Input()
    {
        if (this.State.overlay is not (TerminalIds.RenameTab or TerminalIds.RenameGroup) || this.State.settingField is not (TerminalIds.TabTitle or TerminalIds.RenameGroup)) return null;
        if (this.State.overlayText is null || this.State.overlayText.Value != this.State.settingValue) this.State.overlayText = new TerminalTextInput(this.State.settingValue);
        return this.State.overlayText;
    }

    internal void Type(string value)
    {
        if (this.Input() is not { } input) return;
        input.Insert(value);
        this.State.settingValue = input.Value;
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
        this.State.settingValue = input.Value;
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
