namespace Kaze.UI.Framework.Reactivity;

internal sealed class Memo<T> : IReactiveSource
{
    private readonly Func<T> compute;
    private readonly HashSet<Effect> observers = [];
    private readonly Effect effect;
    private T value = default!;

    public Memo(Func<T> compute)
    {
        this.compute = compute;
        this.effect = new Effect(this.Recompute);
    }

    public T Get()
    {
        ReactiveGraph.Track(this);
        return this.value;
    }

    private void Recompute()
    {
        var previous = this.value;
        this.value = this.compute();
        if (EqualityComparer<T>.Default.Equals(previous, this.value))
        {
            return;
        }

        foreach (var observer in this.observers.ToArray())
        {
            ReactiveGraph.Schedule(observer);
        }
    }

    void IReactiveSource.Subscribe(Effect effect) => this.observers.Add(effect);

    void IReactiveSource.Unsubscribe(Effect effect) => this.observers.Remove(effect);
}
