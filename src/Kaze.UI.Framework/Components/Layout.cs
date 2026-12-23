namespace Kaze.UI.Framework.Components;

public readonly record struct UiThickness(float Left, float Top, float Right, float Bottom)
{
    public UiThickness(float value) : this(value, value, value, value)
    {
    }

    public UiThickness(float horizontal, float vertical) : this(horizontal, vertical, horizontal, vertical)
    {
    }

    public float Horizontal => this.Left + this.Right;

    public float Vertical => this.Top + this.Bottom;
}

public enum UiAlignment
{
    Start,
    Center,
    End,
    Stretch
}

public readonly record struct UiLayoutItem
{
    public UiLayoutItem(
        UiElement element,
        float? width = null,
        float? height = null,
        float flex = 1,
        float minWidth = 0,
        float minHeight = 0,
        float maxWidth = float.PositiveInfinity,
        float maxHeight = float.PositiveInfinity)
    {
        this.Element = element;
        this.Width = width;
        this.Height = height;
        this.Flex = Math.Max(0, flex);
        this.MinWidth = Math.Max(0, minWidth);
        this.MinHeight = Math.Max(0, minHeight);
        this.MaxWidth = Math.Max(0, maxWidth);
        this.MaxHeight = Math.Max(0, maxHeight);
    }

    public UiElement Element { get; }

    public float? Width { get; }

    public float? Height { get; }

    public float Flex { get; }

    public float MinWidth { get; }

    public float MinHeight { get; }

    public float MaxWidth { get; }

    public float MaxHeight { get; }

    public static implicit operator UiLayoutItem(UiElement element) => new(element);
}

public static class UiItems
{
    public static UiLayoutItem Fixed(UiElement element, float width, float height)
        => new(element, width, height, flex: 0);

    public static UiLayoutItem Square(UiElement element, float size)
        => Fixed(element, size, size);

    public static UiLayoutItem Width(UiElement element, float width)
        => new(element, width, flex: 0);

    public static UiLayoutItem Height(UiElement element, float height)
        => new(element, height: height, flex: 0);

    public static UiLayoutItem Flex(
        UiElement element,
        float weight = 1,
        float minWidth = 0,
        float minHeight = 0,
        float maxWidth = float.PositiveInfinity,
        float maxHeight = float.PositiveInfinity)
        => new(element, flex: weight, minWidth: minWidth, minHeight: minHeight, maxWidth: maxWidth, maxHeight: maxHeight);
}

internal sealed class StackLayoutElement(bool horizontal, float gap, IReadOnlyList<UiLayoutItem> children) : UiElement, IDisposable
{
    public override void Render(UiRenderContext context)
    {
        var bounds = context.Bounds;
        var spacing = Math.Max(0, gap) * Math.Max(0, children.Count - 1);
        var available = Math.Max(0, (horizontal ? bounds.Width : bounds.Height) - spacing);
        var fixedMain = 0f;
        var totalFlex = 0f;
        foreach (var child in children)
        {
            var fixedSize = horizontal ? child.Width : child.Height;
            if (fixedSize is { } value)
            {
                fixedMain += ClampMain(child, value, horizontal);
            }
            else
            {
                totalFlex += child.Flex;
            }
        }

        var flexibleMain = Math.Max(0, available - fixedMain);
        var position = horizontal ? bounds.X : bounds.Y;
        foreach (var child in children)
        {
            var fixedSize = horizontal ? child.Width : child.Height;
            var main = fixedSize is { } value
                ? ClampMain(child, value, horizontal)
                : totalFlex > 0
                    ? ClampMain(child, flexibleMain * child.Flex / totalFlex, horizontal)
                    : 0;
            var cross = horizontal
                ? child.Height ?? bounds.Height
                : child.Width ?? bounds.Width;
            var childBounds = horizontal
                ? new UiRect(position, bounds.Y, main, ClampCross(child, cross, horizontal))
                : new UiRect(bounds.X, position, ClampCross(child, cross, horizontal), main);
            child.Element.Render(context with { Bounds = childBounds });
            position += main + Math.Max(0, gap);
        }
    }

    public void Dispose()
    {
        foreach (var child in children.Select(item => item.Element).OfType<IDisposable>())
        {
            child.Dispose();
        }
    }

    private static float ClampMain(UiLayoutItem item, float value, bool horizontal)
        => horizontal
            ? Math.Clamp(value, item.MinWidth, item.MaxWidth)
            : Math.Clamp(value, item.MinHeight, item.MaxHeight);

    private static float ClampCross(UiLayoutItem item, float value, bool horizontal)
        => horizontal
            ? Math.Clamp(value, item.MinHeight, item.MaxHeight)
            : Math.Clamp(value, item.MinWidth, item.MaxWidth);
}

internal sealed class PaddingElement(UiThickness thickness, UiElement child) : UiElement, IDisposable
{
    public override void Render(UiRenderContext context)
    {
        var bounds = context.Bounds;
        child.Render(context with
        {
            Bounds = new UiRect(
                bounds.X + thickness.Left,
                bounds.Y + thickness.Top,
                Math.Max(0, bounds.Width - thickness.Horizontal),
                Math.Max(0, bounds.Height - thickness.Vertical))
        });
    }

    public void Dispose()
    {
        if (child is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}

internal sealed class AlignElement(
    UiAlignment horizontal,
    UiAlignment vertical,
    float? width,
    float? height,
    UiElement child) : UiElement, IDisposable
{
    public override void Render(UiRenderContext context)
    {
        var bounds = context.Bounds;
        var childWidth = width ?? bounds.Width;
        var childHeight = height ?? bounds.Height;
        var x = horizontal switch
        {
            UiAlignment.Center => bounds.X + (bounds.Width - childWidth) / 2,
            UiAlignment.End => bounds.X + bounds.Width - childWidth,
            _ => bounds.X
        };
        var y = vertical switch
        {
            UiAlignment.Center => bounds.Y + (bounds.Height - childHeight) / 2,
            UiAlignment.End => bounds.Y + bounds.Height - childHeight,
            _ => bounds.Y
        };
        if (horizontal == UiAlignment.Stretch)
        {
            childWidth = bounds.Width;
        }

        if (vertical == UiAlignment.Stretch)
        {
            childHeight = bounds.Height;
        }

        child.Render(context with
        {
            Bounds = new UiRect(x, y, Math.Max(0, childWidth), Math.Max(0, childHeight))
        });
    }

    public void Dispose()
    {
        if (child is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
