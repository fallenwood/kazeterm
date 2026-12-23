namespace Kaze.UI.Framework.Reactivity;

internal interface IReactiveSource
{
    void Subscribe(Effect effect);

    void Unsubscribe(Effect effect);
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
