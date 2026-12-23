namespace Kaze.Workbench.UI;

using Kaze.UI.Framework.Components;
using Kaze.UI.Framework.Reactivity;

public static class WorkbenchShell
{
    public static UiElement Editor(UiElement topBar, UiElement content, UiElement statusBar, UiElement overlay, UiElement popup, float topHeight, float statusHeight)
        => Ui.Stack(Ui.Column(0, UiItems.Height(topBar, topHeight), UiItems.Flex(content), UiItems.Height(statusBar, statusHeight)), overlay, popup);

    public static UiElement Terminal(
        UiElement chrome, UiElement panes, UiElement settings, UiElement search, UiElement menu, UiElement overlay,
        UiElement error, UiElement keyDebug, Func<bool> settingsVisible, Func<bool> searchVisible, Func<bool> menuVisible,
        Func<bool> overlayVisible, Func<bool> errorVisible, Func<bool> keyDebugVisible, float titleHeight, UiElement? tabDrag = null)
        => Ui.Stack(
            chrome,
            Ui.Padding(new UiThickness(0, titleHeight, 0, 0), Ui.Show(settingsVisible, settings, panes)),
            Ui.Show(() => !settingsVisible() && searchVisible(), search),
            Ui.Show(menuVisible, menu),
            Ui.Show(overlayVisible, overlay),
            Ui.Show(errorVisible, error),
            Ui.Show(keyDebugVisible, keyDebug),
            tabDrag ?? Ui.Spacer());

    public static UiElement Frame<T>(Accessor<T?> read, Action<UiRenderContext, T> render) where T : class
        => Ui.Custom(context =>
        {
            if (read() is { } frame)
            {
                render(context, frame);
            }
        });
}
