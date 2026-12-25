namespace Kaze.Terminal.Tests;

using System.Numerics;
using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Fact]
    public void ScrollbarDragStaysWithItsPaneWithoutSelectingTerminalText()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var pane = tab.Active!;
        var buffer = pane.Session!.Buffer;
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);
        for (var index = 0; index < 100; index++) buffer.Write("line\r\n");
        app.ui.Render(canvas, bounds);
        var geometry = app.State.scrollbars.Single(value => ReferenceEquals(value.Pane, pane)).Geometry;
        Assert.False(geometry.Minimap);
        var view = app.sessions.View(pane);
        view.Select(buffer, (0, 0));
        view.Select(buffer, (2, 0), true);
        var selection = view.SelectedText(buffer);
        Assert.NotEmpty(selection);

        app.inputController.Mouse.MouseDown(MouseAt(geometry.Thumb.MidX, geometry.Thumb.MidY), MouseButton.Left);
        Assert.Same(pane, app.State.scrollPane);
        Assert.Null(app.State.dragPane);
        app.inputController.Mouse.MouseMove(MouseAt(200, geometry.Track.Top + 3), new Vector2(200, geometry.Track.Top + 3));
        Assert.Equal(geometry.History, buffer.ScrollOffset);
        app.inputController.Mouse.MouseUp(MouseAt(200, geometry.Track.Top + 3), MouseButton.Left);
        Assert.Null(app.State.scrollPane);
        Assert.Null(app.State.dragPane);
        Assert.Equal(selection, view.SelectedText(buffer));

        app.ui.Render(canvas, bounds);
        geometry = app.State.scrollbars.Single(value => ReferenceEquals(value.Pane, pane)).Geometry;
        app.inputController.Mouse.MouseScroll(MouseAt(geometry.Track.MidX, geometry.Track.MidY), new ScrollWheel(0, -1));
        Assert.Equal(geometry.History - 3, buffer.ScrollOffset);
    }

    [Fact]
    public void MinimapClickAndWheelScrollLocalHistoryEvenWithApplicationMouse()
    {
        using var app = MouseApplication();
        app.config.ShowMinimap = true;
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var pane = tab.Active!;
        var buffer = pane.Session!.Buffer;
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);
        for (var index = 0; index < 100; index++) buffer.Write("line\r\n");
        buffer.Write("\u001b[?1000h");
        app.ui.Render(canvas, bounds);
        var geometry = app.State.scrollbars.Single(value => ReferenceEquals(value.Pane, pane)).Geometry;
        Assert.True(geometry.Minimap);

        app.inputController.Mouse.MouseDown(MouseAt(geometry.Track.MidX, geometry.Track.Top + 3), MouseButton.Left);
        Assert.Equal(geometry.History, buffer.ScrollOffset);
        Assert.Null(app.State.dragPane);
        app.inputController.Mouse.MouseMove(MouseAt(geometry.Track.MidX, geometry.Track.Bottom - 3), new Vector2(geometry.Track.MidX, geometry.Track.Bottom - 3));
        Assert.Equal(0, buffer.ScrollOffset);
        app.inputController.Mouse.MouseUp(MouseAt(geometry.Track.MidX, geometry.Track.Bottom - 3), MouseButton.Left);
        app.inputController.Mouse.MouseScroll(MouseAt(geometry.Track.MidX, geometry.Track.MidY), new ScrollWheel(0, 1));
        Assert.Equal(3, buffer.ScrollOffset);
    }

    [Theory]
    [InlineData(TerminalScrollbackMode.RingBuffer)]
    [InlineData(TerminalScrollbackMode.PageBuffer)]
    public void TerminalInputReturnsOnlyTheActivePaneToTheBottom(TerminalScrollbackMode mode)
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var first = tab.Active!.Session!.Buffer;
        var second = app.layout.Split(tab, true, shell: "kaze-missing-shell").Session!.Buffer;
        foreach (var buffer in new[] { first, second })
        {
            buffer.SetScrollbackMode(mode);
            for (var index = 0; index < 40; index++) buffer.Write($"line{index}\r\n");
            buffer.ScrollTo(3);
        }
        var keyboard = KeyboardAt();
        var controller = app.inputController.Keyboard;

        controller.KeyDown(keyboard, Key.A, 0);
        controller.KeyDown(keyboard, Key.ShiftLeft, 0);
        Assert.Equal(3, second.ScrollOffset);
        controller.KeyChar(keyboard, 'a');
        Assert.Equal(0, second.ScrollOffset);
        Assert.Equal(3, first.ScrollOffset);

        foreach (var key in new[] { Key.Enter, Key.KeypadEnter, Key.Backspace, Key.Down, Key.Up })
        {
            second.ScrollTo(3);
            controller.KeyDown(keyboard, key, 0);
            Assert.Equal(0, second.ScrollOffset);
            Assert.Equal(3, first.ScrollOffset);
        }

        second.ScrollTo(3);
        Press(keyboard, Key.ControlLeft);
        controller.KeyDown(keyboard, Key.A, 0);
        Assert.Equal(0, second.ScrollOffset);
        Assert.Equal(3, first.ScrollOffset);
    }

    [Fact]
    public void TerminalPasteReturnsToTheBottomButCopyAndNonTerminalInputKeepHistory()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var pane = tab.Active!;
        var buffer = pane.Session!.Buffer;
        for (var index = 0; index < 40; index++) buffer.Write($"line{index}\r\n");
        var keyboard = KeyboardAt();
        app.keyboard = keyboard;
        var controller = app.inputController.Keyboard;

        buffer.ScrollTo(3);
        app.State.searchVisible = true;
        app.State.searchFocused = true;
        controller.KeyChar(keyboard, 'x');
        Assert.Equal("x", app.sessions.Search(pane).Query);
        Assert.Equal(3, buffer.ScrollOffset);
        app.State.searchVisible = app.State.searchFocused = false;

        var view = app.sessions.View(pane);
        view.Select(buffer, (0, 0));
        view.Select(buffer, (4, 0), true);
        Press(keyboard, Key.ControlLeft);
        controller.KeyDown(keyboard, Key.C, 0);
        Assert.Equal(3, buffer.ScrollOffset);
        Assert.NotEmpty(keyboard.ClipboardText);
        Release(keyboard, Key.ControlLeft);
        controller.KeyUp(keyboard, Key.ControlLeft, 0);

        controller.ExecuteAction(TerminalIds.Paste);
        Assert.Equal(0, buffer.ScrollOffset);
        buffer.ScrollTo(3);
        keyboard.ClipboardText = "";
        controller.ExecuteAction(TerminalIds.Paste);
        Assert.Equal(3, buffer.ScrollOffset);

        keyboard.ClipboardText = "pasted";
        Press(keyboard, Key.ControlLeft);
        controller.KeyDown(keyboard, Key.V, 0);
        Assert.Equal(0, buffer.ScrollOffset);
        Release(keyboard, Key.ControlLeft);
        controller.KeyUp(keyboard, Key.ControlLeft, 0);

        buffer.ScrollTo(3);
        app.inputController.Mouse.MouseDown(MouseAt(200, 100), MouseButton.Middle);
        Assert.Equal(0, buffer.ScrollOffset);
    }

    [Fact]
    public void CopyJoinsSoftWrappedRowsAndKeepsExplicitLineBreaks()
    {
        using var app = MouseApplication();
        var pane = app.layout.Add(shell: "kaze-missing-shell").Active!;
        var buffer = pane.Session!.Buffer;
        buffer.Resize(4, 4);
        buffer.Write("abcdefgh\r\nij");
        var view = app.sessions.View(pane);
        view.Select(buffer, (0, 0));
        view.Select(buffer, (2, 2), true);
        var keyboard = KeyboardAt();
        app.keyboard = keyboard;

        Press(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.C, 0);

        Assert.Equal("abcdefgh\nij", keyboard.ClipboardText);
    }

    [Fact]
    public void TerminalOutputAndProtocolResponsesDoNotReturnToTheBottom()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var buffer = tab.Active!.Session!.Buffer;
        for (var index = 0; index < 40; index++) buffer.Write($"line{index}\r\n");
        buffer.ScrollTo(3);

        buffer.Write("output");
        buffer.Write("\u001b[6n");
        Assert.Equal(3, buffer.ScrollOffset);

        buffer.Write("\r\n");
        Assert.Equal(4, buffer.ScrollOffset);
    }
}
