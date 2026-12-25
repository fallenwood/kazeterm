namespace Kaze.UI.Framework.Tests;

using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed class LayoutTests
{
    [Fact]
    public void Column_distributes_flexible_space_between_fixed_rows()
    {
        var bounds = new List<UiRect>();
        var element = Ui.Column(
            4,
            UiItems.Height(Record(bounds), 20),
            UiItems.Flex(Record(bounds), 1),
            UiItems.Height(Record(bounds), 30));
        using var bitmap = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(bitmap);

        element.Render(new UiRenderContext(canvas, new UiRect(10, 5, 80, 100)));

        Assert.Equal([new UiRect(10, 5, 80, 20), new UiRect(10, 29, 80, 42), new UiRect(10, 75, 80, 30)], bounds);
    }

    [Fact]
    public void Row_honors_flex_weights_and_gaps()
    {
        var bounds = new List<UiRect>();
        var element = Ui.Row(
            6,
            UiItems.Width(Record(bounds), 20),
            UiItems.Flex(Record(bounds), 1),
            UiItems.Flex(Record(bounds), 2));
        using var bitmap = new SKBitmap(100, 30);
        using var canvas = new SKCanvas(bitmap);

        element.Render(new UiRenderContext(canvas, new UiRect(0, 0, 140, 30)));

        Assert.Equal([new UiRect(0, 0, 20, 30), new UiRect(26, 0, 36, 30), new UiRect(68, 0, 72, 30)], bounds);
    }

    [Fact]
    public void Padding_and_alignment_compose_child_bounds()
    {
        var bounds = new List<UiRect>();
        var element = Ui.Padding(
            new UiThickness(10, 5),
            Ui.Align(UiAlignment.End, UiAlignment.Center, Record(bounds), 20, 10));
        using var bitmap = new SKBitmap(100, 60);
        using var canvas = new SKCanvas(bitmap);

        element.Render(new UiRenderContext(canvas, new UiRect(0, 0, 100, 60)));

        Assert.Equal(new UiRect(70, 25, 20, 10), Assert.Single(bounds));
    }

    [Fact]
    public void Layout_items_can_fix_both_axes()
    {
        var bounds = new List<UiRect>();
        var element = Ui.Row(
            UiItems.Fixed(Record(bounds), 24, 12));
        using var bitmap = new SKBitmap(100, 60);
        using var canvas = new SKCanvas(bitmap);

        element.Render(new UiRenderContext(canvas, new UiRect(5, 7, 100, 60)));

        Assert.Equal(new UiRect(5, 7, 24, 12), Assert.Single(bounds));
    }

    private static UiElement Record(List<UiRect> bounds)
        => Ui.Custom(context => bounds.Add(context.Bounds));
}
