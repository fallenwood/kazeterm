namespace Kaze.Terminal;

using Kaze.Terminal.UI;
using Kaze.UI.Framework.Components;

internal sealed class TerminalStatusComponent(Application app, bool keyDebug = false) : TerminalUiComponent(app)
{
    public override UiElement Render() => Ui.Custom(keyDebug ? this.RenderKeyDebug : this.RenderError);

    internal void RenderError(UiRenderContext context)
    {
        if (this.State.error is { } error) this.Text(context.Canvas, TerminalChrome.Ellipsis(this.State.font, error, context.Bounds.Width - 24), 12, context.Bounds.Height - 12, this.State.Palette.Error);
    }

    internal void RenderKeyDebug(UiRenderContext context)
    {
        if (this.State.debugKey is { } key) this.Text(context.Canvas, key, context.Bounds.Width - 190, context.Bounds.Height - 12, this.State.Palette.Accent);
    }
}
