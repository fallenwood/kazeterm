namespace Kaze.UI.Framework.Components;

using SkiaSharp;

public readonly record struct UiPoint(float X, float Y);

public readonly record struct UiRect(float X, float Y, float Width, float Height)
{
    public bool Contains(float x, float y)
        => x >= this.X && x < this.X + this.Width && y >= this.Y && y < this.Y + this.Height;

    public SKRect ToSkRect() => new(this.X, this.Y, this.X + this.Width, this.Y + this.Height);
}

public readonly record struct UiRenderContext(SKCanvas Canvas, UiRect Bounds, object? State = null);

public abstract class UiElement
{
    public string? Key { get; init; }

    public abstract void Render(UiRenderContext context);
}

public abstract class Component
{
    public abstract UiElement Render();
}

public sealed class ComponentElement(Func<Component> component) : UiElement, IDisposable
{
    private Component? instance;
    private UiElement? child;

    public override void Render(UiRenderContext context)
    {
        this.instance ??= component();
        this.child ??= this.instance.Render();
        this.child.Render(context);
    }

    public void Dispose()
    {
        if (this.child is IDisposable child)
        {
            child.Dispose();
        }

        if (this.instance is IDisposable componentDisposable)
        {
            componentDisposable.Dispose();
        }
    }
}
