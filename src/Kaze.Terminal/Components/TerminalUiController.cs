namespace Kaze.Terminal;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

internal sealed class TerminalUiController : IDisposable
{
    private readonly Application app;
    private readonly UiRoot root;
    internal readonly TerminalChromeComponent Chrome;
    internal readonly TerminalPanesComponent Panes;
    internal readonly TerminalSettingsComponent Settings;
    internal readonly TerminalFontComponent Font;
    internal readonly TerminalSearchComponent Search;
    internal readonly TerminalMenuComponent Menu;
    internal readonly TerminalOverlayComponent Overlay;
    internal readonly TerminalStatusComponent Status;
    internal readonly TerminalStatusComponent KeyDebug;
    internal TerminalUiState State { get; }

    internal TerminalUiController(Application app, TerminalConfiguration config)
    {
        this.app = app;
        this.State = new TerminalUiState(config);
        this.Chrome = new TerminalChromeComponent(app);
        this.Panes = new TerminalPanesComponent(app);
        this.Settings = new TerminalSettingsComponent(app);
        this.Font = new TerminalFontComponent(app);
        this.Search = new TerminalSearchComponent(app);
        this.Menu = new TerminalMenuComponent(app);
        this.Overlay = new TerminalOverlayComponent(app);
        this.Status = new TerminalStatusComponent(app);
        this.KeyDebug = new TerminalStatusComponent(app, true);
        this.root = TerminalUi.Mount(new TerminalUiSections(
            Ui.Component(() => this.Chrome), Ui.Component(() => this.Panes), Ui.Component(() => this.Settings),
            Ui.Component(() => this.Search), Ui.Component(() => this.Menu), Ui.Component(() => this.Overlay),
            Ui.Component(() => this.Status), Ui.Component(() => this.KeyDebug),
            () => this.State.settingsVisible, () => this.State.searchVisible, () => this.State.menu is not null, () => this.State.overlay is not null,
            () => this.State.error is not null, () => config.KeyDebug && this.State.debugKey is not null)
        { TabDrag = Ui.Custom(context => this.Chrome.DrawTabDrag(context.Canvas, context.Bounds.Width, context.Bounds.Height)) });
    }

    internal void Render(SKCanvas canvas, UiRect bounds, long? now = null)
    {
        this.State.ClearHits();
        this.State.SyncAnimations(this.app.layout.Active, now ?? TerminalUiState.Now);
        this.root.Render(canvas, bounds);
    }

    public void Dispose()
    {
        this.root.Dispose();
        this.State.Dispose();
    }
}
