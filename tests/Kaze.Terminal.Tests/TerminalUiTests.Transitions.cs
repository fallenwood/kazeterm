namespace Kaze.Terminal.Tests;

using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Silk.NET.Input;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Fact]
    public void TransitionsInterpolateReverseWithoutJumpingAndCanBeDisabled()
    {
        var transition = new TerminalTransition(0, 100);
        transition.Set(1, 1000);
        Assert.Equal(0, transition.Advance(1000));
        var middle = transition.Advance(1050);
        Assert.True(middle > 0 && middle < 1);
        transition.Set(0, 1050);
        Assert.Equal(middle, transition.Value);
        Assert.True(transition.Advance(1100) < middle);
        Assert.Equal(0, transition.Advance(1150));
        Assert.False(transition.Running);
        transition.Set(1, 1200);
        transition.Set(1, 1250, false);
        Assert.Equal(1, transition.Value);
        Assert.False(transition.Running);
        transition.Set(-10, 1300, false);
        Assert.Equal(-10, transition.Value);
    }

    [Fact]
    public void TabBarVisibilityAnimatesTheSidebarButKeepsItsToggleAndDisablesStaleHits()
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = true;
        app.State.customTabBarWidth = true;
        app.State.tabBarWidth = 175;
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        app.State.SyncAnimations(tab, 1000);
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        app.ui.Chrome.DrawTabs(canvas, 1000, 620, app.TabWidth(1000));
        Assert.Equal(175, app.TabWidth(1000));
        Assert.True(app.HitTabBar(100, 60));

        app.config.TabBarVisible = false;
        app.State.SyncAnimations(tab, 1100);
        var partial = app.State.tabBarVisibility.Advance(1190);
        Assert.True(partial > 0 && partial < 1);
        Assert.Equal(175 * partial, app.TabWidth(1000));
        Assert.False(app.HitTabBar(100, 60));
        app.ui.Chrome.DrawTabs(canvas, 1000, 620, app.TabWidth(1000));
        Assert.Equal(new SKRect(), app.State.sidebarDivider);
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.ToggleTabBar);
        Assert.Empty(app.State.tabRects);

        app.State.tabBarVisibility.Advance(1280);
        Assert.Equal(0, app.TabWidth(1000));
        app.config.TabBarVisible = true;
        app.State.SyncAnimations(tab, 1300);
        app.State.tabBarVisibility.Advance(1390);
        Assert.True(app.TabWidth(1000) > 0 && app.TabWidth(1000) < 175);
        app.State.tabBarVisibility.Advance(1480);
        Assert.Equal(175, app.TabWidth(1000));
        Assert.True(app.HitTabBar(100, 60));
    }

    [Fact]
    public void SwitchingTabsAndPaneFocusStartsSmoothTransitionsWithoutAnimatingInitialContent()
    {
        using var app = MouseApplication();
        var first = app.layout.Add(shell: "kaze-missing-shell");
        var firstPane = first.Active!;
        app.State.SyncAnimations(first, 1000);
        Assert.Equal(1, app.State.contentFade.Value);
        Assert.Equal(1, app.State.PaneFocus(firstPane, true, 1000));
        app.State.UpdateIndicator(first, new SKRect(10, 4, 90, 6), 1000);
        Assert.Equal(new SKRect(10, 4, 90, 6), app.State.Indicator);

        var second = app.layout.Add(shell: "kaze-missing-shell");
        var secondPane = second.Active!;
        app.State.SyncAnimations(second, 1100);
        Assert.Equal(0.65f, app.State.contentFade.Value);
        app.State.UpdateIndicator(second, new SKRect(110, 4, 190, 6), 1100);
        var focus = app.State.PaneFocus(firstPane, false, 1100);
        Assert.Equal(1, focus);
        Assert.Equal(1, app.State.PaneFocus(secondPane, true, 1100));
        app.State.SyncAnimations(second, 1170);
        Assert.True(app.State.contentFade.Value > 0.65f && app.State.contentFade.Value < 1);
        Assert.True(app.State.Indicator.Left > 10 && app.State.Indicator.Left < 110);
        Assert.True(app.State.PaneFocus(firstPane, false, 1170) < 1);
        app.State.SyncAnimations(second, 1300);
        Assert.Equal(1, app.State.contentFade.Value);
        Assert.Equal(new SKRect(110, 4, 190, 6), app.State.Indicator);
        Assert.Equal(0, app.State.PaneFocus(firstPane, false, 1300));
    }

    [Fact]
    public void PaneTransitionFadesTheRenderedContentWithoutChangingHitBounds()
    {
        using var app = MouseApplication();
        app.layout.Add(shell: "kaze-missing-shell");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        canvas.Clear(SKColors.Transparent);
        app.ui.Render(canvas, bounds);
        var pane = Assert.Single(app.State.paneRects).Rect;
        Assert.Equal(255, bitmap.GetPixel(300, 300).Alpha);
        app.State.contentFade.Reset(0.65f);
        canvas.Clear(SKColors.Transparent);
        app.ui.Render(canvas, bounds);
        Assert.Equal(pane, Assert.Single(app.State.paneRects).Rect);
        var alpha = bitmap.GetPixel(300, 300).Alpha;
        Assert.True(alpha > 150 && alpha < 180);
    }

    [Fact]
    public void WindowFadeAndTabBarTransitionsCanBeDisabledAndPersisted()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-transitions-{Guid.NewGuid():N}.toml");
        try
        {
            using var app = MouseApplication(path);
            app.State.windowFade.Reset(0);
            app.State.windowFade.Set(1, 1000);
            app.State.windowFade.Advance(1050);
            Assert.True(app.State.windowFade.Value > 0 && app.State.windowFade.Value < 1);
            app.ui.Settings.Setting(TerminalIds.PagePrefix + (int)TerminalSettingsPage.Animation);
            Assert.Contains(app.ui.Settings.SettingsRows(), value => value.Label == TerminalIds.Transitions && value.Value == "True");
            app.ui.Settings.Setting(TerminalIds.Transitions);
            Assert.False(app.config.Transitions);
            app.State.SyncAnimations(null, 1100);
            Assert.Equal(1, app.State.windowFade.Value);
            Assert.False(app.State.Animating);
            app.config.Save(path);
            Assert.Contains("transitions = false", File.ReadAllText(path));
            Assert.False(TerminalConfiguration.Load(path).Transitions);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void HorizontalTabBarKeepsItsToggleWhenHiddenAndTabClicksKeepTheirExistingHitTargets()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        app.State.SyncAnimations(tab, 1000);
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        app.ui.Render(canvas, new UiRect(0, 0, 1000, 620));
        var shown = app.State.tabToggleHit;
        var tabHit = Assert.Single(app.State.tabRects).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(tabHit.MidX, tabHit.MidY), MouseButton.Left);
        Assert.Same(tab, app.layout.Active);
        app.inputController.Mouse.MouseUp(MouseAt(tabHit.MidX, tabHit.MidY), MouseButton.Left);

        app.config.TabBarVisible = false;
        app.State.SyncAnimations(tab, 2000);
        app.State.tabBarVisibility.Advance(2180);
        app.ui.Chrome.DrawTabs(canvas, 1000, 620, 0);
        Assert.Equal(8, app.State.tabToggleHit.Left);
        Assert.Equal(42, app.State.newHit.Left);
        Assert.Empty(app.State.tabRects);
        Assert.True(app.State.tabToggleHit.Left < shown.Left);
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.ToggleTabBar && value.Rect == app.State.tabToggleHit);
    }
}
