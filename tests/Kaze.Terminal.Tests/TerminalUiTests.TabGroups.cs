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
    public void DraggingThirdAndFourthTabsOntoExistingGroupKeepsAllMembersTogether(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second");
        var third = app.layout.Add(shell: "kaze-missing-shell", title: "Third");
        var fourth = app.layout.Add(shell: "kaze-missing-shell", title: "Fourth");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);

        // Create a 2-tab group by dragging second onto first.
        app.ui.Render(canvas, bounds);
        var firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        var secondRect = app.State.tabRects.Single(value => value.Tab == second).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(secondRect.MidX, secondRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(firstRect.MidX, firstRect.MidY), new Vector2(firstRect.MidX, firstRect.MidY));
        Assert.Equal(TerminalTabDropKind.Group, app.manager.Drag?.Drop.Kind);
        app.inputController.Mouse.MouseUp(MouseAt(firstRect.MidX, firstRect.MidY), MouseButton.Left);
        Assert.Equal("Group 1", first.Group);
        Assert.Equal("Group 1", second.Group);

        // Add third tab by dragging onto the second grouped tab's center.
        app.ui.Render(canvas, bounds);
        secondRect = app.State.tabRects.Single(value => value.Tab == second).Rect;
        var thirdRect = app.State.tabRects.Single(value => value.Tab == third).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(thirdRect.MidX, thirdRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(secondRect.MidX, secondRect.MidY), new Vector2(secondRect.MidX, secondRect.MidY));
        Assert.Equal(TerminalTabDropKind.Group, app.manager.Drag?.Drop.Kind);
        app.inputController.Mouse.MouseUp(MouseAt(secondRect.MidX, secondRect.MidY), MouseButton.Left);
        Assert.Equal("Group 1", third.Group);

        // Add fourth tab by dragging into the gap between two grouped tabs.
        app.ui.Render(canvas, bounds);
        firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        secondRect = app.State.tabRects.Single(value => value.Tab == second).Rect;
        var fourthRect = app.State.tabRects.Single(value => value.Tab == fourth).Rect;
        var gap = vertical
            ? new SKPoint(firstRect.MidX, (firstRect.Bottom + secondRect.Top) / 2)
            : new SKPoint((firstRect.Right + secondRect.Left) / 2, firstRect.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(fourthRect.MidX, fourthRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(gap.X, gap.Y), new Vector2(gap.X, gap.Y));
        Assert.Equal(TerminalTabDropKind.Group, app.manager.Drag?.Drop.Kind);
        app.inputController.Mouse.MouseUp(MouseAt(gap.X, gap.Y), MouseButton.Left);

        Assert.Equal(["Group 1"], app.layout.Groups);
        Assert.Equal(4, app.layout.Tabs.Count(value => value.Group == "Group 1"));
        Assert.Equal([first, fourth, second, third], app.layout.Tabs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddingAndDuplicatingGroupedTabsKeepsGroupContiguousWithMoreThanTwoMembers(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second", group: "Work");
        var ungrouped = app.layout.Add(shell: "kaze-missing-shell", title: "Loose");
        var third = app.layout.Add(shell: "kaze-missing-shell", title: "Third", group: "Work");
        Assert.Equal([first, second, third, ungrouped], app.layout.Tabs);
        Assert.Equal(["Work"], app.layout.Groups);

        // Duplicate a grouped tab via context menu: the duplicate joins the contiguous group.
        app.State.contextTab = second;
        app.ui.Menu.ExecuteMenu(TerminalIds.DuplicateTab);
        var duplicate = app.layout.Active!;
        Assert.Equal("Work", duplicate.Group);
        Assert.Equal([first, second, third, duplicate, ungrouped], app.layout.Tabs);
        Assert.Equal(4, app.layout.Tabs.Count(value => value.Group == "Work"));

        // Verify distinct group header pill does not overlap the first tab rect and has accessible contrast.
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var header = Assert.Single(app.State.tabGroupRects, value => value.Group == "Work").Rect;
        var firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        Assert.False(header.IntersectsWith(firstRect));
        var groupColor = TerminalChromeComponent.GroupColor("Work", app.State.Palette);
        Assert.True(TerminalChrome.Contrast(TerminalChrome.GroupLabelForeground(groupColor), groupColor) >= 4.5);
        Assert.Equal(groupColor, bitmap.GetPixel((int)header.Left + 2, (int)header.MidY));
        if (vertical)
        {
            // Every member tab sits to the right of the continuous group rail.
            foreach (var member in new[] { first, second, third, duplicate })
            {
                var rect = app.State.tabRects.Single(value => value.Tab == member).Rect;
                Assert.True(rect.Left > 12);
                Assert.Equal(groupColor, bitmap.GetPixel(10, (int)rect.MidY));
            }
            // Clicking the group header activates a group member without dragging the window.
            app.layout.Activate(app.layout.Tabs.ToList().IndexOf(ungrouped));
            app.inputController.Mouse.MouseDown(MouseAt(header.MidX, header.MidY), MouseButton.Left);
            Assert.Same(first, app.layout.Active);
            Assert.False(app.State.windowDragging);
        }
        else
        {
            // Horizontal group container tint spans from the pill through the last group member.
            var lastRect = app.State.tabRects.Single(value => value.Tab == duplicate).Rect;
            Assert.True(header.Right < firstRect.Left);
            Assert.True(lastRect.Right < app.State.tabRects.Single(value => value.Tab == ungrouped).Rect.Left);
        }
    }

    [Fact]
    public void MovingGroupedTabToAnotherGroupKeepsBothGroupsContiguous()
    {
        using var layout = new TerminalLayout();
        var a1 = layout.Add(shell: "kaze-missing-shell", title: "A1", group: "A");
        var a2 = layout.Add(shell: "kaze-missing-shell", title: "A2", group: "A");
        var a3 = layout.Add(shell: "kaze-missing-shell", title: "A3", group: "A");
        var b1 = layout.Add(shell: "kaze-missing-shell", title: "B1", group: "B");
        var b2 = layout.Add(shell: "kaze-missing-shell", title: "B2", group: "B");
        layout.PlaceTab(a2, b1, TerminalTabPlacement.Group, true);
        Assert.Equal("B", a2.Group);
        Assert.Equal([a1, a3, b1, a2, b2], layout.Tabs);
        layout.PlaceTab(a1, b2, TerminalTabPlacement.Group, true);
        Assert.Equal([a3, b1, a2, b2, a1], layout.Tabs);
        Assert.Equal(4, layout.Tabs.Count(value => value.Group == "B"));
    }

    [Fact]
    public void DraggingUngroupedTabOntoGroupedTabCenterKeepsOriginalGroupIntact()
    {
        using var layout = new TerminalLayout();
        var g1 = layout.Add(shell: "kaze-missing-shell", title: "G1", group: "Work");
        var g2 = layout.Add(shell: "kaze-missing-shell", title: "G2", group: "Work");
        var u1 = layout.Add(shell: "kaze-missing-shell", title: "U1");
        var u2 = layout.Add(shell: "kaze-missing-shell", title: "U2");

        // Adjacent ungrouped tab u1 dropped onto g2 joins Work.
        layout.PlaceTab(u1, g2, TerminalTabPlacement.Group, true);
        Assert.Equal("Work", u1.Group);
        Assert.Equal([g1, g2, u1, u2], layout.Tabs);

        // Next ungrouped tab u2 dropped onto g1 joins Work.
        layout.PlaceTab(u2, g1, TerminalTabPlacement.Group, true);
        Assert.Equal("Work", u2.Group);
        Assert.Equal([g1, u2, g2, u1], layout.Tabs);
        Assert.Equal(4, layout.Tabs.Count(value => value.Group == "Work"));

        // Dragging a grouped tab onto an ungrouped tab absorbs the ungrouped tab without dropping members.
        var u3 = layout.Add(shell: "kaze-missing-shell", title: "U3");
        layout.PlaceTab(u1, u3, TerminalTabPlacement.Group, true);
        Assert.Equal("Work", u3.Group);
        Assert.Equal(5, layout.Tabs.Count(value => value.Group == "Work"));

        // Dragging an already-grouped tab onto another member of the same group does not lose members.
        layout.PlaceTab(g1, u1, TerminalTabPlacement.Group, true);
        Assert.Equal(5, layout.Tabs.Count(value => value.Group == "Work"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DraggingTabOntoGroupContainerPaddingJoinsGroup(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second", group: "Work");
        var third = app.layout.Add(shell: "kaze-missing-shell", title: "Third");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var header = app.State.tabGroupRects.Single(value => value.Group == "Work").Rect;
        var firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        var secondRect = app.State.tabRects.Single(value => value.Tab == second).Rect;
        var thirdRect = app.State.tabRects.Single(value => value.Tab == third).Rect;
        var targetPoint = vertical
            ? new SKPoint(10, secondRect.MidY)
            : new SKPoint((header.Right + firstRect.Left) / 2, firstRect.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(thirdRect.MidX, thirdRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(targetPoint.X, targetPoint.Y), new Vector2(targetPoint.X, targetPoint.Y));
        Assert.Equal(TerminalTabDropKind.Group, app.manager.Drag?.Drop.Kind);
        app.inputController.Mouse.MouseUp(MouseAt(targetPoint.X, targetPoint.Y), MouseButton.Left);
        Assert.Equal("Work", third.Group);
        Assert.Equal(vertical ? [first, second, third] : [third, first, second], app.layout.Tabs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DraggingTabDistinguishesBeforeGroupAndFirstPositionInsideGroup(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second", group: "Work");
        var third = app.layout.Add(shell: "kaze-missing-shell", title: "Third");
        var fourth = app.layout.Add(shell: "kaze-missing-shell", title: "Fourth");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);

        // 1. Dragging onto the leading edge of the group header places the tab BEFORE the group (ungrouped).
        var header = app.State.tabGroupRects.Single(value => value.Group == "Work").Rect;
        var thirdRect = app.State.tabRects.Single(value => value.Tab == third).Rect;
        var beforeGroupPoint = vertical
            ? new SKPoint(header.MidX, header.Top + 1)
            : new SKPoint(header.Left + 1, header.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(thirdRect.MidX, thirdRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(beforeGroupPoint.X, beforeGroupPoint.Y), new Vector2(beforeGroupPoint.X, beforeGroupPoint.Y));
        Assert.Equal(TerminalTabDropKind.Before, app.manager.Drag?.Drop.Kind);
        Assert.Same(first, app.manager.Drag?.Drop.Tab);
        app.inputController.Mouse.MouseUp(MouseAt(beforeGroupPoint.X, beforeGroupPoint.Y), MouseButton.Left);
        Assert.Null(third.Group);
        Assert.Equal([third, first, second, fourth], app.layout.Tabs);

        // 2. Dragging onto the leading edge of the first member tab inserts as the FIRST tab INSIDE the group.
        app.ui.Render(canvas, bounds);
        var firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        var fourthRect = app.State.tabRects.Single(value => value.Tab == fourth).Rect;
        var firstInGroupPoint = vertical
            ? new SKPoint(firstRect.MidX, firstRect.Top + 2)
            : new SKPoint(firstRect.Left + 2, firstRect.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(fourthRect.MidX, fourthRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(firstInGroupPoint.X, firstInGroupPoint.Y), new Vector2(firstInGroupPoint.X, firstInGroupPoint.Y));
        Assert.Equal(TerminalTabDropKind.Group, app.manager.Drag?.Drop.Kind);
        Assert.Same(first, app.manager.Drag?.Drop.Tab);
        Assert.False(app.manager.Drag?.Drop.After);
        app.inputController.Mouse.MouseUp(MouseAt(firstInGroupPoint.X, firstInGroupPoint.Y), MouseButton.Left);
        Assert.Equal("Work", fourth.Group);
        Assert.Equal([third, fourth, first, second], app.layout.Tabs);

        // 3. Dragging an existing group member onto the leading edge of the group header moves it BEFORE the group (ungrouped).
        app.ui.Render(canvas, bounds);
        header = app.State.tabGroupRects.Single(value => value.Group == "Work").Rect;
        var secondRect = app.State.tabRects.Single(value => value.Tab == second).Rect;
        var beforeGroupAgain = vertical
            ? new SKPoint(header.MidX, header.Top + 1)
            : new SKPoint(header.Left + 1, header.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(secondRect.MidX, secondRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(beforeGroupAgain.X, beforeGroupAgain.Y), new Vector2(beforeGroupAgain.X, beforeGroupAgain.Y));
        Assert.Equal(TerminalTabDropKind.Before, app.manager.Drag?.Drop.Kind);
        Assert.True(app.manager.Drag?.Drop.Ungroup);
        app.inputController.Mouse.MouseUp(MouseAt(beforeGroupAgain.X, beforeGroupAgain.Y), MouseButton.Left);
        Assert.Null(second.Group);
        Assert.Equal([third, second, fourth, first], app.layout.Tabs);

        // 4. Dragging a group member onto the leading edge of the first member tab reorders it to FIRST INSIDE the group.
        app.ui.Render(canvas, bounds);
        firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        fourthRect = app.State.tabRects.Single(value => value.Tab == fourth).Rect;
        var reorderFirstPoint = vertical
            ? new SKPoint(fourthRect.MidX, fourthRect.Top + 2)
            : new SKPoint(fourthRect.Left + 2, fourthRect.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(firstRect.MidX, firstRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(reorderFirstPoint.X, reorderFirstPoint.Y), new Vector2(reorderFirstPoint.X, reorderFirstPoint.Y));
        Assert.Equal(TerminalTabDropKind.Before, app.manager.Drag?.Drop.Kind);
        Assert.False(app.manager.Drag?.Drop.Ungroup);
        app.inputController.Mouse.MouseUp(MouseAt(reorderFirstPoint.X, reorderFirstPoint.Y), MouseButton.Left);
        Assert.Equal("Work", first.Group);
        Assert.Equal([third, second, first, fourth], app.layout.Tabs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DraggingThirdTabBetweenGroupMembersJoinsGroupAtInnerEdges(bool vertical)
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = vertical;
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second", group: "Work");
        var third = app.layout.Add(shell: "kaze-missing-shell", title: "Third");
        var fourth = app.layout.Add(shell: "kaze-missing-shell", title: "Fourth");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);

        var firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        var thirdRect = app.State.tabRects.Single(value => value.Tab == third).Rect;
        var firstInnerEdge = vertical
            ? new SKPoint(firstRect.MidX, firstRect.Bottom - 2)
            : new SKPoint(firstRect.Right - 2, firstRect.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(thirdRect.MidX, thirdRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(firstInnerEdge.X, firstInnerEdge.Y), new Vector2(firstInnerEdge.X, firstInnerEdge.Y));
        Assert.Equal(TerminalTabDropKind.Group, app.manager.Drag?.Drop.Kind);
        app.inputController.Mouse.MouseUp(MouseAt(firstInnerEdge.X, firstInnerEdge.Y), MouseButton.Left);
        Assert.Equal("Work", third.Group);
        Assert.Equal([first, third, second, fourth], app.layout.Tabs);

        app.ui.Render(canvas, bounds);
        var secondRect = app.State.tabRects.Single(value => value.Tab == second).Rect;
        var fourthRect = app.State.tabRects.Single(value => value.Tab == fourth).Rect;
        var secondInnerEdge = vertical
            ? new SKPoint(secondRect.MidX, secondRect.Top + 2)
            : new SKPoint(secondRect.Left + 2, secondRect.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(fourthRect.MidX, fourthRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(secondInnerEdge.X, secondInnerEdge.Y), new Vector2(secondInnerEdge.X, secondInnerEdge.Y));
        Assert.Equal(TerminalTabDropKind.Group, app.manager.Drag?.Drop.Kind);
        app.inputController.Mouse.MouseUp(MouseAt(secondInnerEdge.X, secondInnerEdge.Y), MouseButton.Left);
        Assert.Equal("Work", fourth.Group);
        Assert.Equal([first, third, second, fourth], app.layout.Tabs);
    }

    [Fact]
    public void DraggingThirdTabOntoVerticalGroupHeaderRowAndHeaderGapJoinsGroup()
    {
        using var app = MouseApplication();
        app.config.VerticalTabs = true;
        var first = app.layout.Add(shell: "kaze-missing-shell", title: "First", group: "Work");
        var second = app.layout.Add(shell: "kaze-missing-shell", title: "Second", group: "Work");
        var third = app.layout.Add(shell: "kaze-missing-shell", title: "Third");
        var fourth = app.layout.Add(shell: "kaze-missing-shell", title: "Fourth");
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);

        var header = app.State.tabGroupRects.Single(value => value.Group == "Work").Rect;
        var firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        var thirdRect = app.State.tabRects.Single(value => value.Tab == third).Rect;
        var headerRightSpace = new SKPoint(firstRect.Right - 8, header.MidY);
        app.inputController.Mouse.MouseDown(MouseAt(thirdRect.MidX, thirdRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(headerRightSpace.X, headerRightSpace.Y), new Vector2(headerRightSpace.X, headerRightSpace.Y));
        Assert.Equal(TerminalTabDropKind.Group, app.manager.Drag?.Drop.Kind);
        app.inputController.Mouse.MouseUp(MouseAt(headerRightSpace.X, headerRightSpace.Y), MouseButton.Left);
        Assert.Equal("Work", third.Group);
        Assert.Equal([first, second, third, fourth], app.layout.Tabs);

        app.ui.Render(canvas, bounds);
        header = app.State.tabGroupRects.Single(value => value.Group == "Work").Rect;
        firstRect = app.State.tabRects.Single(value => value.Tab == first).Rect;
        var fourthRect = app.State.tabRects.Single(value => value.Tab == fourth).Rect;
        var headerGap = new SKPoint(firstRect.MidX, (header.Bottom + firstRect.Top) / 2);
        app.inputController.Mouse.MouseDown(MouseAt(fourthRect.MidX, fourthRect.MidY), MouseButton.Left);
        app.inputController.Mouse.MouseMove(MouseAt(headerGap.X, headerGap.Y), new Vector2(headerGap.X, headerGap.Y));
        Assert.Equal(TerminalTabDropKind.Group, app.manager.Drag?.Drop.Kind);
        app.inputController.Mouse.MouseUp(MouseAt(headerGap.X, headerGap.Y), MouseButton.Left);
        Assert.Equal("Work", fourth.Group);
        Assert.Equal([fourth, first, second, third], app.layout.Tabs);
    }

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
            Assert.NotEqual(app.State.Palette.Chrome, bitmap.GetPixel(10, (int)member.MidY));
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
