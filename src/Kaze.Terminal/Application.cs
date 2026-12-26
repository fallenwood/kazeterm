namespace Kaze.Terminal;

using System.Collections.Concurrent;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using Silk.NET.GLFW;
using Kaze.Rendering;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using SkiaSharp;

internal sealed partial class Application : IDisposable
{
    internal readonly IWindow window;
    internal readonly TerminalWindowManager manager;
    internal readonly LaunchOptions options;
    internal readonly TerminalLayout layout;
    internal readonly TerminalConfiguration config;
    internal readonly TerminalUiController ui;
    internal readonly TerminalInputController inputController;
    internal readonly TerminalSessionController sessions;
    internal readonly TerminalServices services;
    internal readonly GraphicsBackend graphicsBackend;
    internal TerminalUiState State => this.ui.State;
    internal IInputContext? input;
    internal IKeyboard? keyboard;
    internal ISurfaceRenderer? renderer;
    internal WindowsInputMethod? windowsInput;
    internal SKBitmap bitmap = new(1, 1);
    internal int dirty = 1;
    internal string? lastClipboard;
    internal string? lastNotification;
    internal bool closing;
    internal readonly TerminalFrameScheduler frames = new();
    internal readonly TerminalDisplayScale display = new();
    internal TerminalRemoteControl? remote;
    internal TerminalUpdate? update;
    internal string? updateMessage;
    internal bool disposed;
    internal string? configurationError;
    private Vector2D<int>? initialWindowSize;
    private (int Width, int Height)? initialLogicalSize;
    private Vector2D<int>? requestedPosition;
    private bool nativeOpacity;
    private bool windowsTransparencyFallbackFailed;
    private float lastWindowOpacity = 1;
    private readonly NativeWindowTransparency transparency = new();
    private LinuxWindowChrome? linuxChrome;
    private float minimumScale;
    private bool closeRequested;
    private readonly Func<WindowOptions, IWindow>? windowFactory;
    internal readonly ConcurrentQueue<Action> actions = new();
    internal nint WindowHandle => this.window.Native?.Win32.GetValueOrDefault().Hwnd ?? 0;
    internal string? ClipboardText => TerminalClipboard.Read(this.keyboard, this.window.Handle);

    public Application(LaunchOptions options, TerminalWindowManager? manager = null, TerminalConfiguration? configuration = null, Func<WindowOptions, IWindow>? windowFactory = null)
    {
        this.options = options;
        this.windowFactory = windowFactory;
        this.graphicsBackend = options.ResolveBackend(KazeEnvironment.Backend(), OperatingSystem.IsWindows());
        this.manager = manager ?? new TerminalWindowManager();
        try { this.config = configuration ?? TerminalConfiguration.Load(options.Config); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            this.configurationError = exception.Message;
            this.config = new TerminalConfiguration();
            this.config.Profiles = TerminalConfiguration.DetectedProfiles();
        }
        this.ui = new TerminalUiController(this, this.config);
        this.State.error = this.configurationError;
        this.inputController = new TerminalInputController(this);
        this.sessions = new TerminalSessionController(this);
        this.services = new TerminalServices(this);
        this.layout = new TerminalLayout(message => { this.State.error = message; this.Invalidate(); }, () => this.ClipboardText);
        this.layout.Changed += this.Invalidate;
        this.layout.PaneRemoved += this.State.RemovePane;
        this.layout.Output += (tab, pane, data) => this.manager.Primary?.services.Publish(tab, data);
        this.window = (windowFactory ?? Window.Create)(WindowOptions.Default with
        {
            Title = TerminalStrings.ApplicationName, Size = new Vector2D<int>(this.config.Width, this.config.Height), API = GraphicsAPI.None,
            VSync = true, WindowBorder = OperatingSystem.IsLinux() ? WindowBorder.Hidden : WindowBorder.Resizable,
            WindowClass = OperatingSystem.IsLinux() ? NativeWindowChrome.LinuxApplicationId : null,
            IsEventDriven = false, ShouldSwapAutomatically = false, IsVisible = false, TransparentFramebuffer = true
        });
        this.window.Load += this.Load;
        this.window.Render += _ => this.Render();
        this.window.Resize += _ => this.WindowChanged();
        this.window.FramebufferResize += _ => this.WindowChanged();
        this.window.Move += _ => this.WindowChanged();
        this.window.StateChanged += _ => this.WindowChanged();
        this.window.FocusChanged += _ => this.inputController.Keyboard.StopRepeat();
        this.window.Closing += this.Close;
        this.manager.Add(this);
        if (configuration is null || options.Config is not null) this.manager.Watch(this.config, options.Config ?? TerminalConfiguration.ConfigurationPath);
        if (this.manager.ConfigurationWatcher?.Error is { } error) this.State.error = this.configurationError = error;
    }

