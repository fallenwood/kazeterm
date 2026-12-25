namespace Kaze.UI.Framework.Reactivity;

public sealed class Effect : IDisposable
{
    private readonly Action action;
    private readonly HashSet<IReactiveSource> sources = [];
    private bool disposed;

    public Effect(Action action) : this(action, false) { }

    internal Effect(Action action, bool weak)
    {
        this.action = action;
        this.Weak = weak;
        this.Run();
    }

    internal bool Weak { get; private set; }

    internal void SetWeak(bool weak)
    {
        if (this.Weak == weak) return;
        foreach (var source in this.sources) source.Unsubscribe(this);
        this.Weak = weak;
        foreach (var source in this.sources) source.Subscribe(this);
    }

    internal void AddSource(IReactiveSource source)
    {
        if (this.sources.Add(source))
        {
            source.Subscribe(this);
        }
    }

    internal void Run()
    {
        if (this.disposed)
        {
            return;
        }

        foreach (var source in this.sources)
        {
            source.Unsubscribe(this);
        }

        this.sources.Clear();
        ReactiveGraph.Observe(this, this.Execute);
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        foreach (var source in this.sources)
        {
            source.Unsubscribe(this);
        }

        this.sources.Clear();
    }

    private bool Execute()
    {
        this.action();
        return true;
    }
}
