namespace Kaze.Terminal;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

internal sealed partial class Application
{
    private void Render()
    {
        if (this.renderer is null || !this.CanRender) return;
        this.RefreshScale();
        var size = this.window.FramebufferSize;
        if (size.X <= 0 || size.Y <= 0) return;
        var now = TerminalUiState.Now;
        Interlocked.Exchange(ref this.dirty, 0);
        if (this.bitmap.Width != size.X || this.bitmap.Height != size.Y)
        {
            this.bitmap.Dispose();
            this.bitmap = new SKBitmap(new SKImageInfo(size.X, size.Y, SKColorType.Rgba8888, SKAlphaType.Premul));
        }
        var width = this.LayoutWidth;
        var height = this.LayoutHeight;
        using var canvas = new SKCanvas(this.bitmap);
        var palette = this.State.Palette;
        canvas.Clear(palette.Background);
        var scale = TerminalDisplayScale.CanvasScale(size.X, size.Y, width, height);
        canvas.Scale(scale.X, scale.Y);
        if (!this.State.customTabBarWidth) this.State.tabBarWidth = TerminalChrome.TabSidebarWidth(width);
        this.ui.Render(canvas, new UiRect(0, 0, width, height), now);
        if (!this.nativeOpacity && this.State.windowFade.Value < 1)
        {
            using var fade = new SKPaint { Color = palette.Background.WithAlpha((byte)Math.Round(255 * (1 - this.State.windowFade.Value))) };
            canvas.DrawRect(0, 0, width, height, fade);
        }
        this.renderer.Draw(this.bitmap, size.X, size.Y);
        this.ApplyWindowOpacity(this.State.windowFade.Value);
        this.frames.Rendered(now, this.CursorBlinking);
    }

    private void ProcessTerminalEvents()
    {
        if (this.window.IsInitialized && this.layout.ActiveSession?.Buffer.Title is { Length: > 0 } title && this.window.Title != TerminalStrings.WindowTitle(title)) this.window.Title = TerminalStrings.WindowTitle(title);
        if (this.layout.ActiveSession?.Buffer.Protocols.Bell == true)
        {
            this.layout.ActiveSession.Buffer.Protocols.ClearBell();
            if (this.config.Bell && OperatingSystem.IsWindows()) Console.Beep();
            if (this.config.Notifications) this.services.Notify(TerminalStrings.ApplicationName, TerminalStrings.TerminalBell);
        }
        if (this.layout.ActiveSession?.Buffer.Protocols.Clipboard is { } clipboard && this.keyboard is not null && clipboard != this.lastClipboard)
        {
            TerminalClipboard.Write(this.keyboard, clipboard);
            this.lastClipboard = clipboard;
        }
        if (this.config.Notifications && this.layout.ActiveSession?.Buffer.Protocols.Statuses.Values.FirstOrDefault(value => value.State is TerminalProgramState.Done or TerminalProgramState.Error or TerminalProgramState.Blocked) is { Id: not null } status)
        {
            var notificationKey = status.Id + ":" + status.State;
            if (notificationKey != this.lastNotification) { this.services.Notify(status.Application ?? TerminalStrings.ApplicationName, status.Message ?? status.Title ?? status.State.ToString()); this.lastNotification = notificationKey; }
        }
    }

    internal float TabWidth(float width) => this.config.VerticalTabs ? TerminalChrome.ClampTabSidebarWidth(this.State.tabBarWidth, width) * this.State.tabBarVisibility.Value : 0f;
}
