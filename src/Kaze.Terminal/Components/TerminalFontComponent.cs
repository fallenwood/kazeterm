namespace Kaze.Terminal;

using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

internal sealed class TerminalFontComponent(Application app) : TerminalUiComponent(app)
{
    public override UiElement Render() => Ui.Custom(context =>
    {
        if (this.State.fontDropdownOpen && this.State.fontFieldHit.Width > 0)
            this.DrawFontOptions(context.Canvas, context.Bounds.ToSkRect(), this.State.Palette);
    });

    internal void DrawFontField(SKCanvas canvas, SKRect field, string label, string value, TerminalChromePalette palette)
    {
        var available = field.Width - 40;
        var text = this.State.settingField == label ? this.State.fontText : null;
        if (text is null) { this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, value == TerminalIds.System ? TerminalStrings.System : value, available), field.Left + 7, field.MidY + 6, palette.Foreground); return; }
        TerminalChrome.InputText(canvas, field, text, this.State.font, palette, 33, field.MidY + 6 + this.State.TextOffset(this.State.font));
    }

    internal void DrawFontOptions(SKCanvas canvas, SKRect bounds, TerminalChromePalette palette)
    {
        palette = TerminalChrome.PopupPalette(palette);
        var field = this.State.fontFieldHit;
        var count = Math.Max(1, Math.Min(8, this.State.fontSuggestions.Count));
        var rowHeight = this.RowHeight;
        var height = count * rowHeight + 6;
        var top = field.Bottom + 3 + height <= bounds.Bottom - 8 ? field.Bottom + 3 : Math.Max(bounds.Top + 4, field.Top - height - 3);
        count = Math.Min(count, (int)((bounds.Bottom - top - 6) / rowHeight));
        if (count <= 0) return;
        this.State.fontOptionOffset = TerminalFontOptions.ScrollTo(this.State.fontOptionIndex, this.State.fontOptionOffset, count, this.State.fontSuggestions.Count);
        this.State.fontDropdownRect = new SKRect(field.Left, top, field.Right, top + count * rowHeight + 6);
        using var shadow = new SKPaint { IsAntialias = true, ImageFilter = SKImageFilter.CreateDropShadow(0, 3, 7, 7, SKColors.Black.WithAlpha(125)), Color = palette.Chrome };
        canvas.DrawRoundRect(this.State.fontDropdownRect, 5, 5, shadow);
        TerminalChrome.Surface(canvas, this.State.fontDropdownRect, palette.Chrome, TerminalChrome.StyleRadius(palette, 5));
        TerminalChrome.Outline(canvas, this.State.fontDropdownRect, palette.Border, TerminalChrome.StyleRadius(palette, 5));
        if (this.State.fontSuggestions.Count == 0)
        {
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, TerminalStrings.NoMatchingFonts, field.Width - 20), field.Left + 10, top + 22, palette.Muted, this.State.smallFont);
            return;
        }
        for (var index = 0; index < count; index++)
        {
            var option = this.State.fontOptionOffset + index;
            var name = this.State.fontSuggestions[option];
            var row = new SKRect(field.Left + 3, top + 3 + index * rowHeight, field.Right - 3, top + 3 + (index + 1) * rowHeight);
            this.State.fontOptionRects.Add((name, row));
            if (option == this.State.fontOptionIndex || row.Contains(this.State.hover)) TerminalChrome.Surface(canvas, row, palette.Hover, TerminalChrome.StyleRadius(palette, 4));
            this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, name == TerminalIds.System ? TerminalStrings.System : name, row.Width - 14), row.Left + 7, row.MidY + 6, option == this.State.fontOptionIndex ? palette.Accent : palette.Foreground);
        }
    }

    internal int RowHeight => (int)Math.Max(28, this.State.font.Size + 10);

    internal void FocusFont(bool dropdown = true) => this.FocusFont(TerminalIds.FontFamily, dropdown);

    internal void FocusFont(string field, bool dropdown = true)
    {
        if (this.State.settingField == field) return;
        if (this.State.settingField is not null && !this.app.ui.Settings.FinishField()) return;
        this.State.settingsSearch = false;
        this.State.settingField = field;
        this.State.settingValue = field == TerminalIds.UiFontFamily ? this.app.config.UiFontFamily ?? TerminalStrings.System : this.app.config.FontFamily ?? TerminalConfiguration.DefaultFontFamily;
        this.State.settingsOriginal = this.State.settingValue;
        this.State.fontText = new TerminalTextInput(this.State.settingValue, true);
        if (this.State.fontOptions.Count == 0) this.State.fontOptions = TerminalFontOptions.Installed();
        this.State.fontFieldLabel = field;
        if (this.State.settingsFieldRects.TryGetValue(field, out var rect)) this.State.fontFieldHit = rect;
        if (dropdown) this.RefreshFonts();
    }

    internal void RefreshFonts(string? query = null)
    {
        this.State.fontSuggestions = TerminalFontOptions.Filter(this.State.fontOptions, query ?? "");
        this.State.fontOptionIndex = query is null || query.Length == 0 ? 0 : -1;
        var family = this.State.settingField == TerminalIds.UiFontFamily ? this.app.config.UiFontFamily : this.app.config.FontFamily;
        if (query is null && family is { } current)
        {
            var index = this.State.fontSuggestions.ToList().FindIndex(value => value.Equals(current, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) this.State.fontOptionIndex = index;
        }
        if (query is { Length: > 0 } && this.State.fontSuggestions.Count > 0) this.State.fontOptionIndex = 0;
        this.State.fontOptionOffset = TerminalFontOptions.ScrollTo(this.State.fontOptionIndex, 0, 8, this.State.fontSuggestions.Count);
        this.State.fontDropdownOpen = true;
    }

    internal void SelectFont(string value)
    {
        this.State.fontText = new TerminalTextInput(value);
        this.State.settingValue = value;
        this.FinishFontEditing(true);
    }

    internal void FinishFontEditing(bool apply)
    {
        if (apply && !this.app.ui.Settings.ApplySetting()) return;
        this.State.settingField = null;
        this.State.fontDropdownOpen = false;
        this.app.Invalidate();
    }

    internal void FontKey(Key key, bool control, bool shift, IKeyboard keyboard)
    {
        var changed = false;
        if (control && key == Key.A) this.State.fontText.SelectAll();
        else if (control && key == Key.V) { this.State.fontText.Insert(TerminalClipboard.Read(keyboard, this.app.window.Handle) ?? ""); changed = true; }
        else if (key == Key.Backspace) { this.State.fontText.Backspace(); changed = true; }
        else if (key == Key.Delete) { this.State.fontText.Delete(); changed = true; }
        else if (key == Key.Left) this.State.fontText.Move(false, shift);
        else if (key == Key.Right) this.State.fontText.Move(true, shift);
        else if (key == Key.Home) this.State.fontText.Home(shift);
        else if (key == Key.End) this.State.fontText.End(shift);
        else if (key == Key.Up || key == Key.Down)
        {
            if (!this.State.fontDropdownOpen) this.RefreshFonts();
            if (this.State.fontSuggestions.Count > 0)
            {
                var count = this.State.fontSuggestions.Count;
                this.State.fontOptionIndex = this.State.fontOptionIndex < 0 ? (key == Key.Down ? 0 : count - 1) : (this.State.fontOptionIndex + (key == Key.Down ? 1 : count - 1)) % count;
                this.State.fontOptionOffset = TerminalFontOptions.ScrollTo(this.State.fontOptionIndex, this.State.fontOptionOffset, 8, count);
            }
        }
        else if (key == Key.Enter || key == Key.KeypadEnter)
        {
            if (this.State.fontDropdownOpen && this.State.fontOptionIndex >= 0 && this.State.fontOptionIndex < this.State.fontSuggestions.Count)
                this.SelectFont(this.State.fontSuggestions[this.State.fontOptionIndex]);
            else this.FinishFontEditing(true);
        }
        if (changed) { this.State.settingValue = this.State.fontText.Value; this.RefreshFonts(this.State.settingValue); }
    }
}