    public void Run() => this.manager.Run();

    private void Load()
    {
        if (!this.IsWayland)
        {
            if (this.requestedPosition is { } position)
            {
                this.window.Position = position;
            }
            else
            {
                this.window.Center();
            }
        }
        this.RefreshScale();
        TerminalWindowIcon.Set(this.window);
        this.initialWindowSize = this.window.Size;
        this.initialLogicalSize = (this.LayoutWidth, this.LayoutHeight);
        if (OperatingSystem.IsWindows())
        {
            // The frame-change message must reach the hook before Windows caches the client inset.
            this.windowsInput = WindowsInputMethod.TryCreate(this.WindowHandle, true);
            NativeWindowChrome.HideSystemCaption(this.WindowHandle);
            this.transparency.PrepareWindows(this.WindowHandle);
        }
        if (OperatingSystem.IsLinux())
        {
            NativeWindowChrome.ConfigureLinuxWindow(this.window.Native?.Glfw ?? 0);
        }
        this.renderer = this.graphicsBackend == GraphicsBackend.D3D12
            ? new D3D12SurfaceRenderer(this.window.Native!.Win32.GetValueOrDefault().Hwnd, this.window.FramebufferSize.X, this.window.FramebufferSize.Y)
            : new WgpuSurfaceRenderer(this.window);
        this.ApplyTransparency();
        this.input = this.window.CreateInput();
        foreach (var keyboard in this.input.Keyboards)
        {
            keyboard.KeyDown += this.inputController.Keyboard.KeyDown;
            keyboard.KeyUp += this.inputController.Keyboard.KeyUp;
            keyboard.KeyChar += this.inputController.Keyboard.KeyChar;
        }
        this.keyboard = this.input.Keyboards.FirstOrDefault();
        foreach (var mouse in this.input.Mice)
        {
            mouse.MouseDown += this.inputController.Mouse.MouseDown;
            mouse.MouseMove += this.inputController.Mouse.MouseMove;
            mouse.MouseUp += this.inputController.Mouse.MouseUp;
            mouse.DoubleClick += this.inputController.Mouse.MouseDoubleClick;
            mouse.Scroll += this.inputController.Mouse.MouseScroll;
        }
        if (this.options.Restore && this.config.RestoreWorkspace && TerminalWorkspaceState.Load() is { Tabs.Count: > 0 } state) this.layout.Restore(state, this.config.Environment);
        if (this.layout.Tabs.Count == 0) this.sessions.NewTab(this.options.Profile);
        if (this.manager.Primary == this) this.services.StartRemote();
        if (this.manager.Primary == this && this.config.AutoUpdate) this.services.CheckUpdate();
        if (this.config.Transitions)
        {
            if (this.config.BackgroundOpacity >= 1) this.nativeOpacity = this.TryNativeOpacity(0);
            this.State.windowFade.Reset(0);
            this.State.windowFade.Set(1, TerminalUiState.Now);
        }
        this.window.IsVisible = true;
        if (OperatingSystem.IsLinux() && this.window.Native is { } native)
        {
            NativeWindowChrome.ConfigureLinuxWindow(native.Glfw ?? 0);
            this.linuxChrome = LinuxWindowChrome.Create(native.Glfw ?? 0, native.X11, native.Wayland);
        }
        this.Invalidate();
        this.Render();
    }

