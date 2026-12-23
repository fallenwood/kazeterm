namespace Kaze.UI.Framework.Components;

using SkiaSharp;

public static class Ui
{
    public static UiElement Fragment(params UiElement[] children) => new FragmentElement(children);

    public static UiElement Row(float gap, params UiLayoutItem[] children)
        => new StackLayoutElement(true, gap, children);

    public static UiElement Row(params UiElement[] children)
        => Row(0, children.Select(child => (UiLayoutItem)child).ToArray());

    public static UiElement Row(params UiLayoutItem[] children) => Row(0, children);

    public static UiElement Column(float gap, params UiLayoutItem[] children)
        => new StackLayoutElement(false, gap, children);

    public static UiElement Column(params UiElement[] children)
        => Column(0, children.Select(child => (UiLayoutItem)child).ToArray());

    public static UiElement Column(params UiLayoutItem[] children) => Column(0, children);

    public static UiElement Stack(params UiElement[] children) => new FragmentElement(children);

    public static UiElement Padding(UiThickness thickness, UiElement child) => new PaddingElement(thickness, child);

    public static UiElement Padding(float value, UiElement child) => Padding(new UiThickness(value), child);

    public static UiElement Align(
        UiAlignment horizontal,
        UiAlignment vertical,
        UiElement child,
        float? width = null,
        float? height = null)
        => new AlignElement(horizontal, vertical, width, height, child);

    public static UiElement Spacer() => Custom(_ => { });

    public static UiElement FillBox(Func<SKColor> color, Func<float>? radius = null)
        => new FillBoxElement(color, radius);

    public static UiElement Component(Func<Component> component) => new ComponentElement(component);

    public static UiElement Show(Func<bool> condition, UiElement child, UiElement? fallback = null)
        => new ConditionalElement(condition, child, fallback);

    public static UiElement Custom(Action<UiRenderContext> render) => new CustomElement(render);

    public static UiElement Box(Func<UiRect> bounds, Func<SKColor> color, Func<float>? radius = null)
        => new BoxElement(bounds, color, radius);

    public static UiElement Text(
        Func<string> value,
        Func<UiPoint> position,
        Func<SKFont> font,
        Func<SKColor> color,
        Func<float>? opacity = null)
        => new TextElement(value, position, font, color, opacity);

    public static UiElement Hit(Func<UiRect> bounds, Action<UiRect>? register = null, object? tag = null)
        => new HitElement(bounds, register, tag);

    public static UiElement Clip(Func<UiRect> bounds, UiElement child) => new ClipElement(bounds, child);
}

internal sealed class FragmentElement(IReadOnlyList<UiElement> children) : UiElement, IDisposable
{
    public override void Render(UiRenderContext context)
    {
        foreach (var child in children)
        {
            child.Render(context);
        }
    }

    public void Dispose()
    {
        foreach (var child in children.OfType<IDisposable>())
        {
            child.Dispose();
        }
    }
}

internal sealed class ConditionalElement(Func<bool> condition, UiElement child, UiElement? fallback) : UiElement, IDisposable
{
    public override void Render(UiRenderContext context)
        => (condition() ? child : fallback)?.Render(context);

    public void Dispose()
    {
        if (child is IDisposable disposable)
        {
            disposable.Dispose();
        }

        if (fallback is IDisposable fallbackDisposable)
        {
            fallbackDisposable.Dispose();
        }
    }
}

internal sealed class CustomElement(Action<UiRenderContext> render) : UiElement
{
    public override void Render(UiRenderContext context) => render(context);
}

internal sealed class FillBoxElement(Func<SKColor> color, Func<float>? radius) : UiElement, IDisposable
{
    private readonly SKPaint paint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };

    public override void Render(UiRenderContext context)
    {
        if (context.Bounds.Width <= 0 || context.Bounds.Height <= 0)
        {
            return;
        }

        this.paint.Color = color();
        var rect = context.Bounds.ToSkRect();
        var corner = Math.Max(0, radius?.Invoke() ?? 0);
        if (corner > 0)
        {
            context.Canvas.DrawRoundRect(rect, corner, corner, this.paint);
        }
        else
        {
            context.Canvas.DrawRect(rect, this.paint);
        }
    }

    public void Dispose() => this.paint.Dispose();
}

internal sealed class BoxElement(Func<UiRect> bounds, Func<SKColor> color, Func<float>? radius) : UiElement, IDisposable
{
    private readonly SKPaint paint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };

    public override void Render(UiRenderContext context)
    {
        var rect = bounds();
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        this.paint.Color = color();
        var corner = Math.Max(0, radius?.Invoke() ?? 0);
        if (corner > 0)
        {
            context.Canvas.DrawRoundRect(rect.ToSkRect(), corner, corner, this.paint);
        }
        else
        {
            context.Canvas.DrawRect(rect.ToSkRect(), this.paint);
        }
    }

    public void Dispose() => this.paint.Dispose();
}

internal sealed class TextElement(
    Func<string> value,
    Func<UiPoint> position,
    Func<SKFont> font,
    Func<SKColor> color,
    Func<float>? opacity) : UiElement, IDisposable
{
    private readonly SKPaint paint = new() { IsAntialias = true };

    public override void Render(UiRenderContext context)
    {
        var alpha = Math.Clamp(opacity?.Invoke() ?? 1, 0, 1);
        if (alpha <= 0)
        {
            return;
        }

        var point = position();
        this.paint.Color = color().WithAlpha((byte)(alpha * 255));
        context.Canvas.DrawText(value(), point.X, point.Y, SKTextAlign.Left, font(), this.paint);
    }

    public void Dispose() => this.paint.Dispose();
}

internal sealed class HitElement(Func<UiRect> bounds, Action<UiRect>? register, object? tag) : UiElement
{
    public object? Tag => tag;

    public override void Render(UiRenderContext context)
    {
        var rect = bounds();
        if (rect.Width > 0 && rect.Height > 0)
        {
            register?.Invoke(rect);
        }
    }
}

internal sealed class ClipElement(Func<UiRect> bounds, UiElement child) : UiElement, IDisposable
{
    public override void Render(UiRenderContext context)
    {
        var save = context.Canvas.Save();
        context.Canvas.ClipRect(bounds().ToSkRect());
        child.Render(context);
        context.Canvas.RestoreToCount(save);
    }

    public void Dispose()
    {
        if (child is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
