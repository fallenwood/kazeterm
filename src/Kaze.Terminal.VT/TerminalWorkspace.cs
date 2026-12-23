namespace Kaze.Terminal.VT;

public sealed class TerminalWorkspace : IDisposable
{
    private readonly List<TerminalSession> sessions = [];
    private readonly Action<string>? report;
    private readonly Func<string?>? clipboard;
    private int active = -1;

    public TerminalWorkspace(Action<string>? report = null, Func<string?>? clipboard = null)
    {
        this.report = report;
        this.clipboard = clipboard;
    }

    public bool Visible { get; private set; }
    public bool Maximized { get; private set; }
    public float Height { get; private set; } = 260;
    public IReadOnlyList<TerminalSession> Sessions => this.sessions;
    public TerminalSession? Active => this.active >= 0 && this.active < this.sessions.Count ? this.sessions[this.active] : null;
    public int ActiveIndex => this.active;
    public event Action? Changed;

    public void Show(bool create = true, string? directory = null)
    {
        this.Visible = true;
        if (create && this.sessions.Count == 0) this.New(directory);
        this.Changed?.Invoke();
    }

    public void Hide()
    {
        this.Visible = false;
        this.Changed?.Invoke();
    }

    public void Toggle(string? directory = null)
    {
        if (this.Visible) this.Hide();
        else this.Show(directory: directory);
    }

    public void ToggleMaximize()
    {
        this.Maximized = !this.Maximized;
        this.Changed?.Invoke();
    }

    public void SetHeight(float height, float available)
    {
        this.Height = Math.Clamp(height, 120, Math.Max(120, available));
        this.Changed?.Invoke();
    }

    public TerminalSession New(string? directory = null, string? shell = null, string[]? arguments = null)
    {
        var session = new TerminalSession(directory, this.report, this.clipboard);
        this.sessions.Add(session);
        this.active = this.sessions.Count - 1;
        session.Changed += () => this.Changed?.Invoke();
        try
        {
            session.Start(shell, arguments);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            this.report?.Invoke(TerminalStrings.CannotStartTerminal(exception.Message));
        }

        this.Changed?.Invoke();
        return session;
    }

    public void Activate(int index)
    {
        if (index < 0 || index >= this.sessions.Count) return;
        this.active = index;
        this.Changed?.Invoke();
    }

    public void Close(int index)
    {
        if (index < 0 || index >= this.sessions.Count) return;
        var session = this.sessions[index];
        this.sessions.RemoveAt(index);
        session.Dispose();
        if (this.active > index || this.active == index && this.active >= this.sessions.Count) this.active--;
        this.active = this.sessions.Count == 0 ? -1 : Math.Clamp(this.active, 0, this.sessions.Count - 1);
        this.Changed?.Invoke();
    }

    public void Dispose()
    {
        foreach (var session in this.sessions) session.Dispose();
        this.sessions.Clear();
    }
}
