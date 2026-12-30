namespace Kaze.Terminal;

using Kaze.Terminal.VT;
using SkiaSharp;

internal enum TerminalTabDropKind { None, Before, After, Group, End, NewWindow }

internal readonly record struct TerminalTabDrop(TerminalTabDropKind Kind, TerminalTab? Tab = null, bool After = false, bool Ungroup = false);

internal sealed class TerminalTabDrag(Application source, TerminalTab tab, SKPoint origin)
{
    internal Application Source { get; } = source;
    internal TerminalTab Tab { get; } = tab;
    internal SKPoint Origin { get; } = origin;
    internal SKPoint Point { get; set; } = origin;
    internal bool Started { get; set; }
    internal Application? Target { get; set; }
    internal TerminalTabDrop Drop { get; set; }
    internal long LastScroll { get; set; }
}
