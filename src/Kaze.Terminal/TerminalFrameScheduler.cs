namespace Kaze.Terminal;

internal sealed class TerminalFrameScheduler
{
    internal const int FrameInterval = 34;
    internal const int CursorInterval = 500;
    internal const int IdleWait = 1000;
    private long lastFrame = long.MinValue;
    private bool? lastCursor;

    internal static bool CursorVisible(long now) => now % (CursorInterval * 2) < CursorInterval;

    internal int Delay(long now, bool dirty, bool animating, bool cursor, bool visible = true)
    {
        if (!visible)
        {
            return IdleWait;
        }

        var elapsed = this.lastFrame == long.MinValue ? FrameInterval : now - this.lastFrame;
        var frameDelay = (int)Math.Clamp(FrameInterval - elapsed, 0, FrameInterval);
        var cursorChanged = cursor && this.lastCursor != CursorVisible(now);
        if (dirty || animating || cursorChanged)
        {
            return frameDelay;
        }

        return cursor ? (int)Math.Min(CursorInterval - now % CursorInterval, IdleWait) : IdleWait;
    }

    internal void Rendered(long now, bool cursor)
    {
        this.lastFrame = now;
        this.lastCursor = cursor ? CursorVisible(now) : null;
    }
}
