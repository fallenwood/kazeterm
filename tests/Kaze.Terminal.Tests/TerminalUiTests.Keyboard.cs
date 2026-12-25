namespace Kaze.Terminal.Tests;

using System.Reflection;
using System.Text;
using Silk.NET.Input;
using Kaze.Terminal.VT;

public sealed partial class TerminalUiTests
{
    [Fact]
    public void HeldNavigationRepeatsAfterDelayAndStopsOnRelease()
    {
        using var app = MouseApplication();
        var keyboard = KeyboardAt();
        var controller = app.inputController.Keyboard;
        app.State.menu = "tab";
        var start = TerminalUiState.Now;

        Press(keyboard, Key.Down);
        controller.KeyDown(keyboard, Key.Down, 0);
        Assert.Equal(0, app.State.menuSelection);
        controller.Repeat(start + 100);
        Assert.Equal(0, app.State.menuSelection);
        controller.KeyDown(keyboard, Key.Down, 0);
        controller.Repeat(start + TerminalKeyboardController.InitialRepeatDelay + 10);
        Assert.Equal(1, app.State.menuSelection);
        controller.Repeat(start + TerminalKeyboardController.InitialRepeatDelay + 10 + TerminalKeyboardController.RepeatInterval - 1);
        Assert.Equal(1, app.State.menuSelection);
        controller.Repeat(start + TerminalKeyboardController.InitialRepeatDelay + 10 + TerminalKeyboardController.RepeatInterval);
        Assert.Equal(2, app.State.menuSelection);

        Release(keyboard, Key.Down);
        controller.KeyUp(keyboard, Key.Down, 0);
        controller.Repeat(start + TerminalKeyboardController.InitialRepeatDelay + 1000);
        Assert.Equal(2, app.State.menuSelection);
        Assert.Equal(int.MaxValue, controller.RepeatDelay(start));
    }

    [Fact]
    public void NewKeysAndFocusLossCancelRepeatWithoutRepeatingShortcutsOrPrintableInput()
    {
        using var app = MouseApplication();
        var keyboard = KeyboardAt();
        var controller = app.inputController.Keyboard;
        app.State.menu = "tab";
        var start = TerminalUiState.Now;

        Press(keyboard, Key.Down);
        controller.KeyDown(keyboard, Key.Down, 0);
        Press(keyboard, Key.ShiftLeft);
        controller.KeyDown(keyboard, Key.ShiftLeft, 0);
        Release(keyboard, Key.ShiftLeft);
        controller.KeyUp(keyboard, Key.ShiftLeft, 0);
        controller.Repeat(start + TerminalKeyboardController.InitialRepeatDelay + 10);
        Assert.Equal(1, app.State.menuSelection);
        Press(keyboard, Key.Up);
        controller.KeyDown(keyboard, Key.Up, 0);
        Assert.Equal(0, app.State.menuSelection);
        controller.StopRepeat();
        controller.Repeat(start + TerminalKeyboardController.InitialRepeatDelay + 100);
        Assert.Equal(0, app.State.menuSelection);

        app.State.menu = null;
        Press(keyboard, Key.F3);
        controller.KeyDown(keyboard, Key.F3, 0);
        Assert.Equal(int.MaxValue, controller.RepeatDelay(start));
        Press(keyboard, Key.A);
        controller.KeyDown(keyboard, Key.A, 0);
        Assert.Equal(int.MaxValue, controller.RepeatDelay(start));
        app.State.settingsSearch = true;
        controller.KeyChar(keyboard, 'a');
        controller.KeyChar(keyboard, 'a');
        Assert.Equal("aa", app.State.settingsQuery);
    }

    [Fact]
    public void MissedKeyReleaseStopsRepeatsAndTheFrameSchedulerWakesForHeldKeys()
    {
        using var app = MouseApplication();
        var keyboard = KeyboardAt();
        var controller = app.inputController.Keyboard;
        app.State.menu = "tab";
        var start = TerminalUiState.Now;
        app.frames.Rendered(start, false);
        app.dirty = 0;
        Press(keyboard, Key.Down);
        controller.KeyDown(keyboard, Key.Down, 0);
        app.dirty = 0;

        var delay = app.FrameDelay(start + 100);
        Assert.InRange(delay, 1, TerminalKeyboardController.InitialRepeatDelay);
        Release(keyboard, Key.Down);
        controller.Repeat(start + TerminalKeyboardController.InitialRepeatDelay + 10);
        Assert.Equal(0, app.State.menuSelection);
        Assert.Equal(TerminalFrameScheduler.IdleWait, app.FrameDelay(start + 100));
    }

