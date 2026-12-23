namespace Kaze.Terminal.Tests;

using System.Numerics;
using System.Reflection;
using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DraggingAdditionalTabsOntoGroupHeaderKeepsThemInTheSameGroup(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second");
        var third = app.layout.Add(shell: "kaze-missing-shell", title: "Third");
        var fourth = app.layout.Add(shell: "kaze-missing-shell", title: "Fourth");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        foreach (var tab in new[] { fourth, second, third })
        {
            app.ui.Render(canvas, bounds);
            var source = app.State.tabRects.Single(value => value.Tab == tab).Rect;
            var header = app.State.tabGroupRects.First(value => value.Group == "Work").Rect;
            var point = new SKPoint(header.MidX, header.MidY);
            app.inputController.Mouse.MouseDown(MouseAt(source.MidX, source.MidY), MouseButton.Left);
            app.inputController.Mouse.MouseMove(MouseAt(point.X, point.Y), new Vector2(point.X, point.Y));
            Assert.Equal(TerminalTabDropKind.Group, app.manager.Drag?.Drop.Kind);
            app.inputController.Mouse.MouseUp(MouseAt(point.X, point.Y), MouseButton.Left);
            Assert.Equal("Work", tab.Group);
            Assert.Equal("Work", first.Group);
            Assert.Same(tab, app.layout.Active);
        }
        Assert.Equal(["Work"], app.layout.Groups);
        Assert.Equal([first, fourth, second, third], app.layout.Tabs);
        app.ui.Render(canvas, bounds);
        if (vertical)
        {
            var member = app.State.tabRects.Single(value => value.Tab == fourth).Rect;
            Assert.NotEqual(app.State.Palette.Chrome, bitmap.GetPixel((int)member.Left + 1, (int)member.MidY));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GroupHeadersOfferRenameAndDissolveWithoutClosingTabs(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second", group: "Work");
        var other = app.layout.Add(shell: "kaze-missing-shell", title: "Other", group: "Other");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var header = app.State.tabGroupRects.First(value => value.Group == "Work").Rect;
        var point = new SKPoint(header.MidX, header.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(point.X, point.Y), MouseButton.Right);
        app.ui.Render(canvas, bounds);
        Assert.Equal("group", app.State.menu);
        Assert.Equal([TerminalIds.RenameGroup, TerminalIds.DissolveGroup], app.State.menuRects.Select(value => value.Label));
        var rename = app.State.menuRects.Single(value => value.Label == TerminalIds.RenameGroup).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(rename.MidX, rename.MidY), MouseButton.Left);
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalIds.RenameGroup, app.State.overlay);
        Assert.Equal("Work", app.State.settingValue);
        app.State.settingValue = "Build";
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.Enter, 0);
        Assert.Null(app.State.overlay);
        Assert.Equal("Build", first.Group);
        Assert.Equal("Build", second.Group);
        Assert.Equal("Other", other.Group);
        Assert.False(app.State.settingsDirty);

        app.ui.Render(canvas, bounds);
        header = app.State.tabGroupRects.First(value => value.Group == "Build").Rect;
        point = new SKPoint(header.MidX, header.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(point.X, point.Y), MouseButton.Right);
        app.ui.Render(canvas, bounds);
        var dissolve = app.State.menuRects.Single(value => value.Label == TerminalIds.DissolveGroup).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(dissolve.MidX, dissolve.MidY), MouseButton.Left);
        Assert.Null(first.Group);
        Assert.Null(second.Group);
        Assert.Equal("Other", other.Group);
        Assert.Equal([first, second, other], app.layout.Tabs);
        Assert.Same(other, app.layout.Active);
    }

    [Fact]
    public void SetGroupDropdownOnlyOffersExistingGroupsAndNoGroup()
    {
        using var app = MouseApplication();
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second", group: "Work");
        var third = app.layout.Add(shell: "kaze-missing-shell", title: "Third", group: "Other");
        var tab = app.layout.Add(shell: "kaze-missing-shell", title: "Ungrouped");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var rect = app.State.tabRects.Single(value => value.Tab == tab).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(rect.MidX, rect.MidY), MouseButton.Right);
        app.ui.Render(canvas, bounds);
        Assert.Equal("tab", app.State.menu);
        Assert.DoesNotContain(app.State.menuRects, value => value.Label == TerminalIds.RenameGroup);
        var set = app.State.menuRects.Single(value => value.Label == TerminalIds.SetGroup).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(set.MidX, set.MidY), MouseButton.Left);
        app.ui.Render(canvas, bounds);
        Assert.Equal("groups", app.State.menu);
        Assert.Null(app.State.overlay);
        Assert.Null(app.State.settingField);
        Assert.Equal([TerminalIds.NoGroup, TerminalIds.GroupPrefix + "Work", TerminalIds.GroupPrefix + "Other"], app.State.menuRects.Select(value => value.Label));
        Assert.Equal("Work", TerminalStrings.Label(TerminalIds.GroupPrefix + "Work"));
        var work = app.State.menuRects.Single(value => value.Label == TerminalIds.GroupPrefix + "Work").Rect;
        app.inputController.Mouse.MouseDown(MouseAt(work.MidX, work.MidY), MouseButton.Left);
        Assert.Null(app.State.menu);
        Assert.Equal("Work", tab.Group);
        Assert.Equal([first, second, tab, third], app.layout.Tabs);
        Assert.Equal("Other", third.Group);
        Assert.False(app.layout.SetTabGroup(tab, "Missing"));
        Assert.Equal("Work", tab.Group);

        app.ui.Render(canvas, bounds);
        rect = app.State.tabRects.Single(value => value.Tab == tab).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(rect.MidX, rect.MidY), MouseButton.Right);
        app.ui.Render(canvas, bounds);
        Assert.Contains(app.State.menuRects, value => value.Label == TerminalIds.RenameGroup);
        Assert.Contains(app.State.menuRects, value => value.Label == TerminalIds.DissolveGroup);
        set = app.State.menuRects.Single(value => value.Label == TerminalIds.SetGroup).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(set.MidX, set.MidY), MouseButton.Left);
        app.ui.Render(canvas, bounds);
        var none = app.State.menuRects.Single(value => value.Label == TerminalIds.NoGroup).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(none.MidX, none.MidY), MouseButton.Left);
        Assert.Null(tab.Group);
        Assert.Equal("Work", first.Group);
        Assert.Equal("Work", second.Group);
    }

    [Fact]
    public void GroupRenameRejectsEmptyAndDuplicateNamesAndUngroupPreservesRemainingTabs()
    {
        using var layout = new TerminalLayout();
        var first = layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var middle = layout.Add(shell: "kaze-missing-shell", title: "Middle", group: "Work");
        var last = layout.Add(shell: "kaze-missing-shell", title: "Last", group: "Work");
        var other = layout.Add(shell: "kaze-missing-shell", title: "Other", group: "Other");
        Assert.False(layout.RenameGroup("Work", ""));
        Assert.False(layout.RenameGroup("Work", "other"));
        Assert.True(layout.RenameGroup("Work", "work"));
        Assert.Equal("work", first.Group);
        Assert.Equal("work", last.Group);
        Assert.True(layout.SetTabGroup(middle, null));
        Assert.Equal([first, last, middle, other], layout.Tabs);
        Assert.Same(other, layout.Active);
        Assert.True(layout.SetTabGroup(middle, "WORK"));
        Assert.Equal([first, last, middle, other], layout.Tabs);
        Assert.Equal("work", middle.Group);
        layout.DissolveGroup("WORK");
        Assert.Equal(["Other"], layout.Groups);
        Assert.Equal([first, last, middle, other], layout.Tabs);
    }

    [Fact]
    public void GroupRenameOverlayKeepsInvalidInputAndEscapeCancels()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var other = app.layout.Add(shell: "kaze-missing-shell", title: "Other", group: "Other");
        app.ui.Overlay.RenameGroup("Work");
        app.State.settingValue = " ";
        Assert.False(app.ui.Settings.ApplySetting());
        Assert.Equal(TerminalStrings.InvalidGroupName, app.State.error);
        app.State.settingValue = "OTHER";
        Assert.False(app.ui.Settings.ApplySetting());
        Assert.Equal("Work", tab.Group);
        Assert.Equal("Other", other.Group);
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.Escape, 0);
        Assert.Null(app.State.overlay);
        Assert.Null(app.State.contextGroup);
        Assert.Null(app.State.error);
        Assert.Equal("Work", tab.Group);
    }

    [Fact]
    public void GroupRenameInputEditsSelectionsAndUsesTheClipboardWithoutChangingTheGroupUntilApplied()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var keyboard = KeyboardAt();
        var controller = app.inputController.Keyboard;
        app.ui.Overlay.RenameGroup("Work");
        var input = Assert.IsType<TerminalTextInput>(app.ui.Overlay.Input());
        Assert.True(input.HasSelection);
        Assert.Equal((0, 4), (input.SelectionStart, input.SelectionEnd));
        controller.KeyChar(keyboard, 'B');
        controller.KeyChar(keyboard, 'u');
        controller.KeyChar(keyboard, 'i');
        controller.KeyChar(keyboard, 'l');
        controller.KeyChar(keyboard, 'd');
        Assert.Equal("Build", app.State.settingValue);
        controller.KeyDown(keyboard, Key.Home, 0);
        controller.KeyDown(keyboard, Key.Right, 0);
        controller.KeyChar(keyboard, 'X');
        Assert.Equal("BXuild", app.State.settingValue);
        controller.KeyDown(keyboard, Key.Backspace, 0);
        controller.KeyDown(keyboard, Key.Delete, 0);
        Assert.Equal("Bild", app.State.settingValue);
        controller.KeyDown(keyboard, Key.End, 0);
        Press(keyboard, Key.ShiftLeft);
        controller.KeyDown(keyboard, Key.Left, 0);
        Release(keyboard, Key.ShiftLeft);
        Assert.Equal((3, 4), (input.SelectionStart, input.SelectionEnd));
        Press(keyboard, Key.ControlLeft);
        controller.KeyDown(keyboard, Key.C, 0);
        Assert.Equal("d", keyboard.ClipboardText);
        controller.KeyDown(keyboard, Key.X, 0);
        Assert.Equal("Bil", app.State.settingValue);
        keyboard.ClipboardText = "d";
        controller.KeyDown(keyboard, Key.V, 0);
        controller.KeyDown(keyboard, Key.A, 0);
        keyboard.ClipboardText = "Build";
        controller.KeyDown(keyboard, Key.V, 0);
        Release(keyboard, Key.ControlLeft);
        Assert.Equal("Build", app.State.settingValue);
        Assert.Equal("Work", tab.Group);
        controller.KeyDown(keyboard, Key.Enter, 0);
        Assert.Null(app.State.overlay);
        Assert.Null(app.State.overlayText);
        Assert.Equal("Build", tab.Group);
    }

    [Fact]
    public void GroupRenameInputShowsHoverAndIBeamAndSupportsMouseSelection()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Overlay.RenameGroup("Work");
        var input = Assert.IsType<TerminalTextInput>(app.ui.Overlay.Input());
        app.ui.Render(canvas, bounds);
        var field = app.State.overlayRects.Single(value => value.Label == TerminalIds.Input).Rect;
        var palette = app.State.Palette;
        Assert.Equal(palette.Background, bitmap.GetPixel((int)field.Right - 8, (int)field.MidY));
        var mouse = MouseAt(field.MidX, field.MidY);
        var cursor = DispatchProxy.Create<ICursor, CursorStub>();
        ((MouseStub)(object)mouse).Cursor = cursor;
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        app.ui.Render(canvas, bounds);
        Assert.Equal(StandardCursor.IBeam, cursor.StandardCursor);
        Assert.Equal(palette.Hover, bitmap.GetPixel((int)field.Right - 8, (int)field.MidY));
        var start = new Vector2(field.Left + 7, field.MidY);
        ((MouseStub)(object)mouse).Position = start;
        app.inputController.Mouse.MouseDown(mouse, MouseButton.Left);
        app.inputController.Mouse.MouseMove(mouse, start);
        app.ui.Render(canvas, bounds);
        Assert.Equal(palette.Active, bitmap.GetPixel((int)field.Right - 8, (int)field.MidY));
        Assert.Equal(0, input.Caret);
        Assert.True(app.State.overlayInputDragging);
        var end = new Vector2(field.Left + 8 + app.State.font.MeasureText("Wo"), field.MidY);
        ((MouseStub)(object)mouse).Position = end;
        app.inputController.Mouse.MouseMove(mouse, end);
        Assert.Equal((0, 2), (input.SelectionStart, input.SelectionEnd));
        app.inputController.Mouse.MouseUp(mouse, MouseButton.Left);
        Assert.False(app.State.overlayInputDragging);
        app.inputController.Keyboard.KeyChar(KeyboardAt(), 'T');
        Assert.Equal("Trk", app.State.settingValue);
        Assert.Equal("Work", tab.Group);
        app.inputController.Mouse.MouseDoubleClick(mouse, MouseButton.Left, start);
        Assert.Equal((0, 3), (input.SelectionStart, input.SelectionEnd));
        ((MouseStub)(object)mouse).Position = new Vector2(100, 100);
        app.inputController.Mouse.MouseMove(mouse, mouse.Position);
        Assert.Equal(StandardCursor.Default, cursor.StandardCursor);
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.Escape, 0);
        Assert.Equal("Work", tab.Group);
        Assert.Null(app.State.overlayText);
    }

    [Fact]
    public void OverlayInputIsSharedByTabRenameAndGroupRenameButtons()
    {
        using var app = MouseApplication();
        var tab = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Overlay.RenameTab(tab);
        var input = Assert.IsType<TerminalTextInput>(app.ui.Overlay.Input());
        Assert.True(input.HasSelection);
        app.ui.Render(canvas, bounds);
        var cancel = app.State.overlayRects.Single(value => value.Label == TerminalIds.Cancel).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(cancel.MidX, cancel.MidY), MouseButton.Left);
        Assert.Null(app.State.overlayText);
        Assert.Equal("First", tab.Title);
        app.ui.Overlay.RenameGroup("Work");
        app.ui.Render(canvas, bounds);
        var field = app.State.overlayRects.Single(value => value.Label == TerminalIds.Input).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(field.Right - 8, field.MidY), MouseButton.Left);
        app.inputController.Keyboard.KeyChar(KeyboardAt(), 's');
        var apply = app.State.overlayRects.Single(value => value.Label == TerminalIds.Apply).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(apply.MidX, apply.MidY), MouseButton.Left);
        Assert.Equal("Works", tab.Group);
        Assert.Null(app.State.overlayText);
    }

    [Fact]
    public void GroupRenameInputScrollsLongNamesToTheCaretAndKeepsItsSelectionVisible()
    {
        using var app = MouseApplication();
        var name = new string('W', 120);
        app.layout.Add(shell: "kaze-missing-shell", title: "First", group: name);
        app.ui.Overlay.RenameGroup(name);
        var input = Assert.IsType<TerminalTextInput>(app.ui.Overlay.Input());
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var field = app.State.overlayRects.Single(value => value.Label == TerminalIds.Input).Rect;
        var (start, visible) = input.Visible(value => app.State.font.MeasureText(value), field.Width - 14);
        Assert.True(start > 0);
        Assert.True(visible.Length < name.Length);
        Assert.Equal(name.Length, start + visible.Length);
        input.Home();
        app.ui.Render(canvas, bounds);
        (start, visible) = input.Visible(value => app.State.font.MeasureText(value), field.Width - 14);
        Assert.Equal(0, start);
        Assert.True(visible.Length < name.Length);
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.End, 0);
        app.inputController.Keyboard.KeyChar(KeyboardAt(), 'X');
        Assert.Equal(name + "X", app.State.settingValue);
        (start, visible) = input.Visible(value => app.State.font.MeasureText(value), field.Width - 14);
        Assert.True(start > 0);
        Assert.EndsWith("X", visible);
    }
}
