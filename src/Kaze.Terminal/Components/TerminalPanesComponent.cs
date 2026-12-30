namespace Kaze.Terminal;

using Kaze.Terminal.UI;
using Kaze.UI.Framework.Components;
using Kaze.Terminal.VT;
using Kaze.Workbench.UI;
using SkiaSharp;

internal sealed class TerminalPanesComponent(Application app) : TerminalUiComponent(app)
{
    public override UiElement Render() => Ui.Custom(this.RenderPanes);

    internal void DrawPane(SKCanvas canvas, TerminalPane pane, SKRect rect, TerminalTab tab)
    {
        if (pane.Session is null && pane.First is not null && pane.Second is not null)
        {
            var first = pane.First;
            var second = pane.Second;
            if (first.Hidden) { this.DrawPane(canvas, second, rect, tab); return; }
            if (second.Hidden) { this.DrawPane(canvas, first, rect, tab); return; }
            var layout = WorkbenchPanes.Split(rect, pane.Vertical, pane.Ratio, 6);
            var divider = layout.Divider;
            this.State.dividerRects.Add((pane, divider));
            this.State.paint.Color = divider.Contains(this.State.hover) ? this.State.Palette.Accent : this.State.Palette.Border; canvas.DrawRect(divider, this.State.paint);
            this.DrawPane(canvas, first, layout.First, tab);
            this.DrawPane(canvas, second, layout.Second, tab);
            return;
        }
        if (pane.Session is not { } session) return;
        this.State.paneRects.Add((pane, rect));
        var view = this.app.sessions.View(pane);
        var styled = this.app.config.UiStyle == TerminalUiStyle.WinUi3;
        var content = TerminalScrollBarGeometry.Content(rect, this.app.config.ShowMinimap);
        var dimensions = view.Size(content.Width, content.Height);
        session.Resize(dimensions.Columns, dimensions.Rows);
        this.app.sessions.Configure(session.Buffer);
        var search = this.app.sessions.Search(pane);
        view.SetMatches(search.Matches, search.Selected);
        if (this.State.hintsActive && ReferenceEquals(tab.Active, pane))
            view.SetHints(this.State.activeHints, this.State.hintInput);
        else
            view.SetHints([], string.Empty);
        var hyperlink = this.app.inputController.Mouse.HyperlinkHover(pane, content);
        var blinkEnabled = this.app.config.BlinkingCursor && session.Buffer.CursorBlinking;
        view.Draw(canvas, session.Buffer, content, new(this.State.Palette.Background, this.State.Palette.Foreground, this.State.Palette.Selection, this.State.Palette.Accent, this.State.AnsiColors()), ReferenceEquals(tab.Active, pane), !blinkEnabled || TerminalFrameScheduler.CursorVisible(this.State.frameTime), hyperlink);
        var scrollbar = TerminalScrollBarGeometry.Measure(session.Buffer, rect, this.app.config.ShowMinimap);
        this.State.scrollbars.Add((pane, scrollbar));
        var palette = this.State.Palette;
        var hovered = scrollbar.Contains(this.State.hover);
        TerminalScrollBarGeometry.Draw(canvas, session.Buffer, scrollbar, palette.Chrome, palette.Foreground, palette.Border, palette.Accent, hovered, ReferenceEquals(this.State.scrollPane, pane) && this.State.scrollDrag is not null, palette.Background);
        if (styled) TerminalChrome.Outline(canvas, TerminalChrome.Inset(rect, 2, 2), palette.Border, 8);
        var focus = this.State.PaneFocus(pane, ReferenceEquals(tab.Active, pane), TerminalUiState.Now);
        if (this.app.layout.Tabs.Count > 0 && tab.Panes().Count() > 1 && tab.Zoomed is null && focus < 1)
        {
            var background = this.State.Palette.Background;
            TerminalChrome.Surface(canvas, rect, background.WithAlpha((byte)Math.Round(background.Alpha * 65 / 255f * (1 - focus))), 0);
        }
    }

    internal void RenderPanes(UiRenderContext context)
    {
        if (this.app.layout.Active is not { } tab || tab.Root is not { } root) return;
        var bounds = context.Bounds;
        var tabWidth = this.app.TabWidth(bounds.Width);
        var fade = this.State.contentFade.Value;
        using var layer = fade < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * fade)) } : null;
        if (layer is not null) context.Canvas.SaveLayer(layer);
        var target = tab.Zoomed is { } zoomed && tab.Panes().Contains(zoomed) ? zoomed : root;
        this.DrawPane(context.Canvas, target, new SKRect(tabWidth, bounds.Y, bounds.Width, bounds.Y + bounds.Height), tab);
        if (layer is not null) context.Canvas.Restore();
    }
}