    internal void Initialize()
    {
        if (OperatingSystem.IsLinux() && this.windowFactory is null)
        {
            NativeWindowChrome.ConfigureLinuxWindowHints();
        }
        this.window.Initialize();
    }
    internal bool IsClosing => this.window.IsClosing;
    internal bool IsInitialized => this.window.IsInitialized;
    internal bool IsWayland => OperatingSystem.IsLinux() && this.window.Native?.Wayland is not null;
    internal (int X, int Y) WindowPosition
    {
        get
        {
            if (this.IsWayland)
            {
                return (0, 0);
            }

            var position = this.window.Position;
            return (position.X, position.Y);
        }
    }
    internal bool BeginLinuxWindowMove(int x, int y) => this.linuxChrome?.BeginMove(x, y) == true;
    internal bool BeginLinuxWindowResize(NativeWindowChrome.ResizeEdge edge, int x, int y) => this.linuxChrome?.BeginResize(edge, x, y) == true;
    internal void Events()
    {
        this.window.DoEvents();
        this.inputController.Keyboard.Repeat(TerminalUiState.Now);
    }
    internal float LayoutScale => this.display.Scale;
    internal int LayoutWidth => TerminalDisplayScale.Dimension(this.window.Size.X, this.LayoutScale);
    internal int LayoutHeight => TerminalDisplayScale.Dimension(this.window.Size.Y, this.LayoutScale);
    internal (int Width, int Height) MinimumSize => (TerminalDisplayScale.Pixels(TerminalConfiguration.MinimumWindowWidth, this.LayoutScale), TerminalDisplayScale.Pixels(TerminalConfiguration.MinimumWindowHeight, this.LayoutScale));
    private bool CanRender => !this.window.IsInitialized || this.window.WindowState != WindowState.Minimized;
    private bool CursorBlinking => this.CanRender && !this.State.settingsVisible && this.config.BlinkingCursor &&
        this.layout.ActiveSession is { IsRunning: true, Buffer.CursorVisible: true, Buffer.ScrollOffset: 0 };

    internal int FrameDelay(long now) => Math.Min(this.frames.Delay(now, Volatile.Read(ref this.dirty) != 0, this.State.Animating, this.CursorBlinking, this.CanRender),
        this.CanRender ? this.inputController.Keyboard.RepeatDelay(now) : int.MaxValue);

    internal void RenderFrame()
    {
        this.RefreshScale();
        if (this.FrameDelay(TerminalUiState.Now) != 0)
        {
            return;
        }

        this.window.DoUpdate();
        this.window.DoRender();
    }

    internal void ProcessActions()
    {
        while (this.actions.TryDequeue(out var action))
        {
            action();
        }

        this.ProcessTerminalEvents();
    }

    internal void Close()
    {
        if (this.closeRequested || this.closing) return;
        if (this.window.IsInitialized) this.window.IsClosing = false;
        this.ui.Overlay.ConfirmClose();
    }

    internal void CloseWithoutConfirmation()
    {
        if (this.closeRequested || this.closing) return;
        if (this.State.overlay == TerminalIds.CloseWindow) this.ui.Overlay.DismissClose();
        this.closeRequested = true;
        if (!this.window.IsInitialized || !this.config.Transitions) { this.FinishClose(); return; }
        this.window.IsClosing = false;
        this.State.windowFade.Set(0, TerminalUiState.Now);
        this.Invalidate();
    }

    internal bool TryFinishClose()
    {
        if (this.closing) return true;
        if (!this.closeRequested) return false;
        this.State.windowFade.Advance(TerminalUiState.Now);
        if (this.State.windowFade.Running && this.config.Transitions) return false;
        this.FinishClose();
        return true;
    }

    private void FinishClose()
    {
        if (this.closing) return;
        this.Closing();
        this.window.Close();
    }

    private unsafe bool TryNativeOpacity(float opacity)
    {
        if (!this.window.IsInitialized || OperatingSystem.IsWindows() || OperatingSystem.IsLinux() && this.window.Native?.Wayland is not null) return false;
        var handle = this.window.Native?.Glfw ?? 0;
        if (handle == 0) return false;
        var glfw = Glfw.GetApi();
        glfw.SetWindowOpacity((WindowHandle*)handle, opacity);
        return Math.Abs(glfw.GetWindowOpacity((WindowHandle*)handle) - opacity) < 0.01f;
    }

    private unsafe void ApplyWindowOpacity(float opacity)
    {
        opacity = this.config.BackgroundOpacity < 1 ? 1 : opacity;
        if (!this.nativeOpacity || this.lastWindowOpacity == opacity || opacity > 0 && opacity < 1 && Math.Abs(this.lastWindowOpacity - opacity) < 0.005f) return;
        this.lastWindowOpacity = opacity;
        var handle = this.window.Native?.Glfw ?? 0;
        if (handle != 0) Glfw.GetApi().SetWindowOpacity((WindowHandle*)handle, opacity);
    }

