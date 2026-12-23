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

    protected void FitText(SKCanvas canvas, string value, float x, float y, float available, SKColor color, SKFont font)
    {
        if (available <= 0)
        {
            return;
        }
        using var fitted = FitFont(font, value, available);
        this.State.paint.Color = color;
        canvas.DrawText(value, x, y + this.State.TextOffset(font), SKTextAlign.Left, fitted ?? font, this.State.paint);
    }

    internal static SKFont? FitFont(SKFont font, string value, float available)
    {
        var width = font.MeasureText(value);
        if (available <= 0 || width <= available)
        {
            return null;
        }
        var fitted = new SKFont(font.Typeface, font.Size * available / width);
        while (fitted.Size > 1 && fitted.MeasureText(value) > available)
        {
            fitted.Size -= 0.1f;
        }
        return fitted;
    }

    protected void Icon(SKCanvas canvas, TerminalIcon icon, float x, float y, float size, SKColor color)
        => TerminalChrome.Icon(canvas, icon, x, y, size, color);
}
