namespace Kaze.UI.Framework.Tests;

using Kaze.UI.Framework.Components;
using Kaze.UI.Framework.Reactivity;
using SkiaSharp;

public sealed class SolidUiTests
{
    [Fact]
    public void Signals_track_effects_and_coalesce_batched_updates()
    {
        var (left, setLeft) = Solid.CreateSignal(1);
        var (right, setRight) = Solid.CreateSignal(2);
        var observed = new List<int>();
        using var effect = Solid.CreateEffect(() => observed.Add(left() + right()));

        Solid.Batch(() =>
        {
            setLeft(3);
            setRight(4);
        });

        Assert.Equal([3, 7], observed);
    }

    [Fact]
    public void Memos_are_fine_grained_and_stop_propagating_equal_values()
    {
        var (value, setValue) = Solid.CreateSignal(1);
        var doubled = Solid.CreateMemo(() => value() % 2 == 0 ? 2 : 1);
        var observed = new List<int>();
        using var effect = Solid.CreateEffect(() => observed.Add(doubled()));

        setValue(3);
        setValue(4);
        setValue(6);

        Assert.Equal([1, 2], observed);
    }

    [Fact]
    public void Components_mount_once_while_accessors_are_read_during_each_frame()
    {
        var (color, setColor) = Solid.CreateSignal(SKColors.Red);
        var builds = 0;
        var draws = 0;
        using var root = UiRoot.Mount(() =>
        {
            builds++;
            return Ui.Custom(context =>
            {
                draws++;
                using var paint = new SKPaint { Color = color() };
                context.Canvas.DrawRect(0, 0, 1, 1, paint);
            });
        });
        using var bitmap = new SKBitmap(1, 1);
        using var canvas = new SKCanvas(bitmap);

        root.Render(canvas, new UiRect(0, 0, 1, 1));
        setColor(SKColors.Blue);
        root.Render(canvas, new UiRect(0, 0, 1, 1));

        Assert.Equal(1, builds);
        Assert.Equal(2, draws);
    }
}
