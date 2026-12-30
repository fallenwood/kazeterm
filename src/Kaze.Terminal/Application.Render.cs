namespace Kaze.Terminal;

using Kaze.Rendering;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

internal sealed partial class Application
{
    internal void Render()
    {
        var renderer = this.renderer;
        if (renderer is null || !this.CanRender) return;
        this.RefreshScale();
        var size = this.window.FramebufferSize;
        if (size.X <= 0 || size.Y <= 0) return;
        var now = TerminalUiState.Now;
        Interlocked.Exchange(ref this.dirty, 0);
        renderer = this.EnsureTransparencyRenderer(renderer, this.config.BackgroundOpacity < 1, size.X, size.Y);
        var width = this.LayoutWidth;
        var height = this.LayoutHeight;
        var palette = this.State.Palette;
        this.ApplyTransparency();
        var transparent = this.config.BackgroundOpacity < 1 && renderer.SupportsTransparency;
        var scale = TerminalDisplayScale.CanvasScale(size.X, size.Y, width, height);
        if (!this.State.customTabBarWidth) this.State.tabBarWidth = TerminalChrome.TabSidebarWidth(width);
        var fade = this.State.windowFade.Value;
        var fadeLayer = !this.nativeOpacity && fade < 1 && transparent;

        void DrawFrame(SKCanvas canvas)
        {
            var save = canvas.Save();
            try
            {
                canvas.Clear(transparent ? SKColors.Transparent : palette.Background.WithAlpha(255));
                canvas.Scale(scale.X, scale.Y);
                if (fadeLayer)
                {
                    using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * fade)) };
                    canvas.SaveLayer(paint);
                }
                this.ui.Render(canvas, new UiRect(0, 0, width, height), now);
                if (fadeLayer) canvas.Restore();
                if (!this.nativeOpacity && fade < 1 && !transparent)
                {
                    using var paint = new SKPaint { Color = palette.Background.WithAlpha((byte)Math.Round(255 * (1 - fade))) };
                    canvas.DrawRect(0, 0, width, height, paint);
                }
            }
            finally
            {
                canvas.RestoreToCount(save);
            }
        }

        if (!renderer.SupportsDirectCanvas || !renderer.Draw(size.X, size.Y, DrawFrame))
        {
            if (this.bitmap.Width != size.X || this.bitmap.Height != size.Y || this.bitmap.ColorType != renderer.BitmapColorType)
            {
                this.bitmap.Dispose();
                this.bitmap = new SKBitmap(new SKImageInfo(size.X, size.Y, renderer.BitmapColorType, SKAlphaType.Premul));
            }
            using var canvas = new SKCanvas(this.bitmap);
            DrawFrame(canvas);
            renderer.Draw(this.bitmap, size.X, size.Y);
        }
        this.ApplyWindowOpacity(fade);
        this.frames.Rendered(now, this.CursorBlinking);
    }

    private ISurfaceRenderer EnsureTransparencyRenderer(ISurfaceRenderer renderer, bool transparent, int width, int height)
    {
        if (!transparent || this.windowsTransparencyFallbackFailed) return renderer;
        var window = this.WindowHandle;
        if (window == 0) return renderer;
        try
        {
            var fallback = EnsureWindowsTransparencyRenderer(renderer, window, width, height);
            if (!ReferenceEquals(fallback, renderer)) this.renderer = fallback;
            return fallback;
        }
        catch (Exception exception) when (exception is InvalidOperationException or DllNotFoundException)
        {
            this.windowsTransparencyFallbackFailed = true;
            this.State.error = TerminalStrings.TransparencyUnavailable(exception.Message);
            return renderer;
        }
    }

    internal static ISurfaceRenderer EnsureWindowsTransparencyRenderer(ISurfaceRenderer renderer, nint window, int width, int height)
        => EnsureWindowsTransparencyRenderer(renderer, OperatingSystem.IsWindows(), renderer is WgpuSurfaceRenderer,
            () => new D3D12SurfaceRenderer(window, width, height));

    internal static ISurfaceRenderer EnsureWindowsTransparencyRenderer(ISurfaceRenderer renderer, bool windows, bool wgpu, Func<ISurfaceRenderer> createFallback)
    {
        if (!windows || !wgpu || renderer.SupportsTransparency) return renderer;
        var fallback = createFallback();
        renderer.Dispose();
        return fallback;
    }

    private void ProcessTerminalEvents()
    {
        if (this.window.IsInitialized && this.layout.ActiveSession?.Buffer.Title is { Length: > 0 } title && this.window.Title != TerminalStrings.WindowTitle(title)) this.window.Title = TerminalStrings.WindowTitle(title);
        if (this.layout.ActiveSession?.Buffer.Protocols.Bell == true)
        {
            this.layout.ActiveSession.Buffer.Protocols.ClearBell();
            if (this.config.VisualBell && this.layout.Active?.Active is { } bellPane)
            {
                this.sessions.View(bellPane).TriggerVisualBell(this.config.VisualBellDurationMs);
                this.Invalidate();
            }
            if (this.config.Bell && !this.config.VisualBell && OperatingSystem.IsWindows()) Console.Beep();
            if (this.config.Notifications) this.services.Notify(TerminalStrings.ApplicationName, TerminalStrings.TerminalBell);
        }
        if (this.layout.ActiveSession?.Buffer.Protocols.Clipboard is { } clipboard && this.keyboard is not null && clipboard != this.lastClipboard)
        {
            TerminalClipboard.Write(this.keyboard, clipboard);
            this.lastClipboard = clipboard;
        }
        if (this.config.Notifications && this.layout.ActiveSession?.Buffer.Protocols.Notification is { } oscNotification)
        {
            this.layout.ActiveSession.Buffer.Protocols.ClearNotification();
            var titleText = string.IsNullOrWhiteSpace(oscNotification.Title) ? TerminalStrings.ApplicationName : oscNotification.Title;
            var bodyText = string.IsNullOrWhiteSpace(oscNotification.Body) ? titleText : oscNotification.Body;
            this.services.Notify(titleText, bodyText);
        }
        if (this.config.Notifications && this.layout.ActiveSession?.Buffer.Protocols.Statuses.Values.FirstOrDefault(value => value.State is TerminalProgramState.Done or TerminalProgramState.Error or TerminalProgramState.Blocked) is { Id: not null } status)
        {
            var notificationKey = status.Id + ":" + status.State;
            if (notificationKey != this.lastNotification) { this.services.Notify(status.Application ?? TerminalStrings.ApplicationName, status.Message ?? status.Title ?? status.State.ToString()); this.lastNotification = notificationKey; }
        }
    }

    internal float TabWidth(float width) => this.config.VerticalTabs ? TerminalChrome.ClampTabSidebarWidth(this.State.tabBarWidth, width) * this.State.tabBarVisibility.Value : 0f;
}
