namespace Kaze.Terminal;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

internal sealed class TerminalSearchComponent(Application app) : TerminalUiComponent(app)
{
    public override UiElement Render() => Ui.Custom(this.RenderSearch);

    internal void RenderSearch(UiRenderContext context)
        => this.DrawSearch(context.Canvas, this.app.TabWidth(context.Bounds.Width), TerminalChrome.TitleHeight, (int)context.Bounds.Width);

    internal void DrawSearch(SKCanvas canvas, float left, float top, int width)
    {
        var palette = this.State.Palette;
        this.State.searchRects.Clear();
        var cardWidth = Math.Min(480, width - left - 18);
        if (cardWidth < 120) return;
        if (!this.State.searchPositioned) { this.State.searchPosition = new SKPoint(width - cardWidth - 12, top + 8); this.State.searchPositioned = true; }
        this.State.searchPosition = new SKPoint(Math.Clamp(this.State.searchPosition.X, left + 8, width - cardWidth - 8), Math.Clamp(this.State.searchPosition.Y, top + 6, this.app.LayoutHeight - 58));
        var x = this.State.searchPosition.X; var y = this.State.searchPosition.Y;
        this.State.searchCard = new SKRect(x, y, x + cardWidth, y + 44);
        using var shadow = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(95), ImageFilter = SKImageFilter.CreateDropShadow(0, 3, 7, 7, SKColors.Black.WithAlpha(130)) };
        canvas.DrawRoundRect(this.State.searchCard, 7, 7, shadow);
        TerminalChrome.Surface(canvas, this.State.searchCard, palette.Chrome, TerminalChrome.StyleRadius(palette, 7));
        TerminalChrome.Outline(canvas, this.State.searchCard, palette.Border, TerminalChrome.StyleRadius(palette, 7));
        this.Icon(canvas, TerminalIcon.Search, x + 9, y + 14, 16, palette.Muted);
        this.State.inputHit = new SKRect(x + 34, y + 6, x + Math.Min(cardWidth - 35, Math.Max(60, cardWidth - (cardWidth >= 350 ? 224 : 98))), y + 38);
        if (this.State.searchFocused) TerminalChrome.Outline(canvas, this.State.inputHit, palette.Accent, 4);
        var search = this.app.layout.Active?.Active is { } pane ? this.app.sessions.Search(pane) : null;
        this.Text(canvas, TerminalChrome.Ellipsis(this.State.font, search?.Query.Length > 0 ? search.Query : TerminalStrings.SearchPlaceholder, this.State.inputHit.Width - 14), this.State.inputHit.Left + 7, y + 28, search?.Query.Length > 0 ? palette.Foreground : palette.Muted);
        if (search is not null)
        {
            if (cardWidth >= 350)
            {
                var pos = this.State.inputHit.Right + 3;
                void Option(string label, string text, bool selected)
                {
                    var rect = new SKRect(pos, y + 8, pos + 25, y + 36);
                    this.State.searchRects.Add((label, rect));
                    var hovered = rect.Contains(this.State.hover);
                    var colors = selected ? TerminalChrome.ButtonColors(palette, primary: true, hovered: hovered, pressed: this.State.Pressed(rect))
                        : TerminalChrome.SubtleButtonColors(palette, hovered, this.State.Pressed(rect));
                    TerminalChrome.TextButton(canvas, rect, text, this.State.smallFont, palette, primary: selected, hovered: hovered, pressed: this.State.Pressed(rect), subtle: !selected, foreground: selected || hovered ? colors.Foreground : TerminalChrome.ControlForeground(palette, palette.Chrome, 4.5), radius: 4, inset: 4);
                    pos += 28;
                }
                Option(TerminalIds.Case, "Aa", search.MatchCase); Option(TerminalIds.Word, "W", search.WholeWord); Option(TerminalIds.Regex, ".*", search.RegexMode);
                var count = search.Matches.Count == 0 ? "0" : $"{(search.Selected < 0 ? 1 : search.Selected + 1)}/{search.Matches.Count}";
                this.Text(canvas, TerminalChrome.Ellipsis(this.State.smallFont, count, 34), pos + 2, y + 27, palette.Muted, this.State.smallFont);
            }
            if (cardWidth >= 240)
            {
                var pos = x + cardWidth - 101;
                foreach (var (label, icon) in new[] { (TerminalIds.Previous, TerminalIcon.ArrowUp), (TerminalIds.Next, TerminalIcon.ArrowDown) })
                {
                    var rect = new SKRect(pos, y + 8, pos + 25, y + 36);
                    this.State.searchRects.Add((label, rect));
                    var hovered = rect.Contains(this.State.hover);
                    var colors = TerminalChrome.SubtleButtonColors(palette, hovered, this.State.Pressed(rect));
                    TerminalChrome.Button(canvas, rect, colors, 4);
                    this.Icon(canvas, icon, pos + 6, y + 15, 13, hovered ? colors.Foreground : TerminalChrome.ControlForeground(palette, palette.Chrome)); pos += 28;
                }
            }
        }
        this.State.closeHit = new SKRect(x + cardWidth - 30, y + 6, x + cardWidth - 3, y + 38);
        this.State.searchRects.Add((TerminalIds.Close, this.State.closeHit));
        var closeHovered = this.State.closeHit.Contains(this.State.hover);
        var closeColors = TerminalChrome.SubtleButtonColors(palette, closeHovered, this.State.Pressed(this.State.closeHit));
        TerminalChrome.Button(canvas, this.State.closeHit, closeColors, 4);
        this.Icon(canvas, TerminalIcon.Close, this.State.closeHit.Left + 6, y + 14, 15, closeHovered ? closeColors.Foreground : TerminalChrome.ControlForeground(palette, palette.Chrome));
    }

    internal void ToggleSearch() { this.State.searchVisible = !this.State.searchVisible; this.State.searchFocused = this.State.searchVisible; this.app.Invalidate(); }

    internal void SearchNext(bool backwards = false)
    {
        if (this.app.layout.Active?.Active is not { } pane || pane.Session is not { } session) return;
        var search = this.app.sessions.Search(pane);
        search.Find(session.Buffer);
        if (search.Next(backwards) is { } match)
        {
            if (match.Row < 0) session.Buffer.ScrollTo(-match.Row);
            else session.Buffer.ScrollTo(0);
        }
        this.app.sessions.View(pane).SetMatches(search.Matches, search.Selected);
        this.app.Invalidate();
    }
}
