namespace Kaze.UI.Framework.Reactivity;

public sealed class Effect : IDisposable
{
    private readonly Action action;
    private readonly HashSet<IReactiveSource> sources = [];
    private bool disposed;

    public Effect(Action action)
    {
        this.action = action;
        this.Run();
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
