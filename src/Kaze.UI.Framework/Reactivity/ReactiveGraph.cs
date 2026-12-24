namespace Kaze.UI.Framework.Reactivity;

internal interface IReactiveSource
{
    void Subscribe(Effect effect);

    void Unsubscribe(Effect effect);
}

internal sealed class ReactiveObservers(Action<bool>? strongChanged = null)
{
    private readonly HashSet<Effect> observers = [];
    private readonly List<WeakReference<Effect>> weakObservers = [];

    public void Subscribe(Effect effect)
    {
        if (!effect.Weak)
        {
            var previous = this.observers.Count > 0;
            this.observers.Add(effect);
            if (!previous) strongChanged?.Invoke(true);
            return;
        }

        this.Prune();
        if (!this.weakObservers.Any(reference => reference.TryGetTarget(out var target) && target == effect))
        {
            this.weakObservers.Add(new WeakReference<Effect>(effect));
        }
    }

    public void Unsubscribe(Effect effect)
    {
        if (!effect.Weak)
        {
            var previous = this.observers.Count > 0;
            this.observers.Remove(effect);
            if (previous && this.observers.Count == 0) strongChanged?.Invoke(false);
            return;
        }

        this.weakObservers.RemoveAll(reference => !reference.TryGetTarget(out var target) || target == effect);
    }

    public void Notify()
    {
        this.Prune();
        var effects = new List<Effect>(this.observers);
        foreach (var reference in this.weakObservers)
        {
            if (reference.TryGetTarget(out var effect))
            {
                effects.Add(effect);
            }
        }
        foreach (var effect in effects)
        {
            ReactiveGraph.Schedule(effect);
        }
    }

    private void Prune() => this.weakObservers.RemoveAll(reference => !reference.TryGetTarget(out _));
}

internal static class ReactiveGraph
{
    [ThreadStatic]
    private static Effect? observer;

    [ThreadStatic]
    private static List<Effect>? pending;

    [ThreadStatic]
    private static int batchDepth;

    public static void Track(IReactiveSource source)
    {
        if (observer is not null)
        {
            observer.AddSource(source);
        }
    }

    public static T Observe<T>(Effect effect, Func<T> action)
    {
        var previous = observer;
        observer = effect;
        try
        {
            return action();
        }
        finally
        {
            observer = previous;
        }
    }

    public static T Untrack<T>(Func<T> action)
    {
        var previous = observer;
        observer = null;
        try
        {
            return action();
        }
        finally
        {
            observer = previous;
        }
    }

    public static void Batch(Action action)
    {
        batchDepth++;
        try
        {
            action();
        }
        finally
        {
            batchDepth--;
            if (batchDepth == 0)
            {
                Flush();
            }
        }
    }

    public static void Schedule(Effect effect)
    {
        if (batchDepth > 0)
        {
            pending ??= [];
            if (!pending.Contains(effect))
            {
                pending.Add(effect);
            }

            return;
        }

        effect.Run();
    }

    private static void Flush()
    {
        var effects = pending;
        pending = null;
        if (effects is null)
        {
            return;
        }

        foreach (var effect in effects)
        {
            effect.Run();
        }
    }
}
