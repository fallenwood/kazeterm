namespace Kaze.Terminal.Tests;

using System.Numerics;
using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TabDragReordersOnEdgesAndGroupsOnCenters(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second");
        var third = app.layout.Add(shell: "kaze-missing-shell", title: "Third");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        var thirdRect = app.State.tabRects.Single(value => value.Tab == third).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(thirdRect.MidX, thirdRect.MidY), MouseButton.Left);
        var before = vertical ? new SKPoint(firstRect.MidX, firstRect.Top + 4) : new SKPoint(firstRect.Left + 5, firstRect.MidY);
        app.inputController.Mouse.MouseMove(MouseAt(before.X, before.Y), new Vector2(before.X, before.Y));
        Assert.Equal(TerminalTabDropKind.Before, app.manager.Drag?.Drop.Kind);
        app.inputController.Mouse.MouseUp(MouseAt(before.X, before.Y), MouseButton.Left);
        Assert.Equal(new[] { third, first, second }, app.layout.Tabs);
        Assert.Same(third, app.layout.Active);
        Assert.Null(app.manager.Drag);

        app.ui.Render(canvas, bounds);
        thirdRect = app.State.tabRects.Single(value => value.Tab == third).Rect;
        firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(thirdRect.MidX, thirdRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(firstRect.MidX, firstRect.MidY), new Vector2(firstRect.MidX, firstRect.MidY));
        Assert.Equal(TerminalTabDropKind.Group, app.manager.Drag?.Drop.Kind);
        app.ui.Render(canvas, bounds);
        Assert.NotEqual(app.State.Palette.Chrome, bitmap.GetPixel((int)firstRect.Left + 1, (int)firstRect.MidY));
        app.inputController.Mouse.MouseUp(MouseAt(firstRect.MidX, firstRect.MidY), MouseButton.Left);
        Assert.Equal("Group 1", third.Group);
        Assert.Equal(third.Group, first.Group);
        Assert.Null(second.Group);
        Assert.Equal(new[] { third, first, second }, app.layout.Tabs);

        app.ui.Render(canvas, bounds);
        thirdRect = app.State.tabRects.Single(value => value.Tab == third).Rect;
        var secondRect = app.State.tabRects.Single(value => value.Tab == second).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(thirdRect.MidX, thirdRect.MidY), MouseButton.Left);
        var after = vertical ? new SKPoint(secondRect.MidX, secondRect.Bottom - 4) : new SKPoint(secondRect.Right - 5, secondRect.MidY);
        app.inputController.Mouse.MouseMove(MouseAt(after.X, after.Y), new Vector2(after.X, after.Y));
        app.inputController.Mouse.MouseUp(MouseAt(after.X, after.Y), MouseButton.Left);
        Assert.Null(third.Group);
        Assert.Equal("Group 1", first.Group);
        Assert.Equal(new[] { first, second, third }, app.layout.Tabs);
    }

    [Fact]
    public void TabDragCanJoinExistingGroupsAndUngroupInEmptySpace()
    {
        using var app = MouseApplication();
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second", group: "Work");
        var third = app.layout.Add(shell: "kaze-missing-shell", title: "Third");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var thirdRect = app.State.tabRects.Single(value => value.Tab == third).Rect;
        var firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(thirdRect.MidX, thirdRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(firstRect.MidX, firstRect.MidY), new Vector2(firstRect.MidX, firstRect.MidY));
        app.inputController.Mouse.MouseUp(MouseAt(firstRect.MidX, firstRect.MidY), MouseButton.Left);
        Assert.Equal("Work", third.Group);
        Assert.Equal(new[] { first, third, second }, app.layout.Tabs);

        app.ui.Render(canvas, bounds);
        thirdRect = app.State.tabRects.Single(value => value.Tab == third).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(thirdRect.MidX, thirdRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(700, 20), new Vector2(700, 20));
        Assert.Equal(TerminalTabDropKind.End, app.manager.Drag?.Drop.Kind);
        app.inputController.Mouse.MouseUp(MouseAt(700, 20), MouseButton.Left);
        Assert.Null(third.Group);
        Assert.Equal(new[] { first, second, third }, app.layout.Tabs);
        Assert.Equal("Work", first.Group);
        Assert.Equal("Work", second.Group);
    }

    [Fact]
    public void TabDragTransfersOnReleaseAndKeepsTheLivePane()
    {
        using var source = MouseApplication();
        using var target = HeadlessWindow.Application(new LaunchOptions { Restore = false }, source.manager, source.config);
        var tab = source.layout.Add(shell: "kaze-missing-shell", title: "Transfer");
        var pane = tab.Active;
        var existing = target.layout.Add(shell: "kaze-missing-shell", title: "Existing");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        source.ui.Render(canvas, bounds);
        target.ui.Render(canvas, bounds);
        var sourceRect = source.State.tabRects.Single(value => value.Tab == tab).Rect;
        var targetRect = target.State.tabRects.Single(value => value.Tab == existing).Rect;
        source.inputController.Mouse.MouseDown(MouseAt(sourceRect.MidX, sourceRect.MidY), MouseButton.Left);
        target.inputController.Mouse.MouseMove(MouseAt(targetRect.Left + 5, targetRect.MidY), new Vector2(targetRect.Left + 5, targetRect.MidY));
        Assert.Same(tab, source.layout.Active);
        Assert.DoesNotContain(target.layout.Tabs, value => value == tab);
        Assert.Equal(TerminalTabDropKind.Before, source.manager.Drag?.Drop.Kind);
        target.inputController.Mouse.MouseUp(MouseAt(targetRect.Left + 5, targetRect.MidY), MouseButton.Left);
        Assert.Same(tab, target.layout.Active);
        Assert.Same(pane, tab.Active);
        Assert.Empty(source.layout.Tabs);
        Assert.Equal(new[] { tab, existing }, target.layout.Tabs);
        Assert.Null(source.manager.Drag);
        Assert.True(source.closing);
        Assert.Null(source.State.overlay);
    }

    [Fact]
    public void TabDragPreviewsNewWindowAndCreatesItWithoutAnotherShell()
    {
        using var app = MouseApplication();
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second");
        var pane = second.Active;
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var rect = app.State.tabRects.Single(value => value.Tab == second).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(rect.MidX, rect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(400, 150), new Vector2(400, 150));
        Assert.Equal(TerminalTabDropKind.NewWindow, app.manager.Drag?.Drop.Kind);
        app.ui.Render(canvas, bounds);
        Assert.NotEqual(app.State.Palette.Background, bitmap.GetPixel(420, 168));
        app.inputController.Mouse.ClearTabDrag(app.manager.Drag!);
        Assert.Same(second, app.layout.Active);
        Assert.Equal(new[] { first, second }, app.layout.Tabs);

        using var window = app.NewWindow(second, (300, 200), initialize: false);
        Assert.NotSame(app, window);
        Assert.Equal(new[] { second }, window.layout.Tabs);
        Assert.Same(pane, window.layout.Active!.Active);
        Assert.Equal(new[] { first }, app.layout.Tabs);
    }

    [Fact]
    public void TabClickAndEscapeDoNotReorderOrCreateAWindow()
    {
        using var app = MouseApplication();
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var rect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(rect.MidX, rect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseUp(MouseAt(rect.MidX, rect.MidY), MouseButton.Left);
        Assert.Null(app.manager.Drag);
        Assert.Null(first.Group);
        Assert.Equal(new[] { first, second }, app.layout.Tabs);
        app.inputController.Mouse.MouseDown(MouseAt(rect.MidX, rect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(400, 150), new Vector2(400, 150));
        Assert.True(app.manager.Drag?.Started);
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.Escape, 0);
        app.inputController.Mouse.MouseUp(MouseAt(400, 150), MouseButton.Left);
        Assert.Equal(1, app.manager.Count);
        Assert.Equal(new[] { first, second }, app.layout.Tabs);
    }

    [Fact]
    public void TabPlacementKeepsOtherGroupsContiguousAndActiveTabStable()
    {
        using var layout = new TerminalLayout();
        var first = layout.Add(shell: "kaze-missing-shell", title: "First", group: "A");
        var second = layout.Add(shell: "kaze-missing-shell", title: "Second", group: "B");
        var third = layout.Add(shell: "kaze-missing-shell", title: "Third", group: "B");
        var fourth = layout.Add(shell: "kaze-missing-shell", title: "Fourth");
        layout.Activate(3);
        layout.PlaceTab(first, second, TerminalTabPlacement.After);
        Assert.Equal(new[] { second, third, first, fourth }, layout.Tabs);
        Assert.Null(first.Group);
        Assert.Same(fourth, layout.Active);
        layout.PlaceTab(first, second, TerminalTabPlacement.Group, true);
        Assert.Equal("B", first.Group);
        Assert.Equal(new[] { second, first, third, fourth }, layout.Tabs);
        first.Group = " ";
        Assert.Null(first.Group);
        layout.PlaceTab(first, fourth, TerminalTabPlacement.Group);
        Assert.Equal("Group 1", first.Group);
        Assert.Equal(first.Group, fourth.Group);
        Assert.NotEqual(TerminalChromeComponent.GroupColor("Group 1", TerminalChrome.Palette()), TerminalChromeComponent.GroupColor("Group 2", TerminalChrome.Palette()));
        var fifth = layout.Add(shell: "kaze-missing-shell", title: "Fifth");
        var sixth = layout.Add(shell: "kaze-missing-shell", title: "Sixth");
        layout.PlaceTab(fifth, sixth, TerminalTabPlacement.Group);
        Assert.Equal("Group 2", fifth.Group);
        Assert.Equal(fifth.Group, sixth.Group);
    }
}
