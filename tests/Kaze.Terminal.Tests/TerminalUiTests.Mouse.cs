namespace Kaze.Terminal.Tests;

using System.Numerics;
using System.Reflection;
using Silk.NET.Input;
using Silk.NET.Windowing;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Fact]
    public void HoverFocusIsIndependentOfPointerHidingAndDoesNotStealMenuFocus()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var first = tab.Active!;
        var second = app.layout.Split(tab, true, shell: "kaze-missing-shell");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        app.ui.Render(canvas, new UiRect(0, 0, 1000, 620));
        var pane = app.State.paneRects.Single(value => ReferenceEquals(value.Pane, first)).Rect;
        var mouse = MouseAt(pane.MidX, pane.MidY);
        var cursor = DispatchProxy.Create<ICursor, CursorStub>();
        ((MouseStub)(object)mouse).Cursor = cursor;
        app.config.HideMouseWhenTyping = true;
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Same(second, tab.Active);
        app.inputController.Keyboard.KeyChar(KeyboardAt(), 'x');
        Assert.Equal(CursorMode.Hidden, cursor.CursorMode);
        app.config.FocusOnHover = true;
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Same(second, tab.Active);
        ((MouseStub)(object)mouse).Position = new Vector2(pane.MidX + 1, pane.MidY);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Equal(CursorMode.Normal, cursor.CursorMode);
        Assert.Same(first, tab.Active);
        app.layout.Focus(tab, second);
        app.State.menu = "tab";
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Same(second, tab.Active);
        app.State.menu = null;
        ((MouseStub)(object)mouse).Position = new Vector2(pane.MidX + 2, pane.MidY);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Same(first, tab.Active);
    }

    [Fact]
    public void MouseOverlayConsumesClicksBeforeButtonRouting()
    {
        using var app = MouseApplication();
        var state = app.State;
        state.overlay = TerminalIds.About;
        state.settingField = TerminalIds.TabTitle;
        state.contextTab = new TerminalTab();
        state.overlayRects.Add((TerminalIds.Cancel, MouseRect(10, 10)));

        app.inputController.Mouse.MouseDown(MouseAt(12, 12), MouseButton.Middle);

        Assert.Null(state.overlay);
        Assert.Null(state.settingField);
        Assert.Null(state.contextTab);

        state.overlay = TerminalIds.RenameTab;
        state.settingField = TerminalIds.FontFamily;
        state.settingValue = "Consolas";
        state.contextTab = new TerminalTab();
        var contextTab = state.contextTab;
        state.overlayRects.Add((TerminalIds.Apply, MouseRect(40, 10)));

        app.inputController.Mouse.MouseDown(MouseAt(42, 12), MouseButton.Right);

        Assert.Null(state.overlay);
        Assert.Null(state.settingField);
        Assert.Same(contextTab, state.contextTab);
        Assert.Equal("Consolas", app.config.FontFamily);
        Assert.Null(state.menu);
    }

    [Fact]
    public void MouseMenuHitsAreConsumedWhileMissesContinueToSettings()
    {
        using var app = MouseApplication();
        var state = app.State;
        state.settingsVisible = true;
        state.menu = "profiles";
        state.menuRects.Add((TerminalIds.About, MouseRect(10, 10)));
        state.settingsRects.Add((TerminalIds.SettingsSearch, MouseRect(30, 10)));

        app.inputController.Mouse.MouseDown(MouseAt(12, 12), MouseButton.Left);

        Assert.Null(state.menu);
        Assert.Equal(TerminalIds.About, state.overlay);
        Assert.False(state.settingsSearch);

        state.overlay = null;
        state.menu = "profiles";
        app.inputController.Mouse.MouseDown(MouseAt(32, 12), MouseButton.Left);

        Assert.Null(state.menu);
        Assert.True(state.settingsSearch);
    }

    [Fact]
    public void MouseSettingsRoutesFontSelectionBeforeFinishingForChrome()
    {
        using var app = MouseApplication();
        var state = app.State;
        state.settingsVisible = true;
        state.settingsRects.Add((TerminalIds.FontFamily, MouseRect(10, 10)));
        state.settingsRects.Add((TerminalIds.ToggleTabBar, MouseRect(70, 10)));
        state.fontFieldHit = MouseRect(10, 10);
        state.fontArrowHit = MouseRect(30, 10);
        state.fontOptionRects.Add(("Consolas", MouseRect(50, 10)));

        app.inputController.Mouse.MouseDown(MouseAt(12, 12), MouseButton.Left);
        Assert.Equal(TerminalIds.FontFamily, state.settingField);

        app.inputController.Mouse.MouseDown(MouseAt(32, 12), MouseButton.Left);
        Assert.False(state.fontDropdownOpen);
        app.inputController.Mouse.MouseDown(MouseAt(32, 12), MouseButton.Left);
        Assert.True(state.fontDropdownOpen);

        state.fontDropdownOpen = true;
        app.inputController.Mouse.MouseDown(MouseAt(52, 12), MouseButton.Left);
        Assert.Equal("Consolas", app.config.FontFamily);
        Assert.Null(state.settingField);
        Assert.False(state.fontDropdownOpen);

        state.settingField = TerminalIds.FontFamily;
        state.settingValue = "Custom Font";
        var tabBarVisible = app.config.TabBarVisible;
        app.inputController.Mouse.MouseDown(MouseAt(72, 12), MouseButton.Left);

        Assert.Equal("Custom Font", app.config.FontFamily);
        Assert.Equal(!tabBarVisible, app.config.TabBarVisible);
        Assert.Null(state.settingField);
    }

    [Fact]
    public void MouseRightClickRoutesSettingsBindingsAndTabContexts()
    {
        var config = Path.Combine(Path.GetTempPath(), $"kaze-mouse-{Guid.NewGuid():N}.toml");
        try
        {
            using var app = MouseApplication(config);
            var state = app.State;
            state.settingsVisible = true;
            state.settingsPage = TerminalSettingsPage.Keybindings;
            state.settingsRects.Add((TerminalIds.KeyPrefix + TerminalIds.NewTab, MouseRect(10, 10)));
            app.config.KeyBindings[TerminalIds.NewTab] = "Ctrl+Shift+T";

            app.inputController.Mouse.MouseDown(MouseAt(12, 12), MouseButton.Right);

            Assert.Equal("", app.config.KeyBindings[TerminalIds.NewTab]);
            Assert.True(File.Exists(config));
            Assert.Null(state.menu);

            var tab = app.layout.Add(shell: "kaze-missing-shell");
            state.settingsVisible = false;
            state.tabRects.Add((tab, MouseRect(30, 10)));
            app.inputController.Mouse.MouseDown(MouseAt(32, 12), MouseButton.Right);

            Assert.Equal("tab", state.menu);
            Assert.Same(tab, state.contextTab);
            state.contextTab = null;
            app.inputController.Mouse.MouseDown(MouseAt(52, 12), MouseButton.Right);
            Assert.Equal("pane", state.menu);
            Assert.Null(state.contextTab);

            state.newHit = MouseRect(70, 10);
            app.inputController.Mouse.MouseDown(MouseAt(72, 12), MouseButton.Right);
            Assert.Equal("profiles", state.menu);
            Assert.Equal(new SKPoint(state.newHit.Left, TerminalChrome.TitleHeight - 2), state.menuAnchor);
            Assert.Equal(new SKRect(), state.dropdownHit);
        }
        finally { File.Delete(config); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContextMenusKeepTheirPointerAnchorAcrossRenders(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);
        var tabHit = app.State.tabRects.Single(value => value.Tab == tab).Rect;
        var dropdown = app.State.dropdownHit;
        var tabPoint = new SKPoint(tabHit.Left + 10, tabHit.Top + 10);

        app.inputController.Mouse.MouseDown(MouseAt(tabPoint.X, tabPoint.Y), MouseButton.Right);
        app.ui.Render(canvas, bounds);

        Assert.Equal("tab", app.State.menu);
        Assert.Same(tab, app.State.contextTab);
        Assert.Equal(tabPoint, app.State.menuAnchor);
        Assert.Equal(new SKRect(tabPoint.X + 4, tabPoint.Y + 4, tabPoint.X + 256, tabPoint.Y + 4 + TerminalChrome.MenuRow), app.State.menuRects.Single(value => value.Label == TerminalIds.RenameTab).Rect);
        Assert.Equal(dropdown, app.State.dropdownHit);

        var panePoint = new SKPoint(420, 180);
        app.inputController.Mouse.MouseDown(MouseAt(panePoint.X, panePoint.Y), MouseButton.Right);
        app.ui.Render(canvas, bounds);

        Assert.Equal("pane", app.State.menu);
        Assert.Null(app.State.contextTab);
        Assert.Equal(panePoint, app.State.menuAnchor);
        Assert.Equal(new SKRect(424, 184, 676, 184 + TerminalChrome.MenuRow), app.State.menuRects.Single(value => value.Label == TerminalIds.Copy).Rect);
        Assert.Equal(dropdown, app.State.dropdownHit);
        Assert.Equal(10, app.State.menuRects.Count);

        app.inputController.Mouse.MouseMove(MouseAt(650, 250), new Vector2(650, 250));
        app.ui.Render(canvas, bounds);
        Assert.Equal(panePoint, app.State.menuAnchor);
        Assert.Equal(new SKRect(424, 184, 676, 184 + TerminalChrome.MenuRow), app.State.menuRects.Single(value => value.Label == TerminalIds.Copy).Rect);
    }

    [Fact]
    public void ContextMenusStayInsideTheWindowAtTheEdgesAndAfterResizing()
    {
        using var app = MouseApplication();
        app.layout.Add(shell: "kaze-missing-shell");
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);

        app.inputController.Mouse.MouseDown(MouseAt(2, 42), MouseButton.Right);
        app.ui.Render(canvas, bounds);
        var first = app.State.menuRects[0].Rect;
        Assert.Equal(new SKPoint(8, 46), first.Location);

        app.inputController.Mouse.MouseDown(MouseAt(798, 598), MouseButton.Right);
        app.ui.Render(canvas, bounds);
        first = app.State.menuRects[0].Rect;
        var last = app.State.menuRects[^1].Rect;
        Assert.Equal(new SKPoint(540, 292), first.Location);
        Assert.Equal(new SKPoint(792, 592), new SKPoint(last.Right, last.Bottom));

        using var smaller = new SKBitmap(400, 400);
        using var smallCanvas = new SKCanvas(smaller);
        app.ui.Render(smallCanvas, new UiRect(0, 0, 400, 400));
        first = app.State.menuRects[0].Rect;
        last = app.State.menuRects[^1].Rect;
        Assert.Equal(new SKPoint(798, 598), app.State.menuAnchor);
        Assert.Equal(new SKPoint(140, 92), first.Location);
        Assert.Equal(new SKPoint(392, 392), new SKPoint(last.Right, last.Bottom));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProfileMenusStayBelowTheirToolbarButtonAcrossRenders(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        app.layout.Add(shell: "kaze-missing-shell");
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);
        var plus = app.State.newHit;
        var dropdown = app.State.dropdownHit;
        var anchor = new SKPoint(plus.Left, TerminalChrome.TitleHeight - 2);

        app.inputController.Mouse.MouseDown(MouseAt(dropdown.MidX, dropdown.MidY), MouseButton.Left);
        app.ui.Render(canvas, bounds);

        Assert.Equal("profiles", app.State.menu);
        Assert.Equal(anchor, app.State.menuAnchor);
        Assert.Equal(new SKPoint(anchor.X + 4, anchor.Y + 4), app.State.menuRects[0].Rect.Location);
        Assert.Equal(plus, app.State.newHit);
        Assert.Equal(dropdown, app.State.dropdownHit);

        app.inputController.Mouse.MouseDown(MouseAt(750, 500), MouseButton.Left);
        Assert.Null(app.State.menu);
        app.inputController.Mouse.MouseDown(MouseAt(plus.MidX, plus.MidY), MouseButton.Right);
        app.ui.Render(canvas, bounds);

        Assert.Equal("profiles", app.State.menu);
        Assert.Equal(anchor, app.State.menuAnchor);
        Assert.Equal(new SKPoint(anchor.X + 4, anchor.Y + 4), app.State.menuRects[0].Rect.Location);
        Assert.Equal(plus, app.State.newHit);
        Assert.Equal(dropdown, app.State.dropdownHit);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(TerminalConfiguration.DefaultFontFamily)]
    public void ProfileMenusFitLongNamesAndKeepTheirHitsInsideTheWindow(string? font)
    {
        using var app = MouseApplication();
        app.config.UiFontFamily = font;
        string[] names = ["Visual Studio 2025 Community Developer Command Prompt", "Visual Studio 2025 Community Developer Command Prompt (x86)", "Visual Studio 2025 Community Developer PowerShell"];
        app.config.Profiles = names.Select(name => new TerminalProfile { Name = name, Shell = "kaze-missing-shell" }).ToList();
        app.ui.Menu.ShowMenu("profiles", new SKPoint(42, 38), false);
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(app.State.Palette.Background);

        app.ui.Menu.DrawMenu(canvas, 800, 600);

        var rows = app.State.menuRects.Take(names.Length).ToArray();
        Assert.Equal(names, rows.Select(item => item.Label));
        Assert.True(rows[0].Rect.Width > 252);
        Assert.Equal(46, rows[0].Rect.Left);
        Assert.All(rows, item => Assert.Equal(rows[0].Rect.Width, item.Rect.Width));
        var available = rows[0].Rect.Right - 6 - (rows[0].Rect.Left + 30);
        Assert.All(names, name => Assert.True(app.State.font.MeasureText(name) <= available, $"{name}: {app.State.font.MeasureText(name)} > {available}"));
        Assert.True(rows[0].Rect.Right < 796);
        Assert.True(HasMenuColor(bitmap, new SKRect(rows[0].Rect.Left + 30, rows[0].Rect.Top + 4, rows[0].Rect.Right - 6, rows[0].Rect.Bottom - 4), app.State.Palette.Foreground));
        Assert.False(HasMenuColor(bitmap, new SKRect(rows[0].Rect.Right + 1, rows[0].Rect.Top + 4, 800, rows[0].Rect.Bottom - 4), app.State.Palette.Foreground));

        app.inputController.Mouse.MouseDown(MouseAt(rows[1].Rect.Right - 8, rows[1].Rect.MidY), MouseButton.Left);
        Assert.Equal(names[1], app.layout.Active?.Title);
        Assert.Null(app.State.menu);
    }

    [Fact]
    public void ProfileMenusTruncateAtTheWindowEdgeWithoutChangingClicks()
    {
        using var app = MouseApplication();
        var name = "A very long profile " + new string('界', 40);
        app.config.Profiles = [new TerminalProfile { Name = name, Shell = "kaze-missing-shell" }];
        app.ui.Menu.ShowMenu("profiles", new SKPoint(360, 38), false);
        using var bitmap = new SKBitmap(400, 300);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(app.State.Palette.Background);

        app.ui.Menu.DrawMenu(canvas, 400, 300);

        var row = app.State.menuRects[0].Rect;
        var available = row.Right - 6 - (row.Left + 30);
        Assert.Equal(8, row.Left);
        Assert.Equal(392, row.Right);
        Assert.True(app.State.font.MeasureText(name) > available);
        var truncated = TerminalChrome.Ellipsis(app.State.font, name, available);
        Assert.EndsWith("…", truncated);
        Assert.True(app.State.font.MeasureText(truncated) <= available);
        Assert.True(HasMenuColor(bitmap, new SKRect(row.Left + 30, row.Top + 4, row.Right - 6, row.Bottom - 4), app.State.Palette.Foreground));
        Assert.False(HasMenuColor(bitmap, new SKRect(row.Right + 1, row.Top + 4, 400, row.Bottom - 4), app.State.Palette.Foreground));

        app.inputController.Mouse.MouseDown(MouseAt(row.Right - 8, row.MidY), MouseButton.Left);
        Assert.Equal(name, app.layout.Active?.Title);
        Assert.Null(app.State.menu);
    }

    [Fact]
    public void OverflowingMenusScrollWithoutScrollingTheTerminalAndKeepVisibleHits()
    {
        using var app = MouseApplication();
        var pane = app.layout.Add(shell: "kaze-missing-shell").Active!;
        var buffer = pane.Session!.Buffer;
        buffer.Write(string.Join("\r\n", Enumerable.Range(0, 60).Select(index => $"line{index}")));
        app.config.Profiles = Enumerable.Range(0, 20).Select(index => new TerminalProfile { Name = $"profile {index}", Shell = "kaze-missing-shell" }).ToList();
        using var bitmap = new SKBitmap(400, 300);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 400, 300);
        app.ui.Render(canvas, bounds);
        app.ui.Menu.ShowMenu("profiles", new SKPoint(42, 38), false);
        app.ui.Render(canvas, bounds);

        Assert.Equal(38, app.State.menuRect.Top);
        Assert.True(app.State.menuRect.Bottom <= 296);
        Assert.Equal("profile 0", app.State.menuRects[0].Label);
        Assert.Equal(8, app.State.menuVisibleRows);
        Assert.Equal(26, app.State.menuItemCount);
        var point = new SKPoint(app.State.menuRect.MidX, app.State.menuRect.MidY);
        app.inputController.Mouse.MouseScroll(MouseAt(point.X, point.Y), new ScrollWheel(0, -1));
        app.ui.Render(canvas, bounds);
        Assert.Equal(3, app.State.menuOffset);
        Assert.Equal("profile 3", app.State.menuRects[0].Label);
        Assert.DoesNotContain(app.State.menuRects, item => item.Label == "profile 0");
        Assert.Equal(0, buffer.ScrollOffset);

        for (var index = 0; index < 20; index++) app.inputController.Mouse.MouseScroll(MouseAt(point.X, point.Y), new ScrollWheel(0, -1));
        app.ui.Render(canvas, bounds);
        Assert.Equal(18, app.State.menuOffset);
        Assert.Equal("profile 18", app.State.menuRects[0].Label);
        Assert.Equal(TerminalIds.About, app.State.menuRects[^1].Label);
        Assert.Equal(0, buffer.ScrollOffset);

        app.inputController.Mouse.MouseScroll(MouseAt(390, 290), new ScrollWheel(0, 1f / 3));
        Assert.Equal(1, buffer.ScrollOffset);
        Assert.Equal(18, app.State.menuOffset);

        app.inputController.Mouse.MouseDown(MouseAt(app.State.menuRects[0].Rect.MidX, app.State.menuRects[0].Rect.MidY), MouseButton.Left);
        Assert.Equal("profile 18", app.layout.Active?.Title);
        Assert.Null(app.State.menu);
    }

    [Fact]
    public void ShortMenusConsumeWheelAndOverflowMenusCanBeNavigatedWithKeys()
    {
        using var app = MouseApplication();
        var pane = app.layout.Add(shell: "kaze-missing-shell").Active!;
        var buffer = pane.Session!.Buffer;
        buffer.Write(string.Join("\r\n", Enumerable.Range(0, 60).Select(index => $"line{index}")));
        using var bitmap = new SKBitmap(400, 300);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 400, 300);
        app.ui.Render(canvas, bounds);
        app.ui.Menu.ShowMenu("tab", new SKPoint(100, 100), false);
        app.ui.Render(canvas, bounds);
        var point = new SKPoint(app.State.menuRect.MidX, app.State.menuRect.MidY);

        app.inputController.Mouse.MouseScroll(MouseAt(point.X, point.Y), new ScrollWheel(0, -1));
        Assert.Equal(0, buffer.ScrollOffset);
        Assert.Equal(0, app.State.menuOffset);

        app.config.Profiles = Enumerable.Range(0, 20).Select(index => new TerminalProfile { Name = $"profile {index}", Shell = "kaze-missing-shell" }).ToList();
        app.ui.Menu.ShowMenu("profiles", new SKPoint(42, 38), false);
        app.ui.Render(canvas, bounds);
        Assert.Equal(0, app.State.menuOffset);
        Assert.True(app.ui.Menu.HandleKey(Key.End));
        app.ui.Render(canvas, bounds);
        Assert.Equal(25, app.State.menuSelection);
        Assert.Equal(TerminalIds.About, app.State.menuRects[^1].Label);
        Assert.True(app.ui.Menu.HandleKey(Key.Up));
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalIds.NewWindow, app.State.menuRects[^2].Label);
        Assert.True(app.ui.Menu.HandleKey(Key.Home));
        app.ui.Render(canvas, bounds);
        Assert.Equal(0, app.State.menuOffset);
        Assert.Equal(0, app.State.menuSelection);
        Assert.True(app.ui.Menu.HandleKey(Key.Down));
        Assert.True(app.ui.Menu.HandleKey(Key.Enter));
        Assert.Equal("profile 1", app.layout.Active?.Title);
        Assert.Null(app.State.menu);
    }

    [Fact]
    public void ProfileMenuListsOpenSshHostsAndRefreshesOnReopenWithoutChangingConfiguredProfiles()
    {
        var directory = Directory.CreateTempSubdirectory("kaze-menu-ssh-");
        try
        {
            using var app = MouseApplication();
            var config = Path.Combine(directory.FullName, "config");
            File.WriteAllText(config, "Host build\n HostName example.test\n User developer\n");
            File.WriteAllText(Path.Combine(directory.FullName, "known_hosts"), "backup.test ssh-ed25519 AAAA\n");
            app.services.RefreshSshProfiles(config, "ssh");
            app.config.Profiles = [new TerminalProfile { Name = "Local", Shell = "kaze-missing-shell" }, new TerminalProfile { Name = "SSH build", Shell = "configured-shell" }];
            using var bitmap = new SKBitmap(800, 600);
            using var canvas = new SKCanvas(bitmap);
            var bounds = new UiRect(0, 0, 800, 600);

            app.ui.Menu.ShowMenu("profiles", new SKPoint(42, 38), false);
            app.ui.Render(canvas, bounds);
            Assert.Equal(["Local", "SSH build", TerminalIds.Settings], app.State.menuRects.Take(3).Select(item => item.Label));
            Assert.DoesNotContain(app.State.menuRects, item => item.Label == "SSH backup.test");
            Assert.Equal(2, app.config.Profiles.Count);
            Assert.Equal("configured-shell", app.sessions.Profile("SSH build")?.Shell);

            File.WriteAllText(config, "Host deploy\n HostName deploy.test\n");
            app.ui.Menu.ShowMenu("profiles", new SKPoint(42, 38));
            app.ui.Menu.ShowMenu("profiles", new SKPoint(42, 38));
            app.ui.Render(canvas, bounds);
            Assert.Equal(["Local", "SSH build", "SSH deploy", TerminalIds.Settings], app.State.menuRects.Take(4).Select(item => item.Label));
            Assert.DoesNotContain(app.State.menuRects, item => item.Label == "SSH backup.test");
            var row = app.State.menuRects.Single(item => item.Label == "SSH deploy").Rect;
            app.inputController.Mouse.MouseDown(MouseAt(row.MidX, row.MidY), MouseButton.Left);
            Assert.Equal("SSH deploy", app.layout.Active?.Title);
            var session = app.layout.Active?.Active?.Session;
            Assert.NotNull(session);
            Assert.Equal("ssh", session.Shell);
            Assert.Equal(["deploy"], session.Arguments);
            Assert.Equal(2, app.config.Profiles.Count);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void ProfileMenuSeparatesLocalContainersSshAndSettingsWithoutMakingSeparatorsActions()
    {
        using var app = MouseApplication();
        app.config.Profiles =
        [
            new TerminalProfile { Name = "SSH configured", Shell = "configured-shell" },
            new TerminalProfile { Name = "PowerShell", Shell = "pwsh.exe" },
            new TerminalProfile { Name = "Work container", Shell = @"C:\tools\docker.exe" },
            new TerminalProfile { Name = "podman service", Shell = "configured-shell" },
            new TerminalProfile { Name = "Remote", Shell = "/usr/bin/ssh" },
            new TerminalProfile { Name = "cmd", Shell = "cmd.exe" }
        ];
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Menu.ShowMenu("profiles", new SKPoint(42, 38), false);
        app.ui.Render(canvas, bounds);

        string[] names = ["PowerShell", "cmd", "Work container", "podman service", "SSH configured", "Remote", TerminalIds.Settings, TerminalIds.OpenConfigPath, TerminalIds.OpenConfigFile, TerminalIds.ImportAlacrittyConfig, TerminalIds.NewWindow, TerminalIds.About];
        Assert.Equal(names, app.State.menuRects.Select(item => item.Label));
        Assert.Equal(names.Length, app.State.menuItemCount);
        Assert.Equal(3, app.State.menuSeparators.Count);
        foreach (var (separator, index) in app.State.menuSeparators.Select((separator, index) => (separator, index)))
        {
            var boundary = index == 0 ? 1 : index == 1 ? 3 : 5;
            var previous = app.State.menuRects[boundary].Rect;
            var next = app.State.menuRects[boundary + 1].Rect;
            Assert.Equal(previous.Bottom, separator.Top);
            Assert.Equal(next.Top, separator.Bottom);
            Assert.Equal(9, separator.Height);
            Assert.Equal(app.State.Palette.Border, bitmap.GetPixel((int)separator.MidX, (int)separator.MidY));
            app.inputController.Mouse.MouseDown(MouseAt(separator.MidX, separator.MidY), MouseButton.Left);
            Assert.Equal("profiles", app.State.menu);
            Assert.Empty(app.layout.Tabs);
        }
        Assert.True(app.ui.Menu.HandleKey(Key.Down));
        Assert.True(app.ui.Menu.HandleKey(Key.Down));
        Assert.True(app.ui.Menu.HandleKey(Key.Down));
        Assert.Equal(2, app.State.menuSelection);
        app.ui.Render(canvas, bounds);
        Assert.Equal("Work container", app.State.menuRects[2].Label);
        Assert.True(app.ui.Menu.HandleKey(Key.End));
        Assert.Equal(names.Length - 1, app.State.menuSelection);
        Assert.True(app.ui.Menu.HandleKey(Key.Up));
        Assert.Equal(TerminalIds.NewWindow, names[app.State.menuSelection]);
    }

    [Fact]
    public void ProfileMenuSeparatorsRemainVisibleAtScrollBoundariesAndDisappearForEmptyGroups()
    {
        using var app = MouseApplication();
        app.config.Profiles = Enumerable.Range(0, 20).Select(index => new TerminalProfile { Name = $"local {index}", Shell = "kaze-missing-shell" }).ToList();
        app.config.Profiles.Add(new TerminalProfile { Name = "SSH remote", Shell = "ssh" });
        using var bitmap = new SKBitmap(400, 300);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 400, 300);
        app.ui.Menu.ShowMenu("profiles", new SKPoint(42, 38), false);
        app.ui.Render(canvas, bounds);
        Assert.Empty(app.State.menuSeparators);

        for (var index = 0; index < 20; index++) app.ui.Menu.Scroll(3);
        app.ui.Render(canvas, bounds);
        Assert.Single(app.State.menuSeparators);
        Assert.Equal(20, app.State.menuOffset);
        Assert.Equal("SSH remote", app.State.menuRects[0].Label);
        Assert.Equal(TerminalIds.About, app.State.menuRects[^1].Label);
        Assert.True(app.State.menuRect.Bottom <= 296);
        app.State.menuSelection = 20;
        Assert.True(app.ui.Menu.HandleKey(Key.Up));
        app.ui.Render(canvas, bounds);
        Assert.Equal("local 19", app.State.menuRects[0].Label);
        Assert.Equal(19, app.State.menuOffset);
        Assert.Equal(2, app.State.menuSeparators.Count);
        Assert.True(app.ui.Menu.HandleKey(Key.Down));
        app.ui.Render(canvas, bounds);
        Assert.Equal("SSH remote", app.State.menuRects[1].Label);
        Assert.Equal(TerminalIds.Settings, app.State.menuRects[2].Label);

        app.config.Profiles = [];
        app.ui.Menu.ShowMenu("profiles", new SKPoint(42, 38), false);
        app.ui.Render(canvas, bounds);
        Assert.Empty(app.State.menuSeparators);
        Assert.Equal(TerminalIds.Settings, app.State.menuRects[0].Label);
        Assert.Equal(6, app.State.menuItemCount);
    }

    [Fact]
    public void MouseSearchActionsInputAndDragConsumeTheirHits()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var pane = tab.Active!;
        pane.Session!.Buffer.Write("target target");
        var search = app.sessions.Search(pane);
        search.Query = "target";
        var state = app.State;
        state.searchVisible = true;
        state.searchRects.Add((TerminalIds.Case, MouseRect(10, 10)));
        state.searchRects.Add((TerminalIds.Next, MouseRect(30, 10)));
        state.searchRects.Add((TerminalIds.Close, MouseRect(50, 10)));
        state.searchPosition = new SKPoint(100, 100);
        state.searchCard = MouseRect(100, 100);
        state.inputHit = new SKRect(110, 100, 115, 110);

        app.inputController.Mouse.MouseDown(MouseAt(12, 12), MouseButton.Left);
        Assert.True(search.MatchCase);
        Assert.Equal(0, search.Selected);
        app.inputController.Mouse.MouseDown(MouseAt(32, 12), MouseButton.Left);
        Assert.Equal(1, search.Selected);
        app.inputController.Mouse.MouseDown(MouseAt(52, 12), MouseButton.Left);
        Assert.False(state.searchVisible);

        state.searchVisible = true;
        state.searchFocused = false;
        app.inputController.Mouse.MouseDown(MouseAt(112, 102), MouseButton.Left);
        Assert.True(state.searchFocused);
        Assert.False(state.searchDragging);
        app.inputController.Mouse.MouseDown(MouseAt(102, 103), MouseButton.Left);
        Assert.True(state.searchDragging);
        Assert.Equal(new SKPoint(2, 3), state.searchDragOrigin);
    }

    [Fact]
    public void MouseTabsDividersAndPaneDoubleClicksKeepTheirPrecedence()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var pane = tab.Active!;
        var secondPane = app.layout.Split(tab, true, shell: "kaze-missing-shell");
        var state = app.State;
        state.tabRects.Add((tab, MouseRect(10, 10)));
        state.tabCloseRects.Add((tab, MouseRect(15, 10)));
        state.dividerRects.Add((tab.Root!, MouseRect(40, 100)));
        state.paneRects.Add((pane, new SKRect(70, 100, 150, 140)));

        app.inputController.Mouse.MouseDown(MouseAt(12, 12), MouseButton.Left);
        Assert.Same(tab, state.dragTab);
        Assert.Same(tab, app.manager.Drag?.Tab);
        Assert.Same(secondPane, tab.Active);
        app.inputController.Mouse.MouseDown(MouseAt(17, 12), MouseButton.Left);
        Assert.Equal(TerminalIds.CloseWindow, state.overlay);
        Assert.Same(tab, Assert.Single(app.layout.Tabs));
        app.ui.Overlay.Cancel();
        app.layout.CloseTab(tab);
        Assert.Empty(app.layout.Tabs);

        var newTab = app.layout.Add(shell: "kaze-missing-shell");
        app.layout.Split(newTab, true, shell: "kaze-missing-shell");
        state.tabRects.Clear();
        state.tabCloseRects.Clear();
        state.dividerRects.Clear();
        state.dividerRects.Add((newTab.Root!, MouseRect(40, 100)));
        app.inputController.Mouse.MouseDown(MouseAt(42, 102), MouseButton.Left);
        Assert.Same(newTab.Root, state.dividerDrag);

        state.dividerDrag = null;
        state.paneRects.Clear();
        state.paneRects.Add((newTab.Active!, new SKRect(70, 100, 150, 140)));
        newTab.Active!.Session!.Buffer.Write("hello world");
        state.searchFocused = true;
        state.lastClick = Environment.TickCount64;
        state.lastPoint = new SKPoint(81, 105);
        app.inputController.Mouse.MouseDown(MouseAt(81, 105), MouseButton.Left);

        Assert.False(state.searchFocused);
        Assert.Same(newTab.Active, state.dragPane);
        Assert.Equal("hello", app.sessions.View(newTab.Active!).SelectedText(newTab.Active!.Session!.Buffer));
    }

    [Fact]
    public void DoubleClickKeepsTheSelectedWordAndDoesNotRedrawUnchangedPaneRows()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        var pane = tab.Active!;
        var buffer = pane.Session!.Buffer;
        var view = app.sessions.View(pane);
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);
        buffer.Write("commit abcdef1234 message");
        app.ui.Render(canvas, bounds);
        var rect = app.State.paneRects.Single().Rect;
        var x = rect.Left + 10 + view.CellWidth * 9.5f;
        var y = rect.Top + 8;
        var mouse = MouseAt(x, y);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        var changed = 0;
        app.layout.Changed += () => changed++;
        app.inputController.Mouse.MouseDown(mouse, MouseButton.Left);
        app.inputController.Mouse.MouseUp(mouse, MouseButton.Left);
        app.inputController.Mouse.MouseDown(mouse, MouseButton.Left);
        app.inputController.Mouse.MouseDoubleClick(mouse, MouseButton.Left, mouse.Position);
        app.ui.Render(canvas, bounds);
        Assert.Equal("abcdef1234", view.SelectedText(buffer));
        Assert.Equal(0, changed);
        app.dirty = 0;
        ((MouseStub)(object)mouse).Position = new Vector2(x + 1, y);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Equal(0, app.dirty);
        ((MouseStub)(object)mouse).Position = new Vector2(x - 2 * view.CellWidth, y);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Equal("abcdef1234", view.SelectedText(buffer));
        Assert.Equal(0, app.dirty);
        ((MouseStub)(object)mouse).Position = new Vector2(x + 2 * view.CellWidth, y);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Equal("abcdef1234", view.SelectedText(buffer));
        Assert.Equal(0, app.dirty);
        app.inputController.Mouse.MouseUp(mouse, MouseButton.Left);
        Assert.Equal("abcdef1234", view.SelectedText(buffer));
        app.ui.Render(canvas, bounds);
        app.ui.Render(canvas, bounds);
        Assert.Equal(0, view.LastRowsRedrawn);
    }

    [Fact]
    public void MouseMovementInPaneDoesNotInvalidateUnlessItChangesHoverOrSelection()
    {
        using var app = MouseApplication();
        var pane = app.layout.Add(shell: "kaze-missing-shell").Active!;
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 800, 600);
        app.ui.Render(canvas, bounds);
        var rect = app.State.paneRects.Single().Rect;
        var mouse = MouseAt(rect.Left + 70, rect.Top + 80);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        app.dirty = 0;
        ((MouseStub)(object)mouse).Position = new Vector2(rect.Left + 72, rect.Top + 81);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Equal(0, app.dirty);
        ((MouseStub)(object)mouse).Position = new Vector2(rect.Left + 110, rect.Top + 81);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Equal(0, app.dirty);
        var scrollbar = app.State.scrollbars.Single().Geometry;
        ((MouseStub)(object)mouse).Position = new Vector2(scrollbar.Track.Left + 1, scrollbar.Track.MidY);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Equal(1, app.dirty);
        app.dirty = 0;
        ((MouseStub)(object)mouse).Position = new Vector2(rect.MidX, 15);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Equal(1, app.dirty);
    }

    [Fact]
    public void MouseSelectionFollowsItsLineWhenThePaneScrolls()
    {
        using var app = MouseApplication();
        var pane = app.layout.Add(shell: "kaze-missing-shell").Active!;
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        app.ui.Render(canvas, new UiRect(0, 0, 800, 600));
        var buffer = pane.Session!.Buffer;
        var view = app.sessions.View(pane);
        var rect = app.State.paneRects.Single().Rect;
        buffer.Write(string.Join("\r\n", Enumerable.Range(0, buffer.Rows + 3).Select(index => $"item{index:00}")));
        var row = buffer.Rows - 2;
        var start = new SKPoint(rect.Left + 12, rect.Top + 8 + row * view.CellHeight);
        var end = new SKPoint(start.X + 6 * view.CellWidth, start.Y);
        var expected = $"item{buffer.Rows + 1:00}";

        app.inputController.Mouse.MouseDown(MouseAt(start.X, start.Y), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(end.X, end.Y), new Vector2(end.X, end.Y));
        app.inputController.Mouse.MouseUp(MouseAt(end.X, end.Y), MouseButton.Left);
        Assert.Equal(expected, view.SelectedText(buffer));

        app.inputController.Mouse.MouseScroll(MouseAt(400, 200), new ScrollWheel(0, 1f / 3));
        Assert.Equal(1, buffer.ScrollOffset);
        Assert.Equal(expected, view.SelectedText(buffer));
        app.ui.Render(canvas, new UiRect(0, 0, 800, 600));
        Assert.Equal(expected, view.SelectedText(buffer));
    }

    [Fact]
    public void MouseChromeAndSidebarDragConsumeTheirHits()
    {
        using var app = MouseApplication();
        var state = app.State;
        state.settingsRects.Add((TerminalIds.ToggleTabBar, MouseRect(10, 10)));
        state.settingsRects.Add((TerminalIds.Profiles, MouseRect(50, 10)));
        state.sidebarDivider = MouseRect(30, 60);
        state.tabBarWidth = 60;
        state.newHit = MouseRect(100, 10);
        var tabBarVisible = app.config.TabBarVisible;

        app.inputController.Mouse.MouseDown(MouseAt(32, 62), MouseButton.Left);
        Assert.True(state.sidebarDragging);
        Assert.Equal(-3, state.sidebarDragOrigin);

        state.sidebarDragging = false;
        app.inputController.Mouse.MouseDown(MouseAt(12, 12), MouseButton.Left);
        Assert.Equal(!tabBarVisible, app.config.TabBarVisible);
        app.inputController.Mouse.MouseDown(MouseAt(52, 12), MouseButton.Left);
        Assert.Equal("profiles", state.menu);
    }

    [Fact]
    public void SettingsSidebarDragResizesOnlySettingsAndKeepsItsWidthWhenReopened()
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = true;
        app.State.customTabBarWidth = true;
        app.State.tabBarWidth = 175;
        app.ui.Settings.ToggleSettings();
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var palette = app.State.Palette;
        var divider = app.State.settingsSidebarDivider;
        Assert.Equal(new SKRect(237, TerminalChrome.TitleHeight, 243, 620), divider);
        Assert.Equal(new SKRect(), app.State.sidebarDivider);
        Assert.Equal(palette.Border, bitmap.GetPixel(239, 60));
        var mouse = MouseAt(240, 60);
        var cursor = DispatchProxy.Create<ICursor, CursorStub>();
        ((MouseStub)(object)mouse).Cursor = cursor;
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        app.ui.Render(canvas, bounds);
        Assert.Equal(palette.Accent, bitmap.GetPixel(239, 60));
        Assert.Equal(StandardCursor.HResize, cursor.StandardCursor);
        ((MouseStub)(object)mouse).Position = new Vector2(240, 15);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Equal(StandardCursor.Default, cursor.StandardCursor);
        Assert.False(divider.Contains(new SKPoint(240, 15)));

        ((MouseStub)(object)mouse).Position = new Vector2(242, 60);
        app.inputController.Mouse.MouseDown(mouse, MouseButton.Left);
        Assert.True(app.State.settingsSidebarDragging);
        Assert.False(app.State.sidebarDragging);
        Assert.False(app.State.windowDragging);
        Assert.False(app.State.settingsSearch);
        Assert.Equal(TerminalSettingsPage.General, app.State.settingsPage);
        Assert.Equal(2, app.State.sidebarDragOrigin);
        ((MouseStub)(object)mouse).Position = new Vector2(302, 60);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        app.ui.Render(canvas, bounds);
        Assert.Equal(300, app.State.settingsSidebarWidth);
        Assert.Equal(300, app.State.settingsSidebarDivider.MidX);
        Assert.Equal(175, app.State.tabBarWidth);
        Assert.False(app.State.settingsSearch);
        Assert.Equal(TerminalSettingsPage.General, app.State.settingsPage);
        var navigation = app.State.settingsRects.Single(value => value.Label == TerminalIds.PagePrefix + (int)TerminalSettingsPage.General).Rect;
        Assert.True(navigation.Right < app.State.settingsSidebarDivider.Left);
        Assert.True(app.State.settingsRects.Single(value => value.Label == TerminalIds.SettingsSearch).Rect.Right < 300);

        ((MouseStub)(object)mouse).LeftPressed = false;
        app.inputController.Mouse.MouseUp(mouse, MouseButton.Left);
        Assert.False(app.State.settingsSidebarDragging);
        ((MouseStub)(object)mouse).Position = new Vector2(250, 60);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        app.ui.Render(canvas, bounds);
        Assert.Equal(300, app.State.settingsSidebarWidth);
        Assert.Equal(StandardCursor.Default, cursor.StandardCursor);

        app.ui.Settings.ToggleSettings();
        app.ui.Render(canvas, bounds);
        Assert.Equal(175, app.State.sidebarDivider.MidX);
        Assert.Equal(new SKRect(), app.State.settingsSidebarDivider);
        app.ui.Settings.ToggleSettings();
        app.ui.Render(canvas, bounds);
        Assert.Equal(300, app.State.settingsSidebarWidth);
        Assert.Equal(300, app.State.settingsSidebarDivider.MidX);
        Assert.Equal(175, app.State.tabBarWidth);
    }

    [Fact]
    public void SettingsSidebarClampsToTheWindowAndAdaptsNarrowContent()
    {
        using var app = MouseApplication();
        app.ui.Settings.ToggleSettings();
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        Assert.Equal(240, app.State.settingsSidebarWidth);
        app.inputController.Mouse.MouseDown(MouseAt(240, 60), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(5000, 60), new Vector2(5000, 60));
        app.ui.Render(canvas, bounds);
        Assert.Equal(360, app.State.settingsSidebarWidth);
        app.inputController.Mouse.MouseMove(MouseAt(-5000, 60), new Vector2(-5000, 60));
        app.ui.Render(canvas, bounds);
        Assert.Equal(120, app.State.settingsSidebarWidth);
        app.inputController.Mouse.MouseMove(MouseAt(300, 60), new Vector2(300, 60));
        app.ui.Render(canvas, bounds);
        Assert.Equal(300, app.State.settingsSidebarWidth);
        app.inputController.Mouse.MouseUp(MouseAt(300, 60), MouseButton.Left);

        using var smallBitmap = new SKBitmap(400, 400);
        using var smallCanvas = new SKCanvas(smallBitmap);
        var smallBounds = new UiRect(0, 0, 400, 400);
        app.ui.Render(smallCanvas, smallBounds);
        Assert.Equal(160, app.State.settingsSidebarWidth);
        Assert.Equal(160, app.State.settingsSidebarDivider.MidX);
        Assert.Equal(300, app.State.settingsSidebarPreferredWidth);
        var smallSearch = app.State.settingsRects.Single(value => value.Label == TerminalIds.SettingsSearch).Rect;
        Assert.Equal(14, smallSearch.Left);
        Assert.Equal(146, smallSearch.Right);

        app.inputController.Mouse.MouseDown(MouseAt(158, 60), MouseButton.Left);
        Assert.True(app.State.settingsSidebarDragging);
        Assert.Equal(-2, app.State.sidebarDragOrigin);
        app.inputController.Mouse.MouseMove(MouseAt(142, 60), new Vector2(142, 60));
        app.ui.Render(smallCanvas, smallBounds);
        Assert.Equal(144, app.State.settingsSidebarWidth);
        var released = MouseAt(150, 60);
        ((MouseStub)(object)released).LeftPressed = false;
        app.inputController.Mouse.MouseMove(released, released.Position);
        Assert.False(app.State.settingsSidebarDragging);
        app.inputController.Mouse.MouseMove(MouseAt(300, 60), new Vector2(300, 60));
        Assert.Equal(144, app.State.settingsSidebarWidth);
        app.ui.Render(canvas, bounds);
        Assert.Equal(144, app.State.settingsSidebarWidth);

        app.State.settingsSidebarPreferredWidth = 360;
        using var mediumBitmap = new SKBitmap(700, 620);
        using var mediumCanvas = new SKCanvas(mediumBitmap);
        app.ui.Render(mediumCanvas, new UiRect(0, 0, 700, 620));
        var search = app.State.settingsRects.Single(value => value.Label == TerminalIds.SettingsSearch).Rect;
        var row = app.State.settingsRects.Single(value => value.Label == TerminalIds.WorkingDirectory).Rect;
        Assert.Equal(TerminalChrome.SettingsSearchTop, search.Top);
        Assert.Equal(94, row.Height);
        Assert.True(row.Right < 700);
        Assert.Equal(70, app.State.settingsRects.Single(value => value.Label == TerminalIds.Save).Rect.Width);
    }

    [Fact]
    public void VerticalSidebarResizesBelowTheTitleBarWithoutChangingWindowControls()
    {
        using var app = MouseApplication();
        app.layout.Add(shell: "kaze-missing-shell");
        app.config.VerticalTabs = true;
        app.State.customTabBarWidth = true;
        app.State.tabBarWidth = 175;
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);

        Assert.Equal(TerminalChrome.TitleHeight, app.State.sidebarDivider.Top);
        Assert.Equal(620, app.State.sidebarDivider.Bottom);
        Assert.True(app.State.titleDrag.Contains(new SKPoint(175, 15)));
        Assert.False(app.State.sidebarDivider.Contains(new SKPoint(175, 15)));
        Assert.False(app.HitTabBar(100, 15));
        Assert.True(app.HitTabBar(100, 60));
        var title = app.State.titleDrag;
        var controls = app.State.settingsRects.Where(value => value.Rect.Top < TerminalChrome.TitleHeight).ToArray();
        var initial = bitmap.GetPixel(174, 60);
        app.inputController.Mouse.MouseMove(MouseAt(175, 60), new Vector2(175, 60));
        app.ui.Render(canvas, bounds);
        Assert.NotEqual(initial, bitmap.GetPixel(174, 60));

        app.inputController.Mouse.MouseDown(MouseAt(175, 60), MouseButton.Left);
        Assert.True(app.State.sidebarDragging);
        Assert.False(app.State.windowDragging);
        app.inputController.Mouse.MouseMove(MouseAt(250, 60), new Vector2(250, 60));
        app.ui.Render(canvas, bounds);
        Assert.Equal(250, app.State.tabBarWidth);
        Assert.Equal(250, app.State.sidebarDivider.MidX);
        Assert.Equal(250, app.State.paneRects.Single().Rect.Left);
        Assert.Equal(title, app.State.titleDrag);
        Assert.Equal(controls, app.State.settingsRects.Where(value => value.Rect.Top < TerminalChrome.TitleHeight).ToArray());

        app.inputController.Mouse.MouseMove(MouseAt(4000, 60), new Vector2(4000, 60));
        app.ui.Render(canvas, bounds);
        Assert.Equal(840, app.State.tabBarWidth);
        app.inputController.Mouse.MouseMove(MouseAt(20, 60), new Vector2(20, 60));
        app.ui.Render(canvas, bounds);
        Assert.Equal(84, app.State.tabBarWidth);
        Assert.Equal(84, app.State.sidebarDivider.MidX);
        Assert.Equal(title, app.State.titleDrag);
        Assert.Equal(controls, app.State.settingsRects.Where(value => value.Rect.Top < TerminalChrome.TitleHeight).ToArray());
        app.inputController.Mouse.MouseUp(MouseAt(84, 60), MouseButton.Left);
        Assert.False(app.State.sidebarDragging);
        app.inputController.Mouse.MouseMove(MouseAt(300, 60), new Vector2(300, 60));
        Assert.Equal(84, app.State.tabBarWidth);

        app.inputController.Mouse.MouseDown(MouseAt(84, 60), MouseButton.Left);
        Assert.True(app.State.sidebarDragging);
        Assert.False(app.State.windowDragging);
        app.inputController.Mouse.MouseUp(MouseAt(84, 60), MouseButton.Left);

        app.config.TabBarVisible = false;
        app.ui.Render(canvas, bounds);
        Assert.Equal(new SKRect(), app.State.sidebarDivider);
        app.config.TabBarVisible = true;
        app.config.VerticalTabs = false;
        app.ui.Render(canvas, bounds);
        Assert.Equal(new SKRect(), app.State.sidebarDivider);
    }

    [Fact]
    public void SidebarDragUsesItsRenderedEdgeWhenTheWindowHasShrunk()
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = true;
        app.State.customTabBarWidth = true;
        app.State.tabBarWidth = 500;
        using var bitmap = new SKBitmap(400, 400);
        using var canvas = new SKCanvas(bitmap);
        app.ui.Chrome.DrawTabs(canvas, 400, 400, app.TabWidth(400));
        Assert.Equal(240, app.State.sidebarDivider.MidX);

        app.inputController.Mouse.MouseDown(MouseAt(238, 60), MouseButton.Left);
        Assert.Equal(-2, app.State.sidebarDragOrigin);
        app.inputController.Mouse.MouseMove(MouseAt(120, 60), new Vector2(120, 60));
        Assert.Equal(122, app.State.tabBarWidth);
        Assert.Equal(122, app.TabWidth(400));

        var released = MouseAt(110, 60);
        ((MouseStub)(object)released).LeftPressed = false;
        app.inputController.Mouse.MouseMove(released, new Vector2(110, 60));
        Assert.False(app.State.sidebarDragging);
        Assert.Equal(122, app.State.tabBarWidth);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EmptyTitleBarDragsTheWindowWithoutResizingTabs(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        app.State.customTabBarWidth = true;
        app.State.tabBarWidth = 175;
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);

        foreach (var point in new[] { new SKPoint(7, 15), new SKPoint(175, 15), new SKPoint(500, 15), new SKPoint(880, 15) })
        {
            Assert.True(app.State.titleDrag.Contains(point));
            app.inputController.Mouse.MouseDown(MouseAt(point.X, point.Y), MouseButton.Left);
            Assert.False(app.State.sidebarDragging);
            Assert.Equal(NativeWindowChrome.ResizeEdge.None, app.State.windowResize);
            Assert.Null(app.State.dragTab);
            Assert.True(app.State.windowDragging || app.WindowHandle != 0);
            Assert.Equal(175, app.State.tabBarWidth);
            app.inputController.Mouse.MouseUp(MouseAt(point.X, point.Y), MouseButton.Left);
            Assert.False(app.State.windowDragging);
        }
        Assert.Equal(175, app.State.tabBarWidth);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DoubleClickingEmptyTitleBarTogglesMaximizeInTerminalAndSettings(bool settings)
    {
        using var app = MouseApplication();
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        if (settings) app.ui.Settings.ToggleSettings();
        app.ui.Render(canvas, new UiRect(0, 0, 1000, 620));
        var point = new Vector2(500, 15);
        var mouse = MouseAt(point.X, point.Y);
        var controller = app.inputController.Mouse;

        controller.MouseDown(mouse, MouseButton.Left);
        controller.MouseUp(mouse, MouseButton.Left);
        Assert.Equal(WindowState.Normal, app.window.WindowState);
        controller.MouseDown(mouse, MouseButton.Left);
        controller.MouseDoubleClick(mouse, MouseButton.Left, point);
        Assert.Equal(WindowState.Maximized, app.window.WindowState);
        Assert.False(app.State.windowDragging);
        controller.MouseUp(mouse, MouseButton.Left);
        controller.MouseDoubleClick(mouse, MouseButton.Left, point);
        Assert.Equal(WindowState.Normal, app.window.WindowState);
    }

    [Fact]
    public void DoubleClickDoesNotMaximizeOnTabsChromeControlsOrOutsideTheTitleBar()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        app.ui.Render(canvas, new UiRect(0, 0, 1000, 620));
        var controller = app.inputController.Mouse;
        var tabHit = app.State.tabRects.Single(value => value.Tab == tab).Rect;
        var maximize = app.State.settingsRects.Single(value => value.Label == TerminalIds.Maximize).Rect;
        var newTab = app.State.newHit;
        var dropdown = app.State.dropdownHit;
        foreach (var hit in new[] { tabHit, maximize, newTab, dropdown, new SKRect(500, 100, 600, 150) })
        {
            var point = new Vector2(hit.MidX, hit.MidY);
            controller.MouseDoubleClick(MouseAt(point.X, point.Y), MouseButton.Left, point);
            Assert.Equal(WindowState.Normal, app.window.WindowState);
        }
        var title = new Vector2(500, 15);
        controller.MouseDoubleClick(MouseAt(title.X, title.Y), MouseButton.Right, title);
        Assert.Equal(WindowState.Normal, app.window.WindowState);
        app.State.overlay = TerminalIds.About;
        controller.MouseDoubleClick(MouseAt(title.X, title.Y), MouseButton.Left, title);
        Assert.Equal(WindowState.Normal, app.window.WindowState);
    }

    [Fact]
    public void WindowEdgesResizeWithoutChangingTheSidebarOrHandlingTitleControls()
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = true;
        app.State.customTabBarWidth = true;
        app.State.tabBarWidth = 175;
        app.State.titleDrag = new SKRect(0, 0, 1000, TerminalChrome.TitleHeight);
        app.State.settingsRects.Add((TerminalIds.CloseWindow, new SKRect(950, 4, 990, 36)));
        app.State.sidebarDivider = new SKRect(172, TerminalChrome.TitleHeight, 178, 620);

        app.inputController.Mouse.MouseDown(MouseAt(2, 100), MouseButton.Left);
        Assert.Equal(NativeWindowChrome.ResizeEdge.Left, app.State.windowResize);
        Assert.False(app.State.sidebarDragging);
        Assert.False(app.State.windowDragging);
        Assert.Equal(175, app.State.tabBarWidth);
        app.inputController.Mouse.MouseUp(MouseAt(2, 100), MouseButton.Left);
        Assert.Equal(NativeWindowChrome.ResizeEdge.None, app.State.windowResize);

        app.inputController.Mouse.MouseDown(MouseAt(998, 2), MouseButton.Left);
        Assert.Equal(NativeWindowChrome.ResizeEdge.TopRight, app.State.windowResize);
        Assert.False(app.closing);
        app.inputController.Mouse.MouseUp(MouseAt(998, 2), MouseButton.Left);

        app.inputController.Mouse.MouseDown(MouseAt(998, 618), MouseButton.Left);
        Assert.Equal(NativeWindowChrome.ResizeEdge.BottomRight, app.State.windowResize);
        app.inputController.Mouse.MouseMove(MouseAt(1058, 658), new Vector2(1058, 658));
        Assert.Equal(1060, app.window.Size.X);
        Assert.Equal(660, app.window.Size.Y);
        Assert.Equal(175, app.State.tabBarWidth);
        app.inputController.Mouse.MouseUp(MouseAt(1058, 658), MouseButton.Left);
        Assert.Equal(NativeWindowChrome.ResizeEdge.None, app.State.windowResize);

        app.inputController.Mouse.MouseDown(MouseAt(1058, 658), MouseButton.Left);
        var released = MouseAt(1100, 700);
        ((MouseStub)(object)released).LeftPressed = false;
        app.inputController.Mouse.MouseMove(released, new Vector2(1100, 700));
        Assert.Equal(NativeWindowChrome.ResizeEdge.None, app.State.windowResize);
        Assert.Equal(1060, app.window.Size.X);
        Assert.Equal(660, app.window.Size.Y);
    }

    [Fact]
    public void WindowResizeKeepsOppositeEdgesAnchoredAndEnforcesMinimumSize()
    {
        var bounds = (100, 200, 1000, 620);
        Assert.Equal((80, 170, 1020, 650), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.TopLeft, -20, -30));
        Assert.Equal((100, 170, 1020, 650), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.TopRight, 20, -30));
        Assert.Equal((80, 200, 1020, 650), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.BottomLeft, -20, 30));
        Assert.Equal((100, 200, 1020, 650), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.BottomRight, 20, 30));
        Assert.Equal((80, 200, 1020, 620), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.Left, -20, 30));
        Assert.Equal((100, 200, 1020, 620), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.Right, 20, -30));
        Assert.Equal((100, 170, 1000, 650), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.Top, 20, -30));
        Assert.Equal((100, 200, 1000, 650), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.Bottom, -20, 30));
        Assert.Equal((700, 520, 400, 300), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.TopLeft, 2000, 2000));
        Assert.Equal((100, 200, 400, 300), TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.BottomRight, -2000, -2000));
        Assert.Equal(bounds, TerminalMouseController.WindowResizeBounds(bounds, NativeWindowChrome.ResizeEdge.None, 20, 30));
    }

    [Fact]
    public void WindowResizeCursorsAreDirectionalAndDoNotReplaceSidebarOrTitleCursors()
    {
        using var app = MouseApplication();
        app.State.sidebarDivider = new SKRect(172, TerminalChrome.TitleHeight, 178, 620);
        var mouse = MouseAt(0, 0);
        var cursor = DispatchProxy.Create<ICursor, CursorStub>();
        ((MouseStub)(object)mouse).Cursor = cursor;
        var assertCursor = (int x, int y, StandardCursor expected) =>
        {
            ((MouseStub)(object)mouse).Position = new Vector2(x, y);
            app.inputController.Mouse.MouseMove(mouse, mouse.Position);
            Assert.Equal(expected, cursor.StandardCursor);
        };
        assertCursor(2, 2, StandardCursor.NwseResize);
        assertCursor(500, 2, StandardCursor.VResize);
        assertCursor(998, 2, StandardCursor.NeswResize);
        assertCursor(2, 300, StandardCursor.HResize);
        assertCursor(998, 300, StandardCursor.HResize);
        assertCursor(2, 618, StandardCursor.NeswResize);
        assertCursor(500, 618, StandardCursor.VResize);
        assertCursor(998, 618, StandardCursor.NwseResize);
        assertCursor(175, 60, StandardCursor.HResize);
        assertCursor(500, 15, StandardCursor.Default);
        assertCursor(500, 300, StandardCursor.Default);
    }

    [Fact]
    public void TerminalTextUsesIBeamWithoutChangingChromeOrOverlayCursors()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var mouse = MouseAt(0, 0);
        var cursor = DispatchProxy.Create<ICursor, CursorStub>();
        ((MouseStub)(object)mouse).Cursor = cursor;
        void Move(SKPoint point, StandardCursor expected)
        {
            ((MouseStub)(object)mouse).Position = new Vector2(point.X, point.Y);
            app.inputController.Mouse.MouseMove(mouse, mouse.Position);
            Assert.Equal(expected, cursor.StandardCursor);
        }

        var pane = app.State.paneRects.Single().Rect;
        Move(new SKPoint(pane.MidX, pane.MidY), StandardCursor.IBeam);
        Move(new SKPoint(500, 15), StandardCursor.Default);
        Move(new SKPoint(pane.MidX, pane.MidY), StandardCursor.IBeam);

        app.State.searchVisible = true;
        app.ui.Render(canvas, bounds);
        Move(new SKPoint(app.State.inputHit.MidX, app.State.inputHit.MidY), StandardCursor.IBeam);
        Move(new SKPoint(app.State.closeHit.MidX, app.State.closeHit.MidY), StandardCursor.Default);
        Move(new SKPoint(pane.MidX, pane.MidY), StandardCursor.IBeam);

        app.State.menu = "pane";
        app.State.menuAnchor = new SKPoint(400, 200);
        app.ui.Render(canvas, bounds);
        Move(new SKPoint(app.State.menuRect.MidX, app.State.menuRect.MidY), StandardCursor.Default);
        app.State.menu = null;
        app.State.searchVisible = false;
        app.State.overlay = TerminalIds.About;
        app.ui.Render(canvas, bounds);
        Move(new SKPoint(pane.MidX, pane.MidY), StandardCursor.Default);
        app.State.overlay = null;
        app.State.settingsVisible = true;
        app.ui.Render(canvas, bounds);
        Move(new SKPoint(pane.MidX, pane.MidY), StandardCursor.Default);

        app.State.settingsVisible = false;
        app.layout.Split(tab, true, shell: "kaze-missing-shell");
        app.ui.Render(canvas, bounds);
        var divider = app.State.dividerRects.Single().Rect;
        Move(new SKPoint(divider.MidX, divider.MidY), StandardCursor.HResize);
        Move(new SKPoint(app.State.paneRects[0].Rect.MidX, divider.MidY), StandardCursor.IBeam);
        app.layout.ClosePane(tab, tab.Active!);
        app.layout.Split(tab, false, shell: "kaze-missing-shell");
        app.ui.Render(canvas, bounds);
        divider = app.State.dividerRects.Single().Rect;
        Move(new SKPoint(divider.MidX, divider.MidY), StandardCursor.VResize);
    }

    private static Application MouseApplication(string? config = null)
    {
        var app = HeadlessWindow.Application(new LaunchOptions { Restore = false, Config = config }, configuration: new TerminalConfiguration());
        app.services.RefreshSshProfiles(Path.Combine(Path.GetTempPath(), $"kaze-missing-ssh-{Guid.NewGuid():N}"), "ssh");
        return app;
    }

    private static SKRect MouseRect(float x, float y) => new(x, y, x + 10, y + 10);

    private static bool HasMenuColor(SKBitmap bitmap, SKRect rect, SKColor color)
    {
        for (var y = (int)rect.Top; y < (int)rect.Bottom; y++)
            for (var x = (int)rect.Left; x < (int)rect.Right; x++)
                if (bitmap.GetPixel(x, y) == color) return true;
        return false;
    }

    internal static IMouse MouseAt(float x, float y)
    {
        var mouse = DispatchProxy.Create<IMouse, MouseStub>();
        ((MouseStub)(object)mouse).Position = new Vector2(x, y);
        return mouse;
    }

    public class MouseStub : DispatchProxy
    {
        public Vector2 Position { get; set; }
        public bool LeftPressed { get; set; } = true;
        public HashSet<MouseButton> Pressed { get; } = [];
        public ICursor? Cursor { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
        {
            "get_Position" => this.Position,
            "get_Cursor" => this.Cursor,
            "IsButtonPressed" => args?[0] is MouseButton button && (button == MouseButton.Left ? this.LeftPressed : this.Pressed.Contains(button)),
            _ => throw new NotSupportedException(targetMethod?.Name)
        };
    }

    public class CursorStub : DispatchProxy
    {
        public CursorType Type { get; set; } = CursorType.Standard;
        public StandardCursor StandardCursor { get; set; } = StandardCursor.Default;
        public CursorMode CursorMode { get; set; } = CursorMode.Normal;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case "IsSupported": return true;
                case "get_Type": return this.Type;
                case "set_Type": this.Type = (CursorType)args![0]!; return null;
                case "get_StandardCursor": return this.StandardCursor;
                case "set_StandardCursor": this.StandardCursor = (StandardCursor)args![0]!; return null;
                case "get_CursorMode": return this.CursorMode;
                case "set_CursorMode": this.CursorMode = (CursorMode)args![0]!; return null;
                default: throw new NotSupportedException(targetMethod?.Name);
            }
        }
    }
}
