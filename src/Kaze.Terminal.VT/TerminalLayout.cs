namespace Kaze.Terminal.VT;

public sealed class TerminalLayout : IDisposable
{
    private readonly List<TerminalTab> tabs = [];
    private readonly Action<string>? report;
    private readonly Func<string?>? clipboard;
    private int active;
    private bool windowFocused;
    private TerminalSession? focusedSession;
    private readonly Dictionary<TerminalTab, Action> listeners = [];
    private readonly Dictionary<TerminalPane, Action<byte[]>> outputListeners = [];
    private readonly Dictionary<TerminalPane, Action<int>> exitedListeners = [];

    public TerminalLayout(Action<string>? report = null, Func<string?>? clipboard = null)
    {
        this.report = report;
        this.clipboard = clipboard;
    }

    public IReadOnlyList<TerminalTab> Tabs => this.tabs;
    public IReadOnlyList<string> Groups => this.tabs.Select(tab => tab.Group).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    public int ActiveIndex => this.active;
    public TerminalTab? Active => this.active >= 0 && this.active < this.tabs.Count ? this.tabs[this.active] : null;
    public TerminalSession? ActiveSession => this.Active?.Active?.Session;
    public event Action? Changed;
    public event Action<TerminalTab, TerminalPane, byte[]>? Output;
    public event Action<TerminalTab, TerminalPane, int>? Exited;
    public event Action<TerminalPane>? PaneRemoved;

    public void SetWindowFocus(bool focused)
    {
        this.windowFocused = focused;
        this.SyncFocus();
    }

    private void SyncFocus()
    {
        var next = this.windowFocused ? this.ActiveSession : null;
        if (ReferenceEquals(this.focusedSession, next)) return;
        var previous = this.focusedSession;
        this.focusedSession = next;
        previous?.SetFocus(false);
        next?.SetFocus(true);
    }

    public TerminalTab Add(string? directory = null, string? shell = null, string[]? arguments = null, string? title = null, string? group = null, bool pinned = false, IReadOnlyDictionary<string, string>? environment = null, bool shellIntegration = true)
    {
        var tab = new TerminalTab { Group = group, Pinned = pinned };
        if (title is not null) tab.Title = title;
        tab.Root = new TerminalPane(this.CreateSession(directory, shell, arguments, environment, shellIntegration));
        tab.Active = tab.Root;
        var insertAt = this.tabs.Count;
        if (tab.Group is not null)
        {
            var last = this.tabs.FindLastIndex(value => string.Equals(value.Group, tab.Group, StringComparison.OrdinalIgnoreCase));
            if (last >= 0) insertAt = last + 1;
        }
        this.tabs.Insert(insertAt, tab);
        this.active = insertAt;
        this.Watch(tab);
        this.SyncFocus();
        this.Changed?.Invoke();
        return tab;
    }

    public TerminalPane Split(TerminalTab tab, bool vertical, string? directory = null, string? shell = null, string[]? arguments = null, IReadOnlyDictionary<string, string>? environment = null, bool shellIntegration = true)
    {
        var old = tab.Active ?? throw new InvalidOperationException(TerminalStrings.NoActivePane);
        var session = this.CreateSession(directory, shell, arguments, environment, shellIntegration);
        if (this.listeners.TryGetValue(tab, out var listener)) session.Changed += listener;
        var next = new TerminalPane(session);
        var parent = this.Parent(tab.Root, old);
        var split = new TerminalPane { Vertical = vertical, First = old, Second = next, Ratio = 0.5f };
        if (parent is null) tab.Root = split;
        else if (ReferenceEquals(parent.First, old)) parent.First = split;
        else parent.Second = split;
        tab.Active = next;
        this.WatchOutput(tab, next);
        this.WatchExited(tab, next);
        this.SyncFocus();
        this.Changed?.Invoke();
        return next;
    }

