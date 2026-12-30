namespace Kaze.Terminal.Tests;

using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Silk.NET.Input;
using Kaze.Terminal.VT;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Fact]
    public void MouseTrackingAndEncodingCanBeEnabledAndResetIndependently()
    {
        var buffer = new TerminalBuffer();
        buffer.Write("\u001b[?1006h");
        Assert.True(buffer.SgrMouse);
        Assert.False(buffer.ApplicationMouse);
        Assert.Equal(1006, buffer.MouseMode);
        buffer.Write("\u001b[?1000h\u001b[?1002h\u001b[?1003h\u001b[?1015h");
        Assert.Equal(1003, buffer.MouseTracking);
        Assert.Equal(1006, buffer.MouseMode);
        buffer.Write("\u001b[?1003l");
        Assert.Equal(1002, buffer.MouseTracking);
        buffer.Write("\u001b[?1002l");
        Assert.Equal(1000, buffer.MouseTracking);
        buffer.Write("\u001b[?1000l");
        Assert.False(buffer.ApplicationMouse);
        Assert.True(buffer.SgrMouse);
        buffer.Write("\u001b[?9h");
        buffer.Write("\u001b[?1006l");
        Assert.Equal(9, buffer.MouseMode);
        buffer.Write("\u001bc");
        Assert.False(buffer.ApplicationMouse);
        Assert.False(buffer.SgrMouse);
    }

    [Fact]
    public void MouseReportsLegacySgrAndUrxvtCoordinates()
    {
        var terminal = new TerminalInputStub();
        using var session = new TerminalSession(terminal);
        session.Resize(300, 300);
        session.Buffer.Write("\u001b[?1000h\u001b[?1006h");
        session.Mouse(0, 0, 0);
        session.Mouse(0, 0, 0, true);
        session.Mouse(240, 230, 2);
        session.Mouse(3, 4, 64);
        Assert.Equal(["\u001b[<0;1;1M", "\u001b[<0;1;1m", "\u001b[<2;241;231M", "\u001b[<64;4;5M"], terminal.Text);

        terminal.Writes.Clear();
        session.Buffer.Write("\u001b[?1006l\u001b[?1015h");
        session.Mouse(1, 2, 1);
        session.Mouse(1, 2, 1, true);
        Assert.Equal(["\u001b[1;2;3M", "\u001b[3;2;3M"], terminal.Text);

        terminal.Writes.Clear();
        session.Buffer.Write("\u001b[?1015l");
        session.Mouse(0, 0, 0);
        session.Mouse(0, 0, 2, true);
        session.Mouse(100, 222, 0);
        session.Mouse(223, 223, 0);
        Assert.Equal(3, terminal.Writes.Count);
        Assert.Equal(new byte[] { 0x1b, (byte)'[', (byte)'M', 32, 33, 33 }, terminal.Writes[0]);
        Assert.Equal(new byte[] { 0x1b, (byte)'[', (byte)'M', 35, 33, 33 }, terminal.Writes[1]);
        Assert.Equal(new byte[] { 0x1b, (byte)'[', (byte)'M', 32, 133, 255 }, terminal.Writes[2]);
        session.Buffer.Write("\u001b[?1000l\u001b[?9h");
        terminal.Writes.Clear();
        session.Mouse(0, 0, 0);
        session.Mouse(0, 0, 0, true);
        Assert.Equal(["\u001b[M !!"], terminal.Text);
    }

    [Fact]
    public void ApplicationMouseReportsClicksDragHoverAndButtonsWithoutLocalSelection()
    {
        using var app = MouseApplication();
        app.layout.Add(shell: "kaze-missing-shell");
        var terminal = new TerminalInputStub();
        using var session = new TerminalSession(terminal);
        var pane = new TerminalPane(session);
        var rect = new SKRect(100, 100, 300, 200);
        app.State.paneRects.Add((pane, rect));
        var view = app.sessions.View(pane);
        session.Buffer.Write("\u001b[?1000h\u001b[?1002h\u001b[?1003h\u001b[?1006h");
        var first = new SKPoint(110, 106);
        var second = new SKPoint(140, 126);
        var a = view.CellAt(first.X, first.Y, rect.Left, rect.Top, session.Buffer);
        var b = view.CellAt(second.X, second.Y, rect.Left, rect.Top, session.Buffer);

        var mouse = MouseAt(first.X, first.Y);
        app.inputController.Mouse.MouseDown(mouse, MouseButton.Left);
        Assert.Same(pane, app.State.dragPane);
        app.inputController.Mouse.MouseMove(mouse, new Vector2(second.X, second.Y));
        app.inputController.Mouse.MouseMove(mouse, new Vector2(second.X, second.Y));
        ((MouseStub)(object)mouse).LeftPressed = false;
        app.inputController.Mouse.MouseUp(MouseAt(second.X, second.Y), MouseButton.Left);
        Assert.Null(app.State.dragPane);
        Assert.Null(app.State.applicationMouseButton);
        Assert.False(app.State.mousePressed);
        Assert.Empty(view.SelectedText(session.Buffer));
        app.inputController.Mouse.MouseMove(mouse, new Vector2(first.X, first.Y));

        Assert.Equal([$"\u001b[<0;{a.Column + 1};{a.Row + 1}M", $"\u001b[<32;{b.Column + 1};{b.Row + 1}M", $"\u001b[<0;{b.Column + 1};{b.Row + 1}m", $"\u001b[<35;{a.Column + 1};{a.Row + 1}M"], terminal.Text);

        terminal.Writes.Clear();
        session.Buffer.Write("\u001b[?1003l");
        app.inputController.Mouse.MouseMove(mouse, new Vector2(second.X, second.Y));
        Assert.Empty(terminal.Text);
        app.inputController.Mouse.MouseDown(MouseAt(first.X, first.Y), MouseButton.Right);
        Assert.Null(app.State.menu);
        app.inputController.Mouse.MouseUp(MouseAt(second.X, second.Y), MouseButton.Right);
        app.inputController.Mouse.MouseDown(MouseAt(first.X, first.Y), MouseButton.Middle);
        app.inputController.Mouse.MouseUp(MouseAt(first.X, first.Y), MouseButton.Middle);
        Assert.Equal([$"\u001b[<2;{a.Column + 1};{a.Row + 1}M", $"\u001b[<2;{b.Column + 1};{b.Row + 1}m", $"\u001b[<1;{a.Column + 1};{a.Row + 1}M", $"\u001b[<1;{a.Column + 1};{a.Row + 1}m"], terminal.Text);

        var keyboard = KeyboardAt();
        app.keyboard = keyboard;
        Press(keyboard, Key.ShiftLeft);
        app.inputController.Mouse.MouseDown(MouseAt(first.X, first.Y), MouseButton.Right);
        Assert.Equal("pane", app.State.menu);
        app.State.menu = null;
        session.Buffer.Write("selection");
        app.inputController.Mouse.MouseDown(MouseAt(first.X, first.Y), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(second.X, second.Y), new Vector2(second.X, second.Y));
        Assert.NotEmpty(view.SelectedText(session.Buffer));
    }

    [Fact]
    public void CtrlHoverUnderlinesAndEitherCtrlClickOpensOnlyLinksWithoutSelectingOrReportingThem()
    {
        using var app = MouseApplication();
        var pane = app.layout.Add(shell: "kaze-missing-shell").Active!;
        var buffer = pane.Session!.Buffer;
        buffer.Write("\u001b]8;;https://target.test\u001b\\one two\u001b]8;;\u001b\\! https://example.test");
        using var bitmap = new SKBitmap(800, 400);
        using var canvas = new SKCanvas(bitmap);
        app.ui.Render(canvas, new Kaze.UI.Framework.Components.UiRect(0, 0, 800, 400));
        var rect = app.State.paneRects.Single().Rect;
        var view = app.sessions.View(pane);
        var keyboard = KeyboardAt();
        app.keyboard = keyboard;
        var mouse = MouseAt(0, 0);
        var cursor = DispatchProxy.Create<ICursor, CursorStub>();
        ((MouseStub)(object)mouse).Cursor = cursor;
        var opened = new List<string>();
        app.inputController.Mouse.OpenLink = uri => opened.Add(uri.AbsoluteUri);
        void Move(int column)
        {
            var position = new Vector2(rect.Left + 10 + (column + 0.5f) * view.CellWidth, rect.Top + 6 + view.CellHeight / 2);
            ((MouseStub)(object)mouse).Position = position;
            app.inputController.Mouse.MouseMove(mouse, position);
        }
        void Click(int column, MouseButton button = MouseButton.Left)
        {
            Move(column);
            app.inputController.Mouse.MouseDown(mouse, button);
            ((MouseStub)(object)mouse).LeftPressed = false;
            app.inputController.Mouse.MouseUp(mouse, button);
            ((MouseStub)(object)mouse).LeftPressed = true;
        }
        void Render() => app.ui.Render(canvas, new Kaze.UI.Framework.Components.UiRect(0, 0, 800, 400));
        int X(int column) => (int)(rect.Left + 10 + (column + 0.5f) * view.CellWidth);
        var y = (int)(rect.Top + 6 + view.CellHeight - 2);
        var palette = app.State.Palette;

        Move(3);
        Render();
        Assert.Equal(StandardCursor.IBeam, cursor.StandardCursor);
        Assert.Equal(palette.Background, bitmap.GetPixel(X(3), y));
        Press(keyboard, Key.ControlRight);
        app.inputController.Keyboard.KeyDown(keyboard, Key.ControlRight, 0);
        Render();
        Assert.Equal(StandardCursor.Hand, cursor.StandardCursor);
        Assert.NotEqual(palette.Background, bitmap.GetPixel(X(3), y));
        Click(1);
        Assert.Equal(["https://target.test/"], opened);
        Assert.Empty(view.SelectedText(buffer));
        Assert.Null(app.State.dragPane);
        Move(17);
        Render();
        Assert.Equal(palette.Background, bitmap.GetPixel(X(3), y));
        Assert.NotEqual(palette.Background, bitmap.GetPixel(X(17), y));
        Click(17);
        Assert.Equal(["https://target.test/", "https://example.test/"], opened);
        Assert.Empty(view.SelectedText(buffer));
        Click(7);
        Click(17, MouseButton.Middle);
        Assert.Equal(2, opened.Count);
        Release(keyboard, Key.ControlRight);
        app.inputController.Keyboard.KeyUp(keyboard, Key.ControlRight, 0);
        Move(17);
        Render();
        Assert.Equal(StandardCursor.IBeam, cursor.StandardCursor);
        Assert.Equal(palette.Background, bitmap.GetPixel(X(17), y));
        Click(17);
        Assert.Equal(2, opened.Count);
        Press(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.ControlLeft, 0);
        buffer.Write("\u001b[?1000h\u001b[?1006h");
        Click(17);
        Assert.Equal(3, opened.Count);
        Assert.Null(app.State.applicationMouseButton);
        Assert.Null(app.State.dragPane);
    }

    [Fact]
    public void ModifiersPreserveTerminalSelectionAndCopyShortcutUsesUnicodeClipboard()
    {
        using var app = MouseApplication();
        var pane = app.layout.Add(shell: "kaze-missing-shell").Active!;
        var buffer = pane.Session!.Buffer;
        buffer.Write("中文🙂");
        var view = app.sessions.View(pane);
        view.Select(buffer, (0, 0));
        view.Select(buffer, (6, 0), true);
        var selection = view.SelectedText(buffer);
        Assert.Equal("中文🙂", selection);
        var keyboard = KeyboardAt();
        app.keyboard = keyboard;
        keyboard.ClipboardText = "old";
        var controller = app.inputController.Keyboard;

        foreach (var key in new[] { Key.ControlLeft, Key.ShiftLeft })
        {
            Press(keyboard, key);
            controller.KeyDown(keyboard, key, 0);
            Assert.Equal(selection, view.SelectedText(buffer));
        }
        Press(keyboard, Key.C);
        controller.KeyDown(keyboard, Key.C, 0);
        Assert.Equal(selection, keyboard.ClipboardText);
        Assert.Equal(selection, view.SelectedText(buffer));
        Release(keyboard, Key.C);
        controller.KeyUp(keyboard, Key.C, 0);
        foreach (var key in new[] { Key.ShiftLeft, Key.ControlLeft })
        {
            Release(keyboard, key);
            controller.KeyUp(keyboard, key, 0);
            Assert.Equal(selection, view.SelectedText(buffer));
        }

        var terminal = new TerminalInputStub();
        using var session = new TerminalSession(terminal, () => app.ClipboardText);
        var fakePane = new TerminalPane(session);
        app.sessions.Paste(fakePane);
        session.SendKey(TerminalKey.V, true, true);
        Assert.Equal([selection, selection], terminal.Text);
        Assert.Equal(Encoding.UTF8.GetBytes(selection), terminal.Writes[0]);
    }

    [Fact]
    public void ClipboardDecodesUtf8AndPasteUsesTheSameBytesAsTypedUnicode()
    {
        const string text = "中文🙂e\u0301";
        if (OperatingSystem.IsWindows()) Assert.NotEqual(0, Silk.NET.GLFW.GlfwProvider.GLFW.Value.Context.GetProcAddress("glfwGetClipboardString"));
        var native = Marshal.StringToCoTaskMemUTF8(text);
        try { Assert.Equal(text, TerminalClipboard.Decode(native)); }
        finally { Marshal.FreeCoTaskMem(native); }
        Assert.Null(TerminalClipboard.Decode(0));
        var terminal = new TerminalInputStub();
        using var session = new TerminalSession(terminal);
        session.WriteInput(text);
        session.Paste(text);
        session.Paste(text + "\r\nend\n");
        session.Buffer.Write("\u001b[?2004h");
        session.Paste(text + "\r\nend\n");
        Assert.Equal([text, text, text + "\rend\r", "\u001b[200~" + text + "\r\nend\n\u001b[201~"], terminal.Text);
        Assert.Equal(Encoding.UTF8.GetBytes(text), terminal.Writes[0]);
        Assert.Equal(terminal.Writes[0], terminal.Writes[1]);
    }

    private sealed class TerminalInputStub : IPseudoTerminal
    {
        internal List<byte[]> Writes { get; } = [];
        internal string[] Text => this.Writes.Select(Encoding.UTF8.GetString).ToArray();
        public bool IsRunning => true;
        public event Action<byte[], int>? Output { add { } remove { } }
        public event Action<int>? Exited { add { } remove { } }
        public event Action<string>? Error { add { } remove { } }
        public void Start() { }
        public void Write(byte[] data) => this.Writes.Add(data);
        public void Resize(int columns, int rows) { }
        public void Dispose() { }
    }
}
