namespace Kaze.UI.Framework.Components;

using SkiaSharp;

public sealed class UiRoot : IDisposable
{
    private readonly Component component;
    private readonly UiElement child;
    private bool disposed;

    public UiRoot(Component component)
    {
        this.component = component;
        this.child = component.Render();
    }

    public static UiRoot Mount(Func<UiElement> render)
        => new(new FunctionComponent(render));

    public static UiRoot Mount(Component component) => new(component);

    public Component Component => this.component;

    public UiElement Child => this.child;

    public void Render(SKCanvas canvas, UiRect bounds, object? state = null)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        this.child.Render(new UiRenderContext(canvas, bounds, state));
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        if (this.component is IDisposable disposable)
        {
            disposable.Dispose();
        }

        if (this.child is IDisposable childDisposable)
        {
            childDisposable.Dispose();
        }
    }

    private sealed class FunctionComponent(Func<UiElement> render) : Component
    {
        public override UiElement Render() => render();
    }
}