    [Fact]
    public void HeldBackspaceRepeatsInSearchAndTerminalControlKeysDoNotRepeatPaste()
    {
        using var app = MouseApplication();
        var keyboard = KeyboardAt();
        var controller = app.inputController.Keyboard;
        app.State.settingsSearch = true;
        app.State.settingsQuery = "abc";
        var start = TerminalUiState.Now;
        Press(keyboard, Key.Backspace);
        controller.KeyDown(keyboard, Key.Backspace, 0);
        controller.Repeat(start + TerminalKeyboardController.InitialRepeatDelay + 10);
        controller.Repeat(start + TerminalKeyboardController.InitialRepeatDelay + 10 + TerminalKeyboardController.RepeatInterval);
        Assert.Empty(app.State.settingsQuery);
        Release(keyboard, Key.Backspace);
        controller.KeyUp(keyboard, Key.Backspace, 0);

        app.State.settingsSearch = false;
        Press(keyboard, Key.ControlLeft);
        Press(keyboard, Key.A);
        controller.KeyDown(keyboard, Key.A, 0);
        Assert.True(controller.RepeatDelay(start) <= TerminalKeyboardController.InitialRepeatDelay);
        Press(keyboard, Key.V);
        controller.KeyDown(keyboard, Key.V, 0);
        Assert.Equal(int.MaxValue, controller.RepeatDelay(start));
    }

    [Fact]
    public async Task HoldingLeftSendsRepeatedArrowInputToTheShell()
    {
        if (!OperatingSystem.IsWindows()) return;
        var shell = TerminalSession.DefaultShell();
        if (!Path.GetFileNameWithoutExtension(shell).Equals("pwsh", StringComparison.OrdinalIgnoreCase)) return;
        using var app = MouseApplication();
        var script = "[Console]::WriteLine('READY'); for ($i=0; $i -lt 3; $i++) { $key=[Console]::ReadKey($true); [Console]::WriteLine($key.Key) }";
        var tab = app.layout.Add(shell: shell, arguments: ["-NoLogo", "-NoProfile", "-Command", script]);
        var session = tab.Active!.Session!;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var keys = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var output = new List<byte>();
        session.Output += data =>
        {
            lock (output)
            {
                output.AddRange(data);
                var raw = Encoding.UTF8.GetString(output.ToArray());
                if (raw.Contains("READY", StringComparison.Ordinal)) ready.TrySetResult();
                if (raw.Split("LeftArrow", StringSplitOptions.None).Length - 1 >= 3) keys.TrySetResult();
            }
        };
        session.Exited += _ => exited.TrySetResult();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var keyboard = KeyboardAt();
        Press(keyboard, Key.Left);
        var start = TerminalUiState.Now;
        app.inputController.Keyboard.KeyDown(keyboard, Key.Left, 0);
        app.inputController.Keyboard.Repeat(start + TerminalKeyboardController.InitialRepeatDelay + 10);
        app.inputController.Keyboard.Repeat(start + TerminalKeyboardController.InitialRepeatDelay + 10 + TerminalKeyboardController.RepeatInterval);
        await keys.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Release(keyboard, Key.Left);
        app.inputController.Keyboard.KeyUp(keyboard, Key.Left, 0);
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(10));

        lock (output) Assert.Equal(3, Encoding.UTF8.GetString(output.ToArray()).Split("LeftArrow", StringSplitOptions.None).Length - 1);
    }

    private static IKeyboard KeyboardAt() => DispatchProxy.Create<IKeyboard, KeyboardStub>();

    private static void Press(IKeyboard keyboard, Key key) => ((KeyboardStub)(object)keyboard).Pressed.Add(key);

    private static void Release(IKeyboard keyboard, Key key) => ((KeyboardStub)(object)keyboard).Pressed.Remove(key);

    public class KeyboardStub : DispatchProxy
    {
        public HashSet<Key> Pressed { get; } = [];
        public string? ClipboardText { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case "IsKeyPressed": return args?[0] is Key key && this.Pressed.Contains(key);
                case "get_ClipboardText": return this.ClipboardText;
                case "set_ClipboardText": this.ClipboardText = args?[0] as string; return null;
                default: throw new NotSupportedException(targetMethod?.Name);
            }
        }
    }
}