    public void Focus(TerminalTab tab, TerminalPane pane)
    {
        if (!tab.Panes().Contains(pane)) return;
        var changed = !ReferenceEquals(tab.Active, pane);
        if (tab.Zoomed is not null && !ReferenceEquals(tab.Zoomed, pane)) { tab.Zoomed = null; changed = true; }
        if (!changed) return;
        tab.Active = pane;
        this.SyncFocus();
        this.Changed?.Invoke();
    }

    public bool ToggleZoom(TerminalTab tab)
    {
        if (tab.Active is not { } active || tab.Panes().Count() < 2)
        {
            if (tab.Zoomed is not null) { tab.Zoomed = null; this.Changed?.Invoke(); }
            return false;
        }
        tab.Zoomed = ReferenceEquals(tab.Zoomed, active) ? null : active;
        this.Changed?.Invoke();
        return tab.Zoomed is not null;
    }

    public void Equalize(TerminalTab tab)
    {
        if (tab.Root is null) return;
        EqualizeNode(tab.Root);
        this.Changed?.Invoke();
    }

    private static void EqualizeNode(TerminalPane node)
    {
        if (node.Session is not null || node.First is null || node.Second is null) return;
        EqualizeNode(node.First);
        EqualizeNode(node.Second);
        var firstLeaves = CountAxisLeaves(node.First, node.Vertical);
        var secondLeaves = CountAxisLeaves(node.Second, node.Vertical);
        node.Ratio = Math.Clamp((float)firstLeaves / Math.Max(1, firstLeaves + secondLeaves), 0.15f, 0.85f);
    }

    private static int CountAxisLeaves(TerminalPane node, bool vertical)
    {
        if (node.Session is not null || node.First is null || node.Second is null) return 1;
        return node.Vertical == vertical
            ? CountAxisLeaves(node.First, vertical) + CountAxisLeaves(node.Second, vertical)
            : 1;
    }

    public bool ResizePane(TerminalTab tab, bool vertical, float delta)
    {
        if (tab.Active is not { } target || tab.Root is null) return false;
        var current = target;
        while (this.Parent(tab.Root, current) is { } parent)
        {
            if (parent.Vertical == vertical)
            {
                var sign = ReferenceEquals(parent.First, current) ? 1f : -1f;
                var next = Math.Clamp(parent.Ratio + delta * sign, 0.15f, 0.85f);
                if (Math.Abs(next - parent.Ratio) < 0.0001f) return false;
                parent.Ratio = next;
                this.Changed?.Invoke();
                return true;
            }
            current = parent;
        }
        return false;
    }

    public bool ClosePane(TerminalTab tab, TerminalPane pane)
    {
        if (!ContainsPane(tab.Root, pane)) return false;
        var parent = this.Parent(tab.Root, pane);
        if (parent is null)
        {
            this.CloseTab(tab);
            return true;
        }

        var sibling = ReferenceEquals(parent.First, pane) ? parent.Second! : parent.First!;
        var grandparent = this.Parent(tab.Root, parent);
        if (grandparent is null) tab.Root = sibling;
        else if (ReferenceEquals(grandparent.First, parent)) grandparent.First = sibling;
        else grandparent.Second = sibling;
        if (tab.Active is not null && ContainsPane(pane, tab.Active)) tab.Active = sibling.Panes().First();
        if (tab.Zoomed is not null && ContainsPane(pane, tab.Zoomed)) tab.Zoomed = null;
        this.listeners.TryGetValue(tab, out var listener);
        foreach (var removed in pane.Panes()) this.UnwatchPane(removed, listener);
        this.PaneRemoved?.Invoke(pane);
        parent.First = parent.Second = null;
        this.PaneRemoved?.Invoke(parent);
        this.SyncFocus();
        pane.Dispose();
        this.Changed?.Invoke();
        return true;
    }

    public void Swap(TerminalTab tab)
    {
        if (tab.Active is null) return;
        var parent = this.Parent(tab.Root, tab.Active);
        if (parent is null) return;
        (parent.First, parent.Second) = (parent.Second, parent.First);
        this.Changed?.Invoke();
    }

