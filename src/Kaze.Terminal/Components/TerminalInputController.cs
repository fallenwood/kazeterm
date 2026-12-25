namespace Kaze.Terminal;

using Silk.NET.Input;
using Kaze.Terminal.VT;

internal sealed class TerminalInputController(Application app) : TerminalApplicationPart(app)
{
    internal readonly TerminalMouseController Mouse = new(app);
    internal readonly TerminalKeyboardController Keyboard = new(app);

    internal void FocusDirection(TerminalTab tab, Key key)
    {
        if (tab.Active is not { } current) return;
        var origin = this.State.paneRects.FirstOrDefault(item => ReferenceEquals(item.Pane, current));
        if (origin.Rect.Width == 0) return;
        var horizontal = key is Key.Left or Key.Right;
        var sign = key is Key.Left or Key.Up ? -1 : 1;
        var centerX = origin.Rect.MidX; var centerY = origin.Rect.MidY;
        var candidates = this.State.paneRects.Where(item => !ReferenceEquals(item.Pane, current) && (horizontal ? sign * (item.Rect.MidX - centerX) > 1 : sign * (item.Rect.MidY - centerY) > 1)).ToList();
        if (candidates.Count == 0) return;
        var best = candidates.OrderBy(item => horizontal ? Math.Abs(item.Rect.MidY - centerY) * 3 + Math.Abs(item.Rect.MidX - centerX) : Math.Abs(item.Rect.MidX - centerX) * 3 + Math.Abs(item.Rect.MidY - centerY)).First();
        this.app.layout.Focus(tab, best.Pane);
    }
}
