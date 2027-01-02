namespace Kaze.Terminal.Tests;

using System.Diagnostics;
using Tmds.DBus.Protocol;

public sealed class LinuxTaskbarTests
{
    [Fact]
    public async Task LinuxWindowDoesNotRegisterASystemTrayItem()
    {
        if (!OperatingSystem.IsLinux() || DBusAddress.Session is not { } address ||
            (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
             string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))))
        {
            return;
        }

        using var client = new DBusConnection(address);
        await client.ConnectAsync();
        var start = new ProcessStartInfo("dotnet") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(Application).Assembly.Location);
        start.ArgumentList.Add("--no-restore");
        start.ArgumentList.Add("--execute");
        start.ArgumentList.Add("/bin/sleep");
        start.ArgumentList.Add("30");
        start.Environment["WAYLAND_DEBUG"] = "1";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        Task<string>? stderr = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var ready = false;
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
            {
                while (await process.StandardError.ReadLineAsync(timeout.Token) is { } line)
                {
                    if (line.Contains(".set_app_id(\"kazeterm\")", StringComparison.Ordinal))
                    {
                        ready = true;
                        break;
                    }
                }
            }
            else
            {
                await Task.Delay(1000, timeout.Token);
                ready = !process.HasExited;
            }
            stderr = process.StandardError.ReadToEndAsync();
            Assert.True(ready, "The native window did not request its taskbar application identity.");
            await Task.Delay(1000, timeout.Token);
            Assert.False(process.HasExited, "Kazeterm exited before the system tray could be checked.");
            var query = client.GetMessageWriter();
            query.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", "s");
            query.WriteString($"org.kde.StatusNotifierItem-{process.Id}-1");
            var registered = await client.CallMethodAsync(query.CreateMessage(), static (message, _) => message.GetBodyReader().ReadBool(), null);
            Assert.False(registered, "Kazeterm must appear in the taskbar without registering a separate system tray item.");
        }
        finally
        {
            if (!process.HasExited) process.Kill(true);
            await process.WaitForExitAsync();
            await stdout;
            await (stderr ?? process.StandardError.ReadToEndAsync());
        }
    }
}
