namespace Kaze.Terminal;

using Kaze.Terminal.UI;
using Kaze.UI.Framework.Components;
using SkiaSharp;

internal abstract class TerminalUiComponent(Application app) : Component
{
    protected readonly Application app = app;

    protected TerminalUiState State => this.app.State;

    protected void Text(SKCanvas canvas, string value, float x, float y, SKColor color, SKFont? font = null)
    {
        this.State.paint.Color = color;
        font ??= this.State.font;
        canvas.DrawText(value, x, y + this.State.TextOffset(font), SKTextAlign.Left, font, this.State.paint);
    }

    protected void Icon(SKCanvas canvas, TerminalIcon icon, float x, float y, float size, SKColor color)
        => TerminalChrome.Icon(canvas, icon, x, y, size, color);
}
