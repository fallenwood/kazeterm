namespace Kaze.UI.Framework.Reactivity;

internal sealed class Memo<T> : IReactiveSource
{
    private readonly Func<T> compute;
    private readonly ReactiveObservers observers;
    private readonly Effect effect;
    private T value = default!;

    public Memo(Func<T> compute)
    {
        this.compute = compute;
        // Ordinary observers must keep the memo alive even when its accessor is discarded.
        this.observers = new ReactiveObservers(strong => this.effect?.SetWeak(!strong));
        this.effect = new Effect(this.Recompute, true);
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

        this.observers.Notify();
    }

    void IReactiveSource.Subscribe(Effect effect) => this.observers.Subscribe(effect);

    void IReactiveSource.Unsubscribe(Effect effect) => this.observers.Unsubscribe(effect);
}
