namespace Kaze.Terminal.Tests;

using Kaze.Terminal.VT;
using Silk.NET.Windowing;
using Tmds.DBus.Protocol;

public sealed class LinuxTrayTests
{
    [Fact]
    public void TrayRestoresTheMostRecentlyFocusedWindow()
    {
        var manager = new TerminalWindowManager();
        using var first = HeadlessWindow.Application(new LaunchOptions { Restore = false }, manager, new TerminalConfiguration());
        using var second = HeadlessWindow.Application(new LaunchOptions { Restore = false }, manager, new TerminalConfiguration());
        first.window.WindowState = WindowState.Minimized;
        second.window.WindowState = WindowState.Minimized;
        first.window.IsVisible = false;
        second.window.IsVisible = false;
        manager.Focused = second;
        var target = manager.Focused ?? manager.Primary;
        target!.RestoreFromTray();
        Assert.Equal(WindowState.Normal, second.window.WindowState);
        Assert.True(second.window.IsVisible);
        Assert.Equal(WindowState.Minimized, first.window.WindowState);
        Assert.False(first.window.IsVisible);
        manager.Remove(second);
        Assert.Null(manager.Focused);
        manager.Primary!.RestoreFromTray();
        Assert.Equal(WindowState.Normal, first.window.WindowState);
        Assert.True(first.window.IsVisible);
    }

    [Fact]
    public async Task LinuxTrayPublishesItemAndActivatesOnTheSessionBus()
    {
        if (!OperatingSystem.IsLinux() || DBusAddress.Session is not { } address) return;
        var activated = 0;
        string? error = null;
        using var tray = new LinuxTray(() => Interlocked.Increment(ref activated), message => error = message);
        using var client = new DBusConnection(address);
        await client.ConnectAsync();
        await tray.Registration;
        Assert.Null(error);
        var service = LinuxTray.ServiceName(Environment.ProcessId);
        var registered = false;
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var query = client.GetMessageWriter();
            query.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", "s");
            query.WriteString(service);
            registered = await client.CallMethodAsync(query.CreateMessage(), static (message, _) => message.GetBodyReader().ReadBool(), null);
            if (registered) break;
            await Task.Delay(100);
        }
        Assert.True(registered);
        var properties = client.GetMessageWriter();
        properties.WriteMethodCallHeader(service, LinuxTray.ItemPath, "org.freedesktop.DBus.Properties", "GetAll", "s");
        properties.WriteString(LinuxTray.Interface);
        var result = await client.CallMethodAsync(properties.CreateMessage(), static (message, _) => message.GetBodyReader().ReadDictionaryOfStringToVariantValue(), null);
        Assert.Equal("kazeterm", result["Id"].GetString());
        Assert.Equal("Active", result["Status"].GetString());
        Assert.Equal(2, result["IconPixmap"].Count);
        Assert.Equal(VariantValueType.Array, result["ToolTip"].GetItem(1).Type);
        var activate = client.GetMessageWriter();
        activate.WriteMethodCallHeader(service, LinuxTray.ItemPath, LinuxTray.Interface, "Activate", "ii");
        activate.WriteInt32(0);
        activate.WriteInt32(0);
        await client.CallMethodAsync(activate.CreateMessage());
        Assert.Equal(1, activated);
    }
}
