namespace Kaze.Terminal;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;

internal sealed class TerminalServices(Application app) : TerminalApplicationPart(app)
{
    private string? sshPath;
    private string? sshShell;
    private bool sshProfilesLoaded;
    private IReadOnlyList<TerminalProfile> sshProfiles = [];
    private WindowsTrayNotifications? windowsNotifications;

    internal IReadOnlyList<TerminalProfile> Profiles => this.app.config.Profiles.Concat(this.SshProfiles.Where(profile => !this.app.config.Profiles.Any(configured => string.Equals(configured.Name, profile.Name, StringComparison.OrdinalIgnoreCase)))).ToArray();
    internal IReadOnlyList<TerminalProfile> SshProfiles
    {
        get
        {
            if (!this.sshProfilesLoaded) this.RefreshSshProfiles();
            return this.sshProfiles;
        }
    }

    internal void RefreshSshProfiles(string? path = null, string? shell = null)
    {
        if (path is not null) this.sshPath = path;
        if (shell is not null) this.sshShell = shell;
        this.sshProfilesLoaded = true;
        try { this.sshProfiles = TerminalProfileDiscovery.Ssh(this.sshPath, this.sshShell).ToArray(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { this.State.error = exception.Message; this.app.Invalidate(); }
    }

    internal string Remote(string command, string? target, string? text)
    {
        if (command == "ls") return string.Join('\n', this.app.manager.Applications.SelectMany(app => app.layout.Tabs.Select(tab => tab.Id + " " + tab.DisplayTitle)));
        var selected = target is null ? this.app.layout.Active : this.app.manager.Applications.SelectMany(app => app.layout.Tabs).FirstOrDefault(tab => tab.Id == target || tab.DisplayTitle == target);
        if (command == "new") { this.app.sessions.NewTab(); return this.app.layout.Active?.Id ?? ""; }
        if (command == "new-window") { this.app.NewWindow(); return this.app.manager.Count.ToString(); }
        if (command == "zoom") { if (selected is not null) this.app.layout.ToggleZoom(selected); return TerminalIds.RemoteOk; }
        if (command == "equalize") { if (selected is not null) this.app.layout.Equalize(selected); return TerminalIds.RemoteOk; }
        if (command == "focus" && selected is not null) { var owner = this.app.manager.Applications.First(app => app.layout.Tabs.Contains(selected)); owner.layout.Activate(owner.layout.Tabs.ToList().IndexOf(selected)); owner.Focus(); return TerminalIds.RemoteOk; }
        if (selected is null) return TerminalStrings.NoMatchingTab;
        if (command == "move" && int.TryParse(text, out var windowIndex) && windowIndex >= 0 && windowIndex < this.app.manager.Count)
        {
            var owner = this.app.manager.Applications.First(app => app.layout.Tabs.Contains(selected));
            var destination = this.app.manager.Applications[windowIndex];
            if (owner != destination && owner.layout.DetachTab(selected)) destination.layout.AttachTab(selected);
            return TerminalIds.RemoteOk;
        }
        if (command == "close") { var owner = this.app.manager.Applications.First(app => app.layout.Tabs.Contains(selected)); owner.sessions.CloseTab(selected); return TerminalIds.RemoteOk; }
        if (command == "send" && text is not null) { selected.Active?.Session?.Write(text); return TerminalIds.RemoteOk; }
        if (command == "get") return selected.Active?.Session?.Buffer.GetText() ?? "";
        if (command == "split") { var owner = this.app.manager.Applications.First(app => app.layout.Tabs.Contains(selected)); owner.layout.Activate(owner.layout.Tabs.ToList().IndexOf(selected)); owner.sessions.Split(text != "down"); return TerminalIds.RemoteOk; }
        return TerminalStrings.UnknownCommand;
    }

    internal void StartRemote()
    {
        if (this.app.remote is not null) { this.app.remote.Dispose(); this.app.remote = null; }
        if (!this.app.config.RemoteControl) return;
        this.app.remote = new TerminalRemoteControl(string.IsNullOrWhiteSpace(this.app.config.RemoteName) ? TerminalRemoteControl.DefaultName : this.app.config.RemoteName, request => { var result = new TaskCompletionSource<string>(); this.app.actions.Enqueue(() => { try { result.SetResult(this.Remote(request.Command, request.Target, request.Text)); } catch (Exception exception) { result.SetException(exception); } }); this.app.Invalidate(); return result.Task; }, message => { this.State.error = message; this.app.Invalidate(); });
        this.app.remote.Start();
    }

    internal void Publish(TerminalTab tab, byte[] data)
    {
        if (data.Length == 0 || this.app.remote is null) return;
        this.app.remote.Publish(tab.Id + " " + Convert.ToBase64String(data));
    }

    internal void DiscoverProfiles()
    {
        this.RefreshSshProfiles();
        foreach (var profile in this.SshProfiles) if (!this.app.config.Profiles.Any(value => string.Equals(value.Name, profile.Name, StringComparison.OrdinalIgnoreCase))) this.app.config.Profiles.Add(profile);
        _ = Task.Run(async () =>
        {
            try
            {
                var profiles = await TerminalProfileDiscovery.Containers();
                if (this.app.window.IsInitialized && !this.app.window.IsClosing) this.app.actions.Enqueue(() => { foreach (var profile in profiles) if (!this.app.config.Profiles.Any(value => value.Name == profile.Name)) this.app.config.Profiles.Add(profile); this.app.Invalidate(); });
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { this.State.error = exception.Message; this.app.Invalidate(); }
        });
    }

    internal void CheckUpdate()
    {
        if (this.app.config.UpdateUrl is not { Length: > 0 }) { this.State.error = TerminalStrings.SetUpdateUrl; return; }
        if (this.app.update is null || this.app.update.Url != this.app.config.UpdateUrl) this.app.update = new TerminalUpdate(this.app.config.UpdateUrl);
        _ = Task.Run(async () =>
        {
            try { var result = await this.app.update.Check(typeof(Application).Assembly.GetName().Version); this.app.actions.Enqueue(() => { this.app.updateMessage = result; this.State.error = result; this.app.Invalidate(); }); }
            catch (Exception exception) when (exception is IOException or HttpRequestException or InvalidDataException) { this.app.actions.Enqueue(() => { this.State.error = exception.Message; this.app.Invalidate(); }); }
        });
    }

    internal void InstallUpdate()
    {
        if (this.app.update?.IsUpdateAvailable != true) { this.State.error = TerminalStrings.CheckUpdateFirst; return; }
        _ = Task.Run(async () =>
        {
            try { await this.app.update.Download(); this.app.actions.Enqueue(() => { this.app.update.Install(); this.app.CloseWithoutConfirmation(); }); }
            catch (Exception exception) when (exception is IOException or HttpRequestException or InvalidDataException) { this.app.actions.Enqueue(() => { this.State.error = exception.Message; this.app.Invalidate(); }); }
        });
    }

    internal void OpenFile(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) { this.State.error = exception.Message; this.app.Invalidate(); }
    }

    internal void OpenConfigFile()
    {
        var path = this.app.options.Config ?? TerminalConfiguration.ConfigurationPath;
        if (!File.Exists(path))
        {
            try { this.app.SaveConfiguration(); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { this.State.error = exception.Message; this.app.Invalidate(); return; }
        }
        this.OpenFile(path);
    }

    internal void Notify(string title, string message)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            try
            {
                var process = new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsMacOS() ? "osascript" : "notify-send") { UseShellExecute = false, CreateNoWindow = true };
                if (OperatingSystem.IsMacOS()) process.ArgumentList.Add("-e");
                process.ArgumentList.Add(OperatingSystem.IsMacOS() ? "display notification \"" + message.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\" with title \"" + title.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"" : title);
                if (OperatingSystem.IsLinux()) process.ArgumentList.Add(message);
                System.Diagnostics.Process.Start(process);
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) { this.State.error = exception.Message; }
            return;
        }
        if (OperatingSystem.IsWindows() && this.app.WindowHandle != 0)
        {
            this.windowsNotifications ??= new WindowsTrayNotifications(this.app.WindowHandle, TerminalStrings.ApplicationName);
            if (!this.windowsNotifications.Show(title, message, TerminalUiState.Now))
            {
                this.State.error = TerminalStrings.WindowsNotificationUnavailable;
                this.app.Invalidate();
            }
        }
    }

    internal int NotificationDelay(long now) => this.windowsNotifications?.Delay(now) ?? int.MaxValue;

    internal void UpdateNotifications(long now) => this.windowsNotifications?.Update(now);

    internal void CloseNotifications() => this.windowsNotifications?.Dispose();
}