    private void ApplyTransparency()
    {
        if (!this.window.IsInitialized) return;
        var transparent = this.config.BackgroundOpacity < 1;
        var handle = OperatingSystem.IsWindows() ? this.WindowHandle : OperatingSystem.IsMacOS() ? this.window.Native?.Cocoa ?? 0 : 0;
        this.transparency.Apply(handle, transparent, this.config.BackgroundBlur);
    }
    internal bool WindowsBlurUnavailable => this.config.BackgroundBlur && this.config.BackgroundOpacity < 1 && this.transparency.WindowsBlurUnavailable;
    internal void Reset() => this.window.Reset();
    internal void Focus() => this.window.Focus();
    internal unsafe void Minimize()
    {
        if (OperatingSystem.IsWindows())
        {
            NativeWindowChrome.Minimize(this.WindowHandle);
        }
        else if (OperatingSystem.IsLinux() && this.window.Native?.Glfw is { } handle && handle != 0)
        {
            Glfw.GetApi().IconifyWindow((WindowHandle*)handle);
        }
        else
        {
            this.window.WindowState = WindowState.Minimized;
        }
    }
    internal void ToggleMaximize()
    {
        var handle = this.WindowHandle;
        if (OperatingSystem.IsWindows() && handle != 0) NativeWindowChrome.ToggleMaximize(handle);
        else this.window.WindowState = this.window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        this.Invalidate();
    }
    internal bool HitScreen(int x, int y) => this.window.IsInitialized && x >= this.WindowPosition.X && y >= this.WindowPosition.Y && x < this.WindowPosition.X + this.window.Size.X && y < this.WindowPosition.Y + this.window.Size.Y;
    internal bool HitTabBar(float x, float y) => !this.State.settingsVisible && this.config.TabBarVisible && x >= 0 && y >= 0 && x < this.LayoutWidth && y < this.LayoutHeight &&
        (this.config.VerticalTabs ? y >= TerminalChrome.TitleHeight && x < this.TabWidth(this.LayoutWidth) : y < TerminalChrome.TitleHeight);
    internal bool HitTabBarAtScreen(int x, int y)
    {
        var point = this.LayoutPosition(x - this.WindowPosition.X, y - this.WindowPosition.Y);
        return this.HitTabBar(point.X, point.Y);
    }

    internal SKPoint LayoutPosition(float x, float y) => new(x / this.LayoutScale, y / this.LayoutScale);
    internal (int X, int Y) ScreenPosition(float x, float y) => (this.WindowPosition.X + TerminalDisplayScale.Pixels(x, this.LayoutScale), this.WindowPosition.Y + TerminalDisplayScale.Pixels(y, this.LayoutScale));

    private unsafe void RefreshScale()
    {
        this.display.Update(this.window);
        if (!this.window.IsInitialized || this.minimumScale == this.LayoutScale)
        {
            return;
        }

        this.minimumScale = this.LayoutScale;
        var handle = this.window.Native?.Glfw ?? 0;
        if (handle != 0)
        {
            var (width, height) = this.MinimumSize;
            Glfw.GetApi().SetWindowSizeLimits((WindowHandle*)handle, width, height, Glfw.DontCare, Glfw.DontCare);
        }
    }

    private void WindowChanged()
    {
        this.RefreshScale();
        this.Invalidate();
    }

    internal void Invalidate()
    {
        Interlocked.Exchange(ref this.dirty, 1);
        if (this.window.IsInitialized && !this.window.IsClosing) Glfw.GetApi().PostEmptyEvent();
    }

    internal void ConfigurationChanged()
    {
        if (this.manager.ConfigurationWatcher is not { } watcher) return;
        var changed = watcher.Reload();
        foreach (var application in this.manager.Applications)
            if (application.ui.Settings.PendingConflict() is { } field) watcher.MarkConflict(field);
        this.ConfigurationStatus();
        if (!changed) return;
        foreach (var application in this.manager.Applications)
        {
            application.sessions.ApplyConfiguration();
            application.State.settingsSaved = false;
            if (application.manager.Primary == application) application.services.StartRemote();
            application.Invalidate();
        }
    }

    internal void ConfigurationStatus()
    {
        var watcher = this.manager.ConfigurationWatcher;
        var conflicts = this.config.ConfigurationConflicts;
        var message = watcher?.Error ?? (conflicts.Count > 0 ? TerminalStrings.ConfigurationConflicts(string.Join(", ", conflicts.Select(field => field.Replace('\0', '.')))) : null);
        foreach (var application in this.manager.Applications)
        {
            if (application.configurationError is { } old && application.State.error == old) application.State.error = null;
            if (message is not null) application.State.error = message;
            application.configurationError = message;
            if (conflicts.Count > 0) application.State.settingsDirty = true;
            application.Invalidate();
        }
    }

