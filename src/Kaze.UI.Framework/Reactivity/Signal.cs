namespace Kaze.UI.Framework.Reactivity;

internal sealed class Signal<T> : IReactiveSource
{
    private readonly ReactiveObservers observers = new();
    private T value;

    public Signal(T value)
    {
        this.value = value;
    }

    public T Get()
    {
        ReactiveGraph.Track(this);
        return this.value;
    }

    public void Set(T value)
    {
        if (EqualityComparer<T>.Default.Equals(this.value, value))
        {
            return;
        }

        this.value = value;
        this.observers.Notify();
    }

    void IReactiveSource.Subscribe(Effect effect) => this.observers.Subscribe(effect);

    void IReactiveSource.Unsubscribe(Effect effect) => this.observers.Unsubscribe(effect);
}
