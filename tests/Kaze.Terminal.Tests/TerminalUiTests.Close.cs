namespace Kaze.Terminal.Tests;

using System.Runtime.CompilerServices;
using System.Text;
using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Fact]
    public void ClosedPanesAndTabsReleaseTheirUiStateAndDetachedTabsCanBeReattached()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var kept = tab.Active!;
        app.sessions.View(kept);
        app.sessions.Search(kept);
        var second = app.layout.Split(tab, true, shell: "kaze-missing-shell");
        var third = app.layout.Split(tab, false, shell: "kaze-missing-shell");
        var branch = tab.Root!.Second!;
        app.sessions.View(second);
        app.sessions.Search(second);
        app.State.PaneFocus(second, false, 0);
        app.sessions.View(third);
        app.sessions.Search(third);
        app.State.PaneFocus(third, true, 0);
        app.State.dividerDrag = branch;
        var changes = 0;
        app.layout.Changed += () => changes++;

        Assert.True(app.layout.ClosePane(tab, branch));
        Assert.Null(app.State.dividerDrag);
        Assert.Equal([kept], app.State.views.Keys);
        Assert.Equal([kept], app.State.searches.Keys);
        Assert.Same(kept, tab.Active);
        var before = changes;
        second.Session!.Buffer.Write("closed");
        third.Session!.Buffer.Write("closed");
        Assert.Equal(before, changes);

        var weak = CreateClosedPaneState(app, tab);
        CloseActivePane(app, tab);
        Assert.Equal([kept], app.State.views.Keys);
        Assert.Equal([kept], app.State.searches.Keys);
        Collect();
        Assert.False(weak.TryGetTarget(out _));
        app.layout.CloseTab(tab);
        Assert.Empty(app.State.views);
        Assert.Empty(app.State.searches);
        Assert.Empty(app.layout.Tabs);

        var other = app.layout.Add(shell: "kaze-missing-shell");
        var pane = other.Active!;
        app.sessions.View(pane);
        app.sessions.Search(pane);
        app.State.PaneFocus(pane, true, 0);
        Assert.True(app.layout.DetachTab(other));
        Assert.Empty(app.State.views);
        Assert.Empty(app.State.searches);
        app.layout.AttachTab(other);
        app.sessions.View(pane);
        Assert.Same(pane, app.layout.Active!.Active);
        Assert.True(app.State.views.ContainsKey(pane));
        app.layout.CloseTab(other);
        Assert.Empty(app.State.views);
        Assert.Empty(app.State.searches);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<TerminalPane> CreateClosedPaneState(Application app, TerminalTab tab)
    {
        var pane = app.layout.Split(tab, true, shell: "kaze-missing-shell");
        app.sessions.View(pane);
        app.sessions.Search(pane);
        app.State.PaneFocus(pane, true, 0);
        return new WeakReference<TerminalPane>(pane);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CloseActivePane(Application app, TerminalTab tab)
        => app.layout.ClosePane(tab, tab.Active!);

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WindowClosePromptsAndCancelKeepsTheSession(bool transitions)
    {
        using var app = MouseApplication();
        app.config.Transitions = transitions;
        app.config.RestoreWorkspace = false;
        var tab = app.layout.Add(shell: "kaze-missing-shell", title: "Keep");
        var session = tab.Active!.Session!;
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var close = app.State.settingsRects.Single(value => value.Label == TerminalIds.CloseWindow).Rect;

        app.inputController.Mouse.MouseDown(MouseAt(close.MidX, close.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseUp(MouseAt(close.MidX, close.MidY), MouseButton.Left);
        app.Close();

        Assert.Equal(TerminalIds.CloseWindow, app.State.overlay);
        Assert.False(app.closing);
        Assert.False(app.TryFinishClose());
        Assert.Same(tab, Assert.Single(app.layout.Tabs));
        Assert.Same(session, tab.Active!.Session);
        app.ui.Render(canvas, bounds);
        Assert.DoesNotContain(app.State.overlayRects, value => value.Label == TerminalIds.Input);
        var cancel = app.State.overlayRects.Single(value => value.Label == TerminalIds.Cancel).Rect;
        var apply = app.State.overlayRects.Single(value => value.Label == TerminalIds.Apply).Rect;
        Assert.True(cancel.Right < apply.Left);
        app.inputController.Mouse.MouseDown(MouseAt(apply.MidX, apply.MidY), MouseButton.Right);
        app.inputController.Mouse.MouseDown(MouseAt(apply.MidX, apply.MidY), MouseButton.Middle);
        Assert.False(app.closing);
        app.inputController.Mouse.MouseDown(MouseAt(cancel.MidX, cancel.MidY), MouseButton.Left);

        Assert.Null(app.State.overlay);
        Assert.Same(tab, Assert.Single(app.layout.Tabs));
        Assert.Same(session, tab.Active!.Session);
        Assert.False(app.closing);
        Assert.False(app.TryFinishClose());
        Assert.Contains(app.manager.Applications, value => value == app);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConfirmingWindowCloseDisposesAllSessions(bool transitions)
    {
        using var app = MouseApplication();
        app.config.Transitions = transitions;
        app.config.RestoreWorkspace = false;
        var first = app.layout.Add(shell: "kaze-missing-shell");
        var second = app.layout.Add(shell: "kaze-missing-shell");
        var sessions = new[] { first.Active!.Session!, second.Active!.Session! };
        app.ui.Menu.ExecuteMenu(TerminalIds.Quit);
        Assert.Equal(TerminalIds.CloseWindow, app.State.overlay);
        app.ui.Overlay.Apply();

        Assert.Null(app.State.overlay);
        Assert.True(app.closing);
        Assert.True(app.TryFinishClose());
        Assert.Empty(app.layout.Tabs);
        Assert.All(sessions, session => Assert.False(session.IsRunning));
        Assert.DoesNotContain(app.manager.Applications, value => value == app);
        app.Close();
        Assert.Null(app.State.overlay);
    }

    [Fact]
    public void LastTabClosePromptsBeforeDisposalAndHonorsTheSettingAndPinnedTabs()
    {
        using var app = MouseApplication();
        app.config.RestoreWorkspace = false;
        var tab = app.layout.Add(shell: "kaze-missing-shell", title: "Last");
        var session = tab.Active!.Session!;
        app.sessions.CloseTab(tab);
        Assert.Equal(TerminalIds.CloseWindow, app.State.overlay);
        Assert.Same(tab, Assert.Single(app.layout.Tabs));
        Assert.Same(session, tab.Active!.Session);
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.Escape, 0);
        Assert.Null(app.State.overlay);
        Assert.Same(tab, Assert.Single(app.layout.Tabs));

        tab.Pinned = true;
        app.sessions.CloseTab(tab);
        Assert.Null(app.State.overlay);
        Assert.Same(tab, Assert.Single(app.layout.Tabs));
        tab.Pinned = false;

        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second");
        app.sessions.CloseTab(second);
        Assert.Null(app.State.overlay);
        Assert.Same(tab, Assert.Single(app.layout.Tabs));
        app.config.Profiles.Add(new TerminalProfile { Name = "Test", Shell = "kaze-missing-shell" });
        app.config.CloseOnLastTab = false;
        app.sessions.CloseTab(tab);
        Assert.Null(app.State.overlay);
        Assert.False(app.closing);
        Assert.NotSame(tab, Assert.Single(app.layout.Tabs));
        app.config.CloseOnLastTab = true;
        app.sessions.CloseTab(Assert.Single(app.layout.Tabs));
        Assert.Equal(TerminalIds.CloseWindow, app.State.overlay);
        app.ui.Overlay.Apply();
        Assert.True(app.closing);
        Assert.Empty(app.layout.Tabs);
    }

    [Fact]
    public void CloseConfirmationConsumesKeyboardAndSupportsCancelAsTheFocusedAction()
    {
        using var app = MouseApplication();
        app.config.RestoreWorkspace = false;
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var buffer = tab.Active!.Session!.Buffer;
        for (var index = 0; index < 40; index++) buffer.Write($"line {index}\r\n");
        buffer.Scroll(5);
        Assert.Equal(5, buffer.ScrollOffset);
        var keyboard = KeyboardAt();
        var controller = app.inputController.Keyboard;
        app.Close();
        controller.KeyChar(keyboard, 'q');
        controller.KeyDown(keyboard, Key.Down, 0);
        controller.KeyDown(keyboard, Key.F11, 0);
        Press(keyboard, Key.ControlLeft);
        controller.KeyDown(keyboard, Key.C, 0);
        Release(keyboard, Key.ControlLeft);
        Assert.Equal(5, buffer.ScrollOffset);
        Assert.Equal(TerminalIds.CloseWindow, app.State.overlay);
        Assert.False(app.closing);
        controller.KeyDown(keyboard, Key.Tab, 0);
        controller.KeyDown(keyboard, Key.KeypadEnter, 0);
        Assert.Null(app.State.overlay);
        Assert.Same(tab, Assert.Single(app.layout.Tabs));

        app.Close();
        controller.KeyDown(keyboard, Key.Left, 0);
        controller.KeyDown(keyboard, Key.Enter, 0);
        Assert.Null(app.State.overlay);
        app.Close();
        controller.KeyDown(keyboard, Key.Escape, 0);
        Assert.Null(app.State.overlay);
        app.Close();
        controller.KeyDown(keyboard, Key.Left, 0);
        controller.KeyDown(keyboard, Key.Right, 0);
        controller.KeyDown(keyboard, Key.KeypadEnter, 0);
        Assert.True(app.closing);
        Assert.Equal(int.MaxValue, controller.RepeatDelay(TerminalUiState.Now));
    }

    [Fact]
    public void CloseConfirmationRestoresExistingOverlayAndSettingsInputOnCancel()
    {
        using var app = MouseApplication();
        app.config.RestoreWorkspace = false;
        var tab = app.layout.Add(shell: "kaze-missing-shell", title: "Original");
        app.ui.Overlay.RenameTab(tab);
        var input = Assert.IsType<TerminalTextInput>(app.ui.Overlay.Input());
        app.ui.Overlay.Type("Updated");
        app.Close();
        app.Close();
        Assert.Equal(TerminalIds.CloseWindow, app.State.overlay);
        Assert.Null(app.ui.Overlay.Input());
        app.inputController.Keyboard.KeyChar(KeyboardAt(), 'x');
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.Escape, 0);
        Assert.Equal(TerminalIds.RenameTab, app.State.overlay);
        Assert.Same(input, app.ui.Overlay.Input());
        Assert.Equal("Updated", input.Value);
        Assert.Equal("Original", tab.Title);
        app.ui.Overlay.Apply();
        Assert.Equal("Updated", tab.Title);

        app.State.settingsVisible = true;
        app.ui.Settings.Setting(TerminalIds.Scrollback);
        app.State.settingValue = "1234";
        app.Close();
        app.ui.Overlay.Cancel();
        Assert.True(app.State.settingsVisible);
        Assert.Equal(TerminalIds.Scrollback, app.State.settingField);
        Assert.Equal("1234", app.State.settingValue);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(TerminalConfiguration.DefaultFontFamily)]
    public void CloseConfirmationFitsTheMinimumWindowWithoutAnInputField(string? font)
    {
        using var app = MouseApplication();
        app.config.UiFontFamily = font;
        using var bitmap = new SKBitmap(400, 300);
        using var canvas = new SKCanvas(bitmap);
        app.Close();
        app.ui.Render(canvas, new UiRect(0, 0, 400, 300));

        var cancel = app.State.overlayRects.Single(value => value.Label == TerminalIds.Cancel).Rect;
        var apply = app.State.overlayRects.Single(value => value.Label == TerminalIds.Apply).Rect;
        Assert.True(cancel.Left > 16 && cancel.Right < apply.Left && apply.Right < 384);
        Assert.True(cancel.Top > 0 && apply.Bottom < 300);
        using var descriptionFont = TerminalUiComponent.FitFont(app.State.font, TerminalStrings.CloseWindowDescription, 328);
        Assert.True((descriptionFont ?? app.State.font).MeasureText(TerminalStrings.CloseWindowDescription) <= 328);
        Assert.True(HasMenuColor(bitmap, new SKRect(36, 110, 364, 130), app.State.Palette.Foreground));
        Assert.False(HasMenuColor(bitmap, new SKRect(365, 110, 380, 130), app.State.Palette.Foreground));
        Assert.True(app.State.font.MeasureText(TerminalStrings.CloseWindow) < apply.Width - 20);
        Assert.DoesNotContain(app.State.overlayRects, value => value.Label == TerminalIds.Input);
    }

    [Fact]
    public async Task CancelCloseKeepsALiveShellRunning()
    {
        if (!OperatingSystem.IsWindows()) return;
        var shell = TerminalSession.DefaultShell();
        if (!Path.GetFileNameWithoutExtension(shell).Equals("pwsh", StringComparison.OrdinalIgnoreCase)) return;
        using var app = MouseApplication();
        app.config.RestoreWorkspace = false;
        var tab = app.layout.Add(shell: shell, arguments: ["-NoLogo", "-NoProfile", "-Command", "[Console]::WriteLine('READY'); [Console]::ReadLine()"]);
        var session = tab.Active!.Session!;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var output = new StringBuilder();
        session.Output += data =>
        {
            lock (output)
            {
                output.Append(Encoding.UTF8.GetString(data));
                if (output.ToString().Contains("READY", StringComparison.Ordinal)) ready.TrySetResult();
            }
        };
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(session.IsRunning);

        app.Close();
        Assert.True(session.IsRunning);
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.Escape, 0);
        Assert.True(session.IsRunning);
        Assert.Same(session, Assert.Single(app.layout.Tabs).Active!.Session);
    }

    [Fact]
    public async Task ExitingShellAutomaticallyClosesExitedPanesAndTabsIncludingPinnedTabs()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        using var app = MouseApplication();
        app.config.RestoreWorkspace = false;
        var kept = app.layout.Add(shell: "kaze-missing-shell", title: "Keep");
        var keptPane = kept.Active!;
        var (shell, exitArgs) = ExitShellCommand();

        var splitExited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var split = app.layout.Split(kept, true, shell: shell, arguments: exitArgs);
        WaitForExit(split.Session!, splitExited);
        await splitExited.Task.WaitAsync(TimeSpan.FromSeconds(10));
        app.ProcessActions();

        Assert.Same(kept, Assert.Single(app.layout.Tabs));
        Assert.Same(keptPane, kept.Root);
        Assert.Same(keptPane, kept.Active);
        Assert.DoesNotContain(split, app.State.views.Keys);

        var tabExited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exiting = app.layout.Add(shell: shell, arguments: exitArgs, title: "Exiting", pinned: true);
        app.ui.Overlay.RenameTab(exiting);
        WaitForExit(exiting.Active!.Session!, tabExited);
        await tabExited.Task.WaitAsync(TimeSpan.FromSeconds(10));
        app.ProcessActions();

        Assert.Same(kept, Assert.Single(app.layout.Tabs));
        Assert.Null(app.State.overlay);
        Assert.False(app.closing);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExitingLastTabShellHonorsCloseOnLastTabWithoutConfirmation(bool closeOnLastTab)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        using var app = MouseApplication();
        app.config.RestoreWorkspace = false;
        app.config.Transitions = false;
        app.config.CloseOnLastTab = closeOnLastTab;
        app.config.Profiles.Add(new TerminalProfile { Name = "Fallback", Shell = "kaze-missing-shell" });
        var (shell, exitArgs) = ExitShellCommand();

        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tab = app.layout.Add(shell: shell, arguments: exitArgs, title: "Last");
        WaitForExit(tab.Active!.Session!, exited);
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(10));
        app.ProcessActions();

        Assert.Null(app.State.overlay);
        if (closeOnLastTab)
        {
            Assert.True(app.closing);
            Assert.True(app.TryFinishClose());
            Assert.Empty(app.layout.Tabs);
            Assert.DoesNotContain(app.manager.Applications, value => value == app);
        }
        else
        {
            Assert.False(app.closing);
            var replacement = Assert.Single(app.layout.Tabs);
            Assert.NotSame(tab, replacement);
        }
    }

    [Fact]
    public async Task DetachedTabRoutesShellExitToDestinationWindow()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        var manager = new TerminalWindowManager();
        var config = new TerminalConfiguration { RestoreWorkspace = false, Transitions = false, CloseOnLastTab = true };
        using var first = HeadlessWindow.Application(new LaunchOptions { Restore = false }, manager, config);
        using var second = HeadlessWindow.Application(new LaunchOptions { Restore = false }, manager, config);
        var kept = first.layout.Add(shell: "kaze-missing-shell", title: "Keep");
        var shell = OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe" : "/bin/sh";
        var interactiveArgs = OperatingSystem.IsWindows() ? new[] { "/d", "/k" } : [];
        var moved = first.layout.Add(shell: shell, arguments: interactiveArgs, title: "Moved");
        var session = moved.Active!.Session!;

        Assert.True(first.layout.DetachTab(moved));
        second.layout.AttachTab(moved);

        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        WaitForExit(session, exited);

        session.Write(OperatingSystem.IsWindows() ? "exit\r" : "exit\n");
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(10));
        first.ProcessActions();
        second.ProcessActions();

        Assert.Same(kept, Assert.Single(first.layout.Tabs));
        Assert.False(first.closing);
        Assert.True(second.closing);
        Assert.Empty(second.layout.Tabs);
    }

    private static (string Shell, string[] Arguments) ExitShellCommand() => OperatingSystem.IsWindows()
        ? (Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe", ["/d", "/c", "exit 0"])
        : ("/bin/sh", ["-c", "exit 0"]);

    private static void WaitForExit(TerminalSession session, TaskCompletionSource exited)
    {
        session.Exited += _ => exited.TrySetResult();
        if (session.HasExited)
        {
            exited.TrySetResult();
        }
    }
}
