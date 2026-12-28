namespace Kaze.Terminal.Tests;

using System.Runtime.InteropServices;

public sealed class WindowsTrayNotificationsTests
{
    [Fact]
    public void NotificationUsesTheOwningWindowAndApplicationIconAndPreservesTheTitleAndMessage()
    {
        var calls = new List<(uint Command, WindowsTrayNotifications.NotificationData Data)>();
        using var notifications = new WindowsTrayNotifications(42, "Kazeterm", (uint command, ref WindowsTrayNotifications.NotificationData data) =>
        {
            calls.Add((command, data));
            return true;
        }, 123);

        Assert.True(notifications.Show("cargo", "Build done", 100));
        Assert.Equal(new[] { WindowsTrayNotifications.Add, WindowsTrayNotifications.SetVersion }, calls.Select(call => call.Command));
        var data = calls[0].Data;
        Assert.Equal(Marshal.SizeOf<WindowsTrayNotifications.NotificationData>(), data.Size);
        Assert.Equal(42, data.Owner);
        Assert.Equal(123, data.Icon);
        Assert.Equal("Kazeterm", data.Tooltip);
        Assert.Equal("cargo", data.Title);
        Assert.Equal("Build done", data.Message);
        Assert.Equal(WindowsTrayNotifications.Icon | WindowsTrayNotifications.Tip | WindowsTrayNotifications.State | WindowsTrayNotifications.Info, data.Flags);
        Assert.Equal(WindowsTrayNotifications.Hidden, data.State);
        Assert.Equal(WindowsTrayNotifications.Hidden, data.StateMask);
        Assert.Equal(WindowsTrayNotifications.NoBalloonIcon, data.InfoFlags);
        Assert.Equal(0, data.BalloonIcon);
        Assert.Equal(WindowsTrayNotifications.DisplayTime, (int)data.Timeout);
        Assert.Equal(4u, calls[1].Data.Timeout);
        Assert.Equal(0u, calls[1].Data.Flags);

        Assert.True(notifications.Show("Kazeterm", "Terminal bell", 200));
        Assert.Equal(WindowsTrayNotifications.Modify, calls[2].Command);
        Assert.Equal("Kazeterm", calls[2].Data.Title);
        Assert.Equal("Terminal bell", calls[2].Data.Message);
        Assert.Equal(data.Flags, calls[2].Data.Flags);
        Assert.Equal(WindowsTrayNotifications.Hidden, calls[2].Data.State);
        Assert.Equal(WindowsTrayNotifications.NoBalloonIcon, calls[2].Data.InfoFlags);
    }

    [Fact]
    public void TemporaryIconIsRemovedAfterTheLastNotificationAndOnDispose()
    {
        var calls = new List<(uint Command, WindowsTrayNotifications.NotificationData Data)>();
        var notifications = new WindowsTrayNotifications(42, "Kazeterm", (uint command, ref WindowsTrayNotifications.NotificationData data) =>
        {
            calls.Add((command, data));
            return true;
        }, 123);

        Assert.Equal(int.MaxValue, notifications.Delay(0));
        Assert.True(notifications.Show("title", "message", 100));
        Assert.Equal(WindowsTrayNotifications.IconTime, notifications.Delay(100));
        notifications.Update(100 + WindowsTrayNotifications.IconTime - 1);
        Assert.Equal(1, notifications.Delay(100 + WindowsTrayNotifications.IconTime - 1));
        Assert.DoesNotContain(calls, call => call.Command == WindowsTrayNotifications.Delete);
        Assert.True(notifications.Show("next", "message", 200));
        notifications.Update(100 + WindowsTrayNotifications.IconTime);
        Assert.DoesNotContain(calls, call => call.Command == WindowsTrayNotifications.Delete);
        notifications.Update(200 + WindowsTrayNotifications.IconTime);
        Assert.Equal(WindowsTrayNotifications.Delete, calls[^1].Command);
        Assert.Equal(42, calls[^1].Data.Owner);
        Assert.Equal(int.MaxValue, notifications.Delay(200 + WindowsTrayNotifications.IconTime));
        notifications.Update(50000);
        Assert.Single(calls, call => call.Command == WindowsTrayNotifications.Delete);

        Assert.True(notifications.Show("again", "message", 50000));
        notifications.Dispose();
        notifications.Dispose();
        Assert.Equal(WindowsTrayNotifications.Delete, calls[^1].Command);
        Assert.Equal(2, calls.Count(call => call.Command == WindowsTrayNotifications.Delete));
        Assert.False(notifications.Show("after dispose", "message", 60000));
    }

    [Fact]
    public void NotificationTextIsBoundedWithoutSplittingUnicodeSurrogates()
    {
        var calls = new List<(uint Command, WindowsTrayNotifications.NotificationData Data)>();
        using var notifications = new WindowsTrayNotifications(42, "Kazeterm", (uint command, ref WindowsTrayNotifications.NotificationData data) =>
        {
            calls.Add((command, data));
            return true;
        }, 123);

        Assert.True(notifications.Show(new string('a', 62) + "😀", new string('b', 254) + "😀", 100));
        Assert.Equal(new string('a', 62), calls[0].Data.Title);
        Assert.Equal(new string('b', 254), calls[0].Data.Message);
        Assert.True(notifications.Show("终端", "完成 🚀", 200));
        Assert.Equal("终端", calls[2].Data.Title);
        Assert.Equal("完成 🚀", calls[2].Data.Message);
    }

    [Fact]
    public void FailedAddDoesNotScheduleCleanupAndModifyCanRecoverAfterExplorerRestarts()
    {
        var calls = new List<uint>();
        var available = false;
        using var notifications = new WindowsTrayNotifications(42, "Kazeterm", (uint command, ref WindowsTrayNotifications.NotificationData data) =>
        {
            calls.Add(command);
            return available && command != WindowsTrayNotifications.Modify;
        }, 123);

        Assert.False(notifications.Show("title", "message", 100));
        Assert.Equal(int.MaxValue, notifications.Delay(100));
        available = true;
        Assert.True(notifications.Show("title", "message", 100));
        Assert.True(notifications.Show("title", "message", 200));
        Assert.Equal(new[] { WindowsTrayNotifications.Add, WindowsTrayNotifications.Add, WindowsTrayNotifications.SetVersion, WindowsTrayNotifications.Modify, WindowsTrayNotifications.Add, WindowsTrayNotifications.SetVersion }, calls);
    }

    [WindowsNativeFact]
    public void WindowsShellAcceptsTheNotificationIconFromTheOwningWindow()
    {
        var owner = CreateWindowEx(0, "Static", "Kazeterm notification test", 0x80000000, 0, 0, 1, 1, 0, 0, 0, 0);
        Assert.NotEqual(0, owner);
        try
        {
            using var notifications = new WindowsTrayNotifications(owner, "Kazeterm");
            Assert.True(notifications.Show("Kazeterm", "Native notification test", 0));
            Assert.True(notifications.Show("Kazeterm", "Native notification updated", 100));
        }
        finally
        {
            DestroyWindow(owner);
        }
    }

    [Fact]
    public void HeadlessApplicationDoesNotCreateANotificationOrLaunchPowerShell()
    {
        using var app = HeadlessWindow.Application(new LaunchOptions { Restore = false });
        app.services.Notify("Kazeterm", "Terminal bell");
        app.services.Notify("cargo", "Build done");
        app.services.UpdateNotifications(100);
        Assert.Equal(int.MaxValue, app.services.NotificationDelay(100));
        Assert.Null(app.State.error);
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint extendedStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);
}
