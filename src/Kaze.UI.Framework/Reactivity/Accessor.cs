namespace Kaze.UI.Framework.Reactivity;

public delegate T Accessor<out T>();

public delegate void Setter<in T>(T value);

public static class Solid
{
    public static (Accessor<T> Get, Setter<T> Set) CreateSignal<T>(T initialValue)
    {
        var signal = new Signal<T>(initialValue);
        return (signal.Get, signal.Set);
    }

    public static Accessor<T> CreateMemo<T>(Func<T> value)
    {
        var memo = new Memo<T>(value);
        return memo.Get;
    }

    public static IDisposable CreateEffect(Action effect)
        => new Effect(effect);

    public static T Untrack<T>(Func<T> value)
        => ReactiveGraph.Untrack(value);

    public static void Batch(Action action)
        => ReactiveGraph.Batch(action);
}
