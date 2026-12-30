namespace Kaze.Terminal.Tests;

using Kaze.Terminal.VT;

public sealed class TerminalFrameSchedulerTests
{
    [Fact]
    public void DirtyFramesAreCoalescedAndAllowHighRefreshDisplays()
    {
        var scheduler = new TerminalFrameScheduler();
        Assert.Equal(0, scheduler.Delay(1000, true, false, false));
        scheduler.Rendered(1000, false);
        Assert.Equal(TerminalFrameScheduler.IdleWait, scheduler.Delay(1000, false, false, false));
        Assert.Equal(TerminalFrameScheduler.FrameInterval, scheduler.Delay(1000, true, false, false));
        Assert.Equal(3, scheduler.Delay(1001, true, false, false));
        Assert.Equal(1, scheduler.Delay(1003, true, false, false));
        Assert.Equal(0, scheduler.Delay(1004, true, false, false));
        Assert.True(1000.0 / TerminalFrameScheduler.FrameInterval >= 240);
        scheduler.Rendered(1004, false);
        Assert.Equal(0, scheduler.Delay(1100, true, false, false));
        scheduler.Rendered(1100, false);
        Assert.Equal(TerminalFrameScheduler.IdleWait, scheduler.Delay(1100, false, false, false));
    }

    [Fact]
    public void CursorRedrawsOnlyWhenItsVisiblePhaseChanges()
    {
        var scheduler = new TerminalFrameScheduler();
        Assert.True(TerminalFrameScheduler.CursorVisible(1000));
        Assert.True(TerminalFrameScheduler.CursorVisible(1499));
        Assert.False(TerminalFrameScheduler.CursorVisible(1500));
        Assert.False(TerminalFrameScheduler.CursorVisible(1999));
        Assert.True(TerminalFrameScheduler.CursorVisible(2000));

        scheduler.Rendered(1000, true);
        Assert.Equal(500, scheduler.Delay(1000, false, false, true));
        Assert.Equal(400, scheduler.Delay(1100, false, false, true));
        Assert.Equal(1, scheduler.Delay(1499, false, false, true));
        Assert.Equal(0, scheduler.Delay(1500, false, false, true));
        scheduler.Rendered(1500, true);
        Assert.Equal(499, scheduler.Delay(1501, false, false, true));
        Assert.Equal(0, scheduler.Delay(2000, false, false, true));
        scheduler.Rendered(2000, true);
        Assert.Equal(TerminalFrameScheduler.IdleWait, scheduler.Delay(2000, false, false, false));
        scheduler.Rendered(2000, false);
        Assert.Equal(TerminalFrameScheduler.IdleWait, scheduler.Delay(2001, false, false, false));
    }

    [Fact]
    public void AnimationKeepsSchedulingUntilItFinishesAndHiddenWindowsDoNotRender()
    {
        var scheduler = new TerminalFrameScheduler();
        scheduler.Rendered(1000, false);
        Assert.Equal(TerminalFrameScheduler.IdleWait, scheduler.Delay(1000, true, true, true, false));
        Assert.Equal(TerminalFrameScheduler.FrameInterval, scheduler.Delay(1000, false, true, false));
        Assert.Equal(0, scheduler.Delay(1004, false, true, false));
        scheduler.Rendered(1004, false);
        Assert.Equal(TerminalFrameScheduler.FrameInterval, scheduler.Delay(1004, false, true, false));
        Assert.Equal(TerminalFrameScheduler.IdleWait, scheduler.Delay(1004, false, false, false));
    }

    [Fact]
    public void ApplicationInvalidationStillWakesQueuedActionsWithoutAnIdleRenderLoop()
    {
        using var application = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration { Bell = false });
        var tab = application.layout.Add(shell: "kaze-missing-shell");
        application.frames.Rendered(1000, false);
        application.dirty = 0;
        Assert.Equal(TerminalFrameScheduler.IdleWait, application.FrameDelay(1100));
        application.actions.Enqueue(() => tab.Title = "Remote action");
        application.Invalidate();
        Assert.Equal(0, application.FrameDelay(1100));
        tab.Active!.Session!.Buffer.Protocols.Ring();
        application.ProcessActions();
        Assert.Equal("Remote action", tab.Title);
        Assert.False(tab.Active.Session.Buffer.Protocols.Bell);
        application.dirty = 0;
        Assert.Equal(TerminalFrameScheduler.IdleWait, application.FrameDelay(1100));
    }

    [Fact]
    public void TerminalOutputStillInvalidatesWhenCursorBlinkingIsDisabled()
    {
        using var application = HeadlessWindow.Application(new LaunchOptions { Restore = false }, configuration: new TerminalConfiguration { BlinkingCursor = false });
        var tab = application.layout.Add(shell: "kaze-missing-shell");
        application.frames.Rendered(1000, false);
        application.dirty = 0;
        Assert.Equal(TerminalFrameScheduler.IdleWait, application.FrameDelay(1100));

        tab.Active!.Session!.Buffer.Write("output");

        Assert.Equal(0, application.FrameDelay(1100));
        Assert.Equal("output", tab.Active.Session.Buffer.GetText(0, 0).TrimEnd());
    }
}