    public void NextPane(TerminalTab tab, bool backwards = false)
    {
        var panes = tab.Panes().Where(pane => !pane.Hidden).ToList();
        if (panes.Count < 2) return;
        var index = tab.Active is null ? -1 : panes.IndexOf(tab.Active);
        this.Focus(tab, panes[(index + (backwards ? panes.Count - 1 : 1)) % panes.Count]);
    }

    public void ShowPanes(TerminalTab tab)
    {
        foreach (var pane in tab.Panes()) pane.Hidden = false;
        this.Changed?.Invoke();
    }

    public void Activate(int index)
    {
        if (index < 0 || index >= this.tabs.Count) return;
        this.active = index;
        this.SyncFocus();
        this.Changed?.Invoke();
    }

    public void NextTab(bool backwards = false)
    {
        if (this.tabs.Count > 0) this.Activate((this.active + (backwards ? this.tabs.Count - 1 : 1)) % this.tabs.Count);
    }

    public void MoveTab(int from, int to)
    {
        if (from < 0 || from >= this.tabs.Count || to < 0 || to >= this.tabs.Count || from == to) return;
        var active = this.Active;
        var tab = this.tabs[from];
        this.tabs.RemoveAt(from);
        this.tabs.Insert(to, tab);
        this.active = active is null ? -1 : this.tabs.IndexOf(active);
        this.Changed?.Invoke();
    }

    public void PlaceTab(TerminalTab tab, TerminalTab? target, TerminalTabPlacement placement, bool after = false)
    {
        if (!this.tabs.Contains(tab) || target is not null && !this.tabs.Contains(target) || ReferenceEquals(tab, target)) return;
        if (placement == TerminalTabPlacement.End)
        {
            if (this.tabs.IndexOf(tab) == this.tabs.Count - 1 && tab.Group is null) return;
            var previousGroup = tab.Group;
            var active = this.Active;
            this.tabs.Remove(tab);
            tab.Group = null;
            this.tabs.Add(tab);
            this.active = active is null ? -1 : this.tabs.IndexOf(active);
            if (previousGroup is not null) this.KeepGroupContiguous(previousGroup);
        }
        else
        {
            if (target is null) return;
            var previousGroup = tab.Group;
            var adjacent = Math.Abs(this.tabs.IndexOf(tab) - this.tabs.IndexOf(target)) == 1;
            if (placement == TerminalTabPlacement.Group)
            {
                if (target.Group is not null)
                {
                    if (!string.Equals(tab.Group, target.Group, StringComparison.OrdinalIgnoreCase)) tab.Group = target.Group;
                }
                else if (tab.Group is not null)
                {
                    target.Group = tab.Group;
                    if (!adjacent) this.InsertTab(target, tab, !after);
                    this.KeepGroupContiguous(target.Group);
                    this.Changed?.Invoke();
                    return;
                }
                else
                {
                    var index = 1;
                    while (this.tabs.Any(value => string.Equals(value.Group, TerminalStrings.NewTabGroup(index), StringComparison.OrdinalIgnoreCase))) index++;
                    tab.Group = target.Group = TerminalStrings.NewTabGroup(index);
                }
                if (adjacent && (previousGroup is null || string.Equals(previousGroup, tab.Group, StringComparison.OrdinalIgnoreCase) || !this.IsGroupSplit(previousGroup)))
                {
                    if (tab.Group is not null) this.KeepGroupContiguous(tab.Group);
                    this.Changed?.Invoke();
                    return;
                }
            }
            else if (!string.Equals(tab.Group, target.Group, StringComparison.OrdinalIgnoreCase)) tab.Group = null;
            this.InsertTab(tab, target, placement == TerminalTabPlacement.After || placement == TerminalTabPlacement.Group && after);
            if (previousGroup is not null && !string.Equals(previousGroup, tab.Group, StringComparison.OrdinalIgnoreCase))
            {
                this.KeepGroupContiguous(previousGroup);
            }
            if (tab.Group is not null)
            {
                this.KeepGroupContiguous(tab.Group);
            }
        }
        this.Changed?.Invoke();
    }

