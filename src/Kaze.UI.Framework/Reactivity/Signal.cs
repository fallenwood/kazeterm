namespace Kaze.UI.Framework.Reactivity;

internal sealed class Signal<T> : IReactiveSource
{
    private readonly HashSet<Effect> observers = [];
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
        foreach (var observer in this.observers.ToArray())
        {
            ReactiveGraph.Schedule(observer);
        }
    }

    void IReactiveSource.Subscribe(Effect effect) => this.observers.Add(effect);

    void IReactiveSource.Unsubscribe(Effect effect) => this.observers.Remove(effect);
}