    internal void SaveConfiguration()
    {
        if (this.manager.ConfigurationWatcher is { } watcher) { this.ConfigurationChanged(); watcher.Save(); }
        else this.config.Save(this.options.Config);
        this.ConfigurationStatus();
    }

    internal void MarkSettingsDirty()
    {
        foreach (var application in this.manager.Applications)
        {
            application.State.settingsSaved = false;
            application.State.settingsDirty = true;
            application.Invalidate();
        }
    }

    private void Closing()
    {
        if (this.closing) return;
        this.closing = true;
        this.ConfigurationChanged();
        if (this.layout.Tabs.Count > 0 && this.manager.Primary == this && this.manager.Count == 1)
        {
            try { if (this.config.RestoreWorkspace) TerminalWorkspaceState.Capture(this.layout).Save(); }
            catch (IOException exception) { this.State.error = exception.Message; }
            catch (UnauthorizedAccessException exception) { this.State.error = exception.Message; }
        }
        try
        {
            if (this.config.RestoreWorkspace)
            {
                if (this.manager.Primary == this && this.initialWindowSize is { } initial && this.initialLogicalSize is { } logical &&
                    (initial.X != this.window.Size.X || initial.Y != this.window.Size.Y) &&
                    (logical.Width != this.LayoutWidth || logical.Height != this.LayoutHeight))
                {
                    if (this.manager.ConfigurationWatcher is { } watcher) watcher.SaveWindowSize(this.window.Size.X, this.window.Size.Y);
                    else this.config.SaveWindowSize(this.options.Config ?? TerminalConfiguration.ConfigurationPath, this.window.Size.X, this.window.Size.Y);
                }
            }
        }
        catch (IOException exception) { this.State.error = exception.Message; }
        catch (UnauthorizedAccessException exception) { this.State.error = exception.Message; }
        this.layout.Dispose();
        if (this.manager.Primary == this) this.remote?.Dispose();
        this.manager.Remove(this);
        if (this.config.RemoteControl && this.manager.Primary is { } primary) primary.services.StartRemote();
    }

    internal Application NewWindow(TerminalTab? tab = null, (int X, int Y)? position = null, bool initialize = true)
    {
        if (tab is not null && !this.layout.Tabs.Contains(tab)) return this;
        var options = new LaunchOptions { Restore = false, Backend = this.options.Backend, Config = this.options.Config, Shell = this.options.Shell, Directory = this.options.Directory, Profile = this.options.Profile };
        var application = new Application(options, this.manager, this.config, this.windowFactory);
        var windowPosition = this.WindowPosition;
        var offset = TerminalDisplayScale.Pixels(36, this.LayoutScale) * (this.manager.Count - 1);
        application.requestedPosition = position is { } requested ? new Vector2D<int>(requested.X, requested.Y) : new Vector2D<int>(windowPosition.X + offset, windowPosition.Y + offset);
        var index = tab is null ? -1 : this.layout.Tabs.ToList().IndexOf(tab);
        var active = this.layout.Active;
        if (tab is not null)
        {
            this.layout.DetachTab(tab);
            application.layout.AttachTab(tab);
        }
        if (initialize)
        {
            try { application.Initialize(); application.Focus(); }
            catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or IOException or DllNotFoundException)
            {
                if (tab is not null && application.layout.DetachTab(tab))
                {
                    this.layout.AttachTab(tab);
                    this.layout.MoveTab(this.layout.Tabs.Count - 1, index);
                    if (active is not null) this.layout.Activate(this.layout.Tabs.ToList().IndexOf(active));
                }
                application.Dispose();
                this.State.error = exception.Message;
                this.Invalidate();
                return this;
            }
        }
        return application;
    }

    public void Dispose()
    {
        if (this.disposed) return;
        this.disposed = true;
        this.inputController.Keyboard.StopRepeat();
        this.layout.Dispose();
        this.remote?.Dispose();
        this.input?.Dispose();
        this.windowsInput?.Dispose();
        this.linuxChrome?.Dispose();
        this.renderer?.Dispose();
        this.ui.Dispose();
        this.bitmap.Dispose();
        this.window.Dispose();
        this.manager.Remove(this);
    }
}
