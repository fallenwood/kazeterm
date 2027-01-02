namespace Kaze.Terminal;

using Silk.NET.GLFW;
using Kaze.Terminal.VT;

internal sealed class TerminalWindowManager
{
    private readonly List<Application> applications = [];
    private LinuxTray? tray;
    internal TerminalConfigurationWatcher? ConfigurationWatcher { get; private set; }
    internal Application? Focused { get; set; }
    public IReadOnlyList<Application> Applications => this.applications;
    public Application? Primary => this.applications.FirstOrDefault();
    public int Count => this.applications.Count;
    internal TerminalTabDrag? Drag { get; set; }
    public void Add(Application application) => this.applications.Add(application);
    public void Remove(Application application)
    {
        this.applications.Remove(application);
        if (this.Focused == application) this.Focused = null;
        if (this.Drag?.Source == application) this.Drag = null;
        else if (this.Drag?.Target == application) { this.Drag.Target = null; this.Drag.Drop = default; }
        if (this.applications.Count == 0)
        {
            this.ConfigurationWatcher?.Dispose();
            this.ConfigurationWatcher = null;
            this.tray?.Dispose();
            this.tray = null;
        }
    }

    internal void StartTray()
    {
        if (this.tray is not null) return;
        this.tray = new LinuxTray(() =>
        {
            var target = this.Focused ?? this.Primary;
            if (target is not null) target.actions.Enqueue(target.RestoreFromTray);
            target?.Invalidate();
        }, message =>
        {
            if (this.Primary is { } target) target.actions.Enqueue(() => { target.State.error = message; target.Invalidate(); });
        });
    }

    internal void Watch(TerminalConfiguration configuration, string path)
    {
        if (this.ConfigurationWatcher is not null) return;
        this.ConfigurationWatcher = new TerminalConfigurationWatcher(configuration, path);
        this.ConfigurationWatcher.Changed += () =>
        {
            var primary = this.Primary;
            if (primary is not null) { primary.actions.Enqueue(primary.ConfigurationChanged); primary.Invalidate(); }
        };
    }

    public void Run()
    {
        if (this.Primary is { } first && !first.IsInitialized) first.Initialize();
        while (this.applications.Count > 0)
        {
            foreach (var application in this.applications.ToArray())
            {
                if (application.IsClosing) application.Close();
                if (application.TryFinishClose()) { application.Reset(); application.Dispose(); continue; }
                application.ProcessActions();
                if (application.TryFinishClose()) { application.Reset(); application.Dispose(); continue; }
                application.Events();
            }
            foreach (var application in this.applications.ToArray()) application.RenderFrame();
            var now = TerminalUiState.Now;
            var delay = this.applications.Count == 0 ? 0 : this.applications.Min(application => application.FrameDelay(now));
            if (delay == 0) continue;
            if (this.applications.Any(application => application.IsInitialized && !application.IsClosing))
            {
                Glfw.GetApi().WaitEventsTimeout(delay / 1000.0);
            }
            else
            {
                Thread.Sleep(delay);
            }
        }
    }
}