    private bool IsGroupSplit(string group)
    {
        var first = this.tabs.FindIndex(value => string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase));
        var last = this.tabs.FindLastIndex(value => string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase));
        if (first < 0 || first == last) return false;
        for (var index = first + 1; index < last; index++)
        {
            if (!string.Equals(this.tabs[index].Group, group, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private void KeepGroupContiguous(string group)
    {
        if (!this.IsGroupSplit(group)) return;
        var active = this.Active;
        var first = this.tabs.FindIndex(value => string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase));
        var members = this.tabs.Where(value => string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase)).ToList();
        this.tabs.RemoveAll(value => string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase));
        this.tabs.InsertRange(first, members);
        this.active = active is null ? -1 : this.tabs.IndexOf(active);
    }

    public bool SetTabGroup(TerminalTab tab, string? group)
    {
        if (!this.tabs.Contains(tab)) return false;
        group = string.IsNullOrWhiteSpace(group) ? null : group.Trim();
        var current = tab.Group;
        if (group is not null)
        {
            var existing = this.Groups.FirstOrDefault(value => string.Equals(value, group, StringComparison.OrdinalIgnoreCase));
            if (existing is null) return false;
            group = existing;
        }
        if (current == group) return true;
        if (group is not null)
        {
            if (string.Equals(current, group, StringComparison.OrdinalIgnoreCase)) { tab.Group = group; this.Changed?.Invoke(); return true; }
            var target = this.tabs.LastOrDefault(value => value != tab && string.Equals(value.Group, group, StringComparison.OrdinalIgnoreCase));
            if (target is null) return false;
            this.PlaceTab(tab, target, TerminalTabPlacement.Group, true);
            return true;
        }
        var index = this.tabs.IndexOf(tab);
        var members = this.tabs.Where(value => value != tab && string.Equals(value.Group, current, StringComparison.OrdinalIgnoreCase)).ToArray();
        tab.Group = null;
        if (current is not null && members.Length > 1 && this.tabs.IndexOf(members[0]) < index && index < this.tabs.IndexOf(members[^1]))
        {
            this.InsertTab(tab, members[^1], true);
        }
        this.Changed?.Invoke();
        return true;
    }

    public bool RenameGroup(string group, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || !this.Groups.Contains(group, StringComparer.OrdinalIgnoreCase) ||
            this.Groups.Any(value => !string.Equals(value, group, StringComparison.OrdinalIgnoreCase) && string.Equals(value, name, StringComparison.OrdinalIgnoreCase))) return false;
        foreach (var tab in this.tabs)
        {
            if (string.Equals(tab.Group, group, StringComparison.OrdinalIgnoreCase)) tab.Group = name;
        }
        this.Changed?.Invoke();
        return true;
    }

    public void DissolveGroup(string group)
    {
        var members = this.tabs.Where(tab => string.Equals(tab.Group, group, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (members.Length == 0) return;
        foreach (var tab in members) tab.Group = null;
        this.Changed?.Invoke();
    }

    private void InsertTab(TerminalTab tab, TerminalTab target, bool after)
    {
        var index = this.tabs.IndexOf(target);
        if (tab.Group is null && target.Group is not null)
        {
            if (after) while (index + 1 < this.tabs.Count && string.Equals(this.tabs[index + 1].Group, target.Group, StringComparison.OrdinalIgnoreCase)) index++;
            else while (index > 0 && string.Equals(this.tabs[index - 1].Group, target.Group, StringComparison.OrdinalIgnoreCase)) index--;
        }
        if (after) index++;
        var from = this.tabs.IndexOf(tab);
        if (from < index) index--;
        if (from == index) return;
        var active = this.Active;
        this.tabs.RemoveAt(from);
        this.tabs.Insert(index, tab);
        this.active = active is null ? -1 : this.tabs.IndexOf(active);
    }

    public void CloseTab(TerminalTab tab)
    {
        var index = this.tabs.IndexOf(tab);
        if (index < 0) return;
        this.tabs.RemoveAt(index);
        this.Unwatch(tab);
        if (tab.Root is { } root) this.PaneRemoved?.Invoke(root);
        if (this.active > index || this.active == index && this.active >= this.tabs.Count) this.active--;
        if (this.tabs.Count == 0) this.active = -1;
        this.SyncFocus();
        tab.Dispose();
        this.Changed?.Invoke();
    }

    public void Notify() => this.Changed?.Invoke();

    public bool DetachTab(TerminalTab tab)
    {
        var index = this.tabs.IndexOf(tab);
        if (index < 0) return false;
        this.Unwatch(tab);
        if (tab.Root is { } root) this.PaneRemoved?.Invoke(root);
        this.tabs.RemoveAt(index);
        if (this.active > index || this.active == index && this.active >= this.tabs.Count) this.active--;
        if (this.tabs.Count == 0) this.active = -1;
        this.SyncFocus();
        this.Changed?.Invoke();
        return true;
    }

    public void AttachTab(TerminalTab tab)
    {
        if (this.tabs.Contains(tab)) return;
        var insertAt = this.tabs.Count;
        if (tab.Group is not null)
        {
            var last = this.tabs.FindLastIndex(value => string.Equals(value.Group, tab.Group, StringComparison.OrdinalIgnoreCase));
            if (last >= 0) insertAt = last + 1;
        }
        this.tabs.Insert(insertAt, tab);
        this.active = insertAt;
        this.Watch(tab);
        this.SyncFocus();
        this.Changed?.Invoke();
    }

    public void Restore(TerminalWorkspaceState state, IReadOnlyDictionary<string, string>? environment = null)
    {
        var added = new List<TerminalTab>();
        foreach (var tab in state.Tabs)
        {
            if (tab.Root is null) continue;
            var root = this.RestorePane(tab.Root, environment);
            var item = new TerminalTab { Title = tab.Title, Group = tab.Group, Pinned = tab.Pinned, Root = root };
            var panes = item.Panes().ToList();
            item.Active = panes.ElementAtOrDefault(Math.Clamp(tab.Active, 0, Math.Max(0, panes.Count - 1)));
            this.tabs.Add(item);
            added.Add(item);
        }
        this.active = this.tabs.Count == 0 ? -1 : Math.Clamp(state.Active, 0, this.tabs.Count - 1);
        foreach (var group in this.Groups)
        {
            this.KeepGroupContiguous(group);
        }
        foreach (var item in added)
        {
            this.Watch(item);
        }
        this.SyncFocus();
        this.Changed?.Invoke();
    }

    private TerminalPane RestorePane(TerminalPaneState state, IReadOnlyDictionary<string, string>? environment)
    {
        if (state.First is null || state.Second is null) return new TerminalPane(this.CreateSession(state.Directory, state.Shell, state.Arguments.Count == 0 ? [] : [.. state.Arguments], environment));
        return new TerminalPane { Vertical = state.Vertical, Ratio = Math.Clamp(state.Ratio, 0.15f, 0.85f), First = this.RestorePane(state.First, environment), Second = this.RestorePane(state.Second, environment) };
    }

    public void SetRatio(TerminalPane pane, float ratio)
    {
        if (pane.Session is not null) return;
        pane.Ratio = Math.Clamp(ratio, 0.15f, 0.85f);
        this.Changed?.Invoke();
    }

    private TerminalSession CreateSession(string? directory, string? shell, string[]? arguments, IReadOnlyDictionary<string, string>? environment, bool shellIntegration = true)
    {
        var session = new TerminalSession(directory, this.report, this.clipboard, environment) { ShellIntegration = shellIntegration };
        try { session.Start(shell, arguments); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            this.report?.Invoke(TerminalStrings.CannotStartTerminal(exception.Message));
        }
        return session;
    }

    private TerminalPane? Parent(TerminalPane? node, TerminalPane target)
    {
        if (node is null || node.Session is not null) return null;
        if (ReferenceEquals(node.First, target) || ReferenceEquals(node.Second, target)) return node;
        return this.Parent(node.First, target) ?? this.Parent(node.Second, target);
    }

    private static bool ContainsPane(TerminalPane? node, TerminalPane target)
        => node is not null && (ReferenceEquals(node, target) || ContainsPane(node.First, target) || ContainsPane(node.Second, target));

    public void Dispose()
    {
        this.SetWindowFocus(false);
        foreach (var tab in this.tabs)
        {
            this.Unwatch(tab);
            if (tab.Root is { } root) this.PaneRemoved?.Invoke(root);
            tab.Dispose();
        }
        this.tabs.Clear();
        this.active = -1;
    }

    private void Watch(TerminalTab tab)
    {
        if (this.listeners.ContainsKey(tab)) return;
        Action listener = () => this.Changed?.Invoke();
        this.listeners[tab] = listener;
        foreach (var pane in tab.Panes())
        {
            if (pane.Session is { } session)
            {
                session.Changed += listener;
            }
            this.WatchOutput(tab, pane);
            this.WatchExited(tab, pane);
        }
    }

    private void Unwatch(TerminalTab tab)
    {
        if (!this.listeners.Remove(tab, out var listener)) return;
        foreach (var pane in tab.Panes()) this.UnwatchPane(pane, listener);
    }

    private void UnwatchPane(TerminalPane pane, Action? listener)
    {
        if (listener is not null && pane.Session is { } session) session.Changed -= listener;
        if (this.outputListeners.Remove(pane, out var output) && pane.Session is { } current) current.Output -= output;
        if (this.exitedListeners.Remove(pane, out var exited) && pane.Session is { } exitedSession)
        {
            exitedSession.Exited -= exited;
        }
    }

    private void WatchOutput(TerminalTab tab, TerminalPane pane)
    {
        if (pane.Session is not { } session || this.outputListeners.ContainsKey(pane)) return;
        Action<byte[]> listener = data => this.Output?.Invoke(tab, pane, data);
        this.outputListeners[pane] = listener;
        session.Output += listener;
    }

    private void WatchExited(TerminalTab tab, TerminalPane pane)
    {
        if (pane.Session is not { } session || this.exitedListeners.ContainsKey(pane))
        {
            return;
        }

        var notified = 0;
        Action<int> listener = code =>
        {
            if (Interlocked.Exchange(ref notified, 1) == 0)
            {
                this.Exited?.Invoke(tab, pane, code);
            }
        };
        this.exitedListeners[pane] = listener;
        session.Exited += listener;
        if (session.HasExited)
        {
            listener(session.ExitCode);
        }
    }
}

public enum TerminalTabPlacement { Before, After, Group, End }

public sealed class TerminalTab : IDisposable
{
    private string? group;
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string? Title { get; set; }
    public string? Group { get => this.group; set => this.group = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); }
    public bool Pinned { get; set; }
    public TerminalPane? Root { get; internal set; }
    public TerminalPane? Active { get; internal set; }
    public TerminalPane? Zoomed { get; internal set; }
    public string DisplayTitle => this.Title is { Length: > 0 } ? this.Title : this.Active?.Session?.Buffer.Title is { Length: > 0 } title ? title : this.Active?.Session?.Name ?? TerminalStrings.Terminal;
    public IEnumerable<TerminalPane> Panes() => this.Root?.Panes() ?? [];
    public void Dispose() => this.Root?.Dispose();
}

public sealed class TerminalPane : IDisposable
{
    public TerminalPane(TerminalSession? session = null) { this.Session = session; }
    public TerminalSession? Session { get; }
    public TerminalPane? First { get; internal set; }
    public TerminalPane? Second { get; internal set; }
    public bool Vertical { get; set; }
    public float Ratio { get; set; } = 0.5f;
    public bool Hidden { get; set; }
    public IEnumerable<TerminalPane> Panes()
    {
        if (this.Session is not null) { yield return this; yield break; }
        if (this.First is not null) foreach (var pane in this.First.Panes()) yield return pane;
        if (this.Second is not null) foreach (var pane in this.Second.Panes()) yield return pane;
    }
    public void Dispose()
    {
        this.Session?.Dispose();
        this.First?.Dispose();
        this.Second?.Dispose();
    }
}
