namespace Kaze.Terminal.VT;

public sealed class TerminalConfigurationWatcher : IDisposable
{
    private readonly object gate = new();
    private readonly TerminalConfiguration config;
    private readonly string path;
    private readonly int debounce;
    private readonly Dictionary<string, FileSystemWatcher> watchers = new(TerminalKazeConfiguration.PathComparer);
    private readonly HashSet<string> files = new(TerminalKazeConfiguration.PathComparer);
    private readonly Dictionary<string, string> contents = new(TerminalKazeConfiguration.PathComparer);
    private readonly HashSet<string> failed = new(TerminalKazeConfiguration.PathComparer);
    private Timer? timer;
    private bool exists;
    private bool disposed;
    private string? error;

    public event Action? Changed;
    public string? Error { get { lock (this.gate) return this.error; } }

    public TerminalConfigurationWatcher(TerminalConfiguration config, string? path = null, int debounceMilliseconds = 150)
    {
        if (debounceMilliseconds < 0) throw new ArgumentOutOfRangeException(nameof(debounceMilliseconds));
        this.config = config;
        this.path = Path.GetFullPath(path ?? TerminalConfiguration.ConfigurationPath);
        this.debounce = debounceMilliseconds;
        this.files.Add(this.path);
        this.exists = File.Exists(this.path);
        try { config.InitializeTracking(this.path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { this.error = exception.Message; }
        try { this.Capture(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { this.error = exception.Message; }
        this.RefreshWatchers();
    }

    public bool Reload()
    {
        lock (this.gate)
        {
            if (this.disposed) return false;
            var changed = false;
            try
            {
                var discovered = TerminalKazeConfiguration.DiscoverFiles(this.path);
                this.files.UnionWith(discovered);
                this.RefreshWatchers();
                if (!File.Exists(this.path) && this.exists) throw new FileNotFoundException(TerminalStrings.ConfigurationFileMissing(this.path), this.path);
                var (effective, tracked) = TerminalKazeConfiguration.ReadEffective(this.path);
                var latest = new Dictionary<string, string>(TerminalKazeConfiguration.PathComparer);
                foreach (var file in tracked)
                    if (File.Exists(file)) latest[file] = File.ReadAllText(file);
                if (latest.Count != this.contents.Count || latest.Any(entry => !this.contents.TryGetValue(entry.Key, out var value) || value != entry.Value))
                {
                    changed = this.config.Reload(this.path);
                    this.contents.Clear();
                    foreach (var entry in latest) this.contents[entry.Key] = entry.Value;
                }
                this.files.Clear();
                this.files.UnionWith(tracked);
                this.exists = File.Exists(this.path);
                if (this.error is not null) { this.error = null; changed = true; }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (this.error != exception.Message) { this.error = exception.Message; changed = true; }
            }
            this.RefreshWatchers();
            return changed;
        }
    }

    public void Save()
    {
        lock (this.gate)
        {
            this.Reload();
            if (this.error is { } failure && File.Exists(this.path)) throw new IOException(failure);
            this.Record(this.config.SaveTracked(this.path));
            if (this.error is not null) this.error = null;
        }
    }

    public void SaveWindowSize(int width, int height)
    {
        lock (this.gate)
        {
            this.Reload();
            if (this.error is { } failure) throw new IOException(failure);
            this.Record(this.config.SaveWindowSizeTracked(this.path, width, height));
        }
    }

    public void MarkConflict(string field)
    {
        lock (this.gate) this.config.MarkConflict(field);
    }

    private void Record(string? content)
    {
        if (content is null) return;
        this.contents[this.path] = content;
        this.exists = true;
        this.files.Add(this.path);
        this.RefreshWatchers();
    }

    private void Capture()
    {
        var tracked = TerminalKazeConfiguration.DiscoverFiles(this.path);
        this.files.UnionWith(tracked);
        foreach (var file in tracked)
        {
            if (File.Exists(file)) this.contents[file] = File.ReadAllText(file);
        }
        _ = TerminalKazeConfiguration.ReadEffective(this.path);
    }

    private void RefreshWatchers()
    {
        var directories = new Dictionary<string, bool>(TerminalKazeConfiguration.PathComparer);
        foreach (var file in this.files)
        {
            var directory = Path.GetDirectoryName(file)!;
            var ancestor = directory;
            while (!Directory.Exists(ancestor))
            {
                var parent = Path.GetDirectoryName(ancestor);
                if (parent is null) break;
                ancestor = parent;
            }
            if (!Directory.Exists(ancestor)) continue;
            directories[ancestor] = directories.GetValueOrDefault(ancestor) || !TerminalKazeConfiguration.PathComparer.Equals(ancestor, directory);
        }
        foreach (var (directory, recursive) in directories)
        {
            if (this.watchers.TryGetValue(directory, out var watcher))
            {
                if (watcher.IncludeSubdirectories != recursive) watcher.IncludeSubdirectories = recursive;
                continue;
            }
            if (this.failed.Contains(directory)) continue;
            try
            {
                watcher = new FileSystemWatcher(directory) { IncludeSubdirectories = recursive, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
                watcher.Changed += (_, args) => this.Schedule(args.FullPath);
                watcher.Created += (_, args) => this.Schedule(args.FullPath);
                watcher.Deleted += (_, args) => this.Schedule(args.FullPath);
                watcher.Renamed += (_, args) => { this.Schedule(args.OldFullPath); this.Schedule(args.FullPath); };
                watcher.Error += (_, args) => this.ScheduleError(args.GetException());
                watcher.EnableRaisingEvents = true;
                this.watchers[directory] = watcher;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                this.failed.Add(directory);
                this.error = exception.Message;
            }
        }
        foreach (var (directory, watcher) in this.watchers.ToArray())
        {
            if (directories.ContainsKey(directory)) continue;
            watcher.Dispose();
            this.watchers.Remove(directory);
        }
    }

    private void Schedule(string path)
    {
        lock (this.gate)
        {
            if (this.disposed || !this.files.Any(file => TerminalKazeConfiguration.PathComparer.Equals(file, path) || IsAncestor(path, file))) return;
            this.timer ??= new Timer(_ =>
            {
                Action? handlers;
                lock (this.gate)
                {
                    if (this.disposed) return;
                    try
                    {
                        if (this.exists == File.Exists(this.path) && this.files.All(file => File.Exists(file) ? this.contents.TryGetValue(file, out var value) && value == File.ReadAllText(file) : !this.contents.ContainsKey(file))) return;
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
                    handlers = this.Changed;
                }
                handlers?.Invoke();
            }, null, Timeout.Infinite, Timeout.Infinite);
            this.timer.Change(this.debounce, Timeout.Infinite);
        }
    }

    private static bool IsAncestor(string directory, string file)
    {
        var parent = Path.GetDirectoryName(file);
        while (parent is not null)
        {
            if (TerminalKazeConfiguration.PathComparer.Equals(directory, parent)) return true;
            parent = Path.GetDirectoryName(parent);
        }
        return false;
    }

    private void ScheduleError(Exception exception)
    {
        lock (this.gate)
        {
            if (this.disposed) return;
            this.error = exception.Message;
            this.Schedule(this.path);
        }
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            if (this.disposed) return;
            this.disposed = true;
            this.timer?.Dispose();
            foreach (var watcher in this.watchers.Values) watcher.Dispose();
            this.watchers.Clear();
        }
    }
}
