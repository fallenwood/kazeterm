namespace Kaze.Terminal.Tests;

using System.Globalization;
using System.Numerics;
using Silk.NET.Input;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using SkiaSharp;

public sealed partial class TerminalUiTests
{
    [Fact]
    public void CloseDiscardsInvalidFieldsWithoutBlockingMouseOrSaveValidation()
    {
        using var app = MouseApplication();
        app.config.Scrollback = 1234;
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Terminal);
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var field = app.State.settingsFieldRects[TerminalIds.Scrollback];
        app.inputController.Mouse.MouseDown(MouseAt(field.MidX, field.MidY), MouseButton.Left);
        var keyboard = KeyboardAt();
        Press(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.A, 0);
        Release(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.Backspace, 0);
        Assert.Equal(string.Empty, app.State.settingValue);
        Assert.False(app.ui.Settings.FinishField());
        Assert.Equal(TerminalStrings.ScrollbackMustBeWhole, app.State.error);
        app.ui.Render(canvas, bounds);
        var save = app.State.settingsRects.Single(value => value.Label == TerminalIds.Save).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(save.MidX, save.MidY), MouseButton.Left);
        Assert.True(app.State.settingsVisible);
        Assert.Equal(TerminalStrings.ScrollbackMustBeWhole, app.State.error);
        var close = app.State.settingsRects.Single(value => value.Label == TerminalIds.Close).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(close.MidX, close.MidY), MouseButton.Left);
        Assert.False(app.State.settingsVisible);
        Assert.Null(app.State.settingField);
        Assert.Null(app.State.settingsText);
        Assert.Null(app.State.error);
        Assert.Equal(1234, app.config.Scrollback);
        Assert.False(app.State.settingsDirty);

        app.ui.Settings.ToggleSettings();
        app.ui.Render(canvas, bounds);
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.Scrollback);
        Assert.Contains(app.ui.Settings.SettingsRows(), value => value.Label == TerminalIds.Scrollback && value.Value == "1234");
    }

    [Fact]
    public void BackDiscardsAppliedSettingsSinceLastSaveAndPreservesUnrelatedChanges()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kaze-settings-{Guid.NewGuid():N}.toml");
        try
        {
            using var app = MouseApplication(path);
            app.config.Scrollback = 1200;
            app.config.FontSize = 19;
            app.config.Profiles = [new TerminalProfile { Name = "first", Shell = "shell-one" }, new TerminalProfile { Name = "second", Shell = "shell-two" }];
            app.config.Environment["KEEP"] = "old";
            app.ui.Settings.ToggleSettings();
            app.ui.Settings.SelectPage(TerminalSettingsPage.Terminal);
            app.ui.Settings.Setting(TerminalIds.Scrollback);
            app.State.settingValue = "2500";
            Assert.True(app.ui.Settings.FinishField());
            app.ui.Settings.Setting(TerminalIds.Bell);
            app.ui.Settings.Setting(TerminalIds.ScrollbackMode);
            Assert.Equal(TerminalScrollbackMode.PageBuffer, app.config.ScrollbackMode);
            app.ui.Settings.SelectPage(TerminalSettingsPage.Profiles);
            app.ui.Settings.Setting("first");
            app.ui.Settings.Setting(TerminalIds.ProfileShell);
            app.State.settingValue = "edited-shell";
            Assert.True(app.ui.Settings.FinishField());
            app.config.Profiles[1].Shell = "external-shell";
            app.config.Profiles[0].WorkingDirectory = "external-directory";
            app.ui.Settings.Setting(TerminalIds.ProfileName);
            app.State.settingValue = "renamed";
            Assert.True(app.ui.Settings.FinishField());
            app.ui.Settings.Setting(TerminalIds.ProfileShell);
            app.State.settingValue = "renamed-shell";
            Assert.True(app.ui.Settings.FinishField());
            app.ui.Settings.SelectPage(TerminalSettingsPage.Environment);
            app.ui.Settings.Setting(TerminalIds.EnvironmentVariables);
            app.State.settingValue = "KEEP=new;LOCAL=temporary";
            Assert.True(app.ui.Settings.FinishField());
            app.config.Environment["EXTERNAL"] = "kept";
            app.config.FontSize = 23;
            app.ui.Settings.Setting(TerminalIds.Back);
            Assert.False(app.State.settingsVisible);
            Assert.Equal(1200, app.config.Scrollback);
            Assert.True(app.config.Bell);
            Assert.Equal(TerminalScrollbackMode.RingBuffer, app.config.ScrollbackMode);
            Assert.Equal("first", app.config.Profiles[0].Name);
            Assert.Equal("shell-one", app.config.Profiles[0].Shell);
            Assert.Equal("external-directory", app.config.Profiles[0].WorkingDirectory);
            Assert.Equal("external-shell", app.config.Profiles[1].Shell);
            Assert.Equal("old", app.config.Environment["KEEP"]);
            Assert.Equal("kept", app.config.Environment["EXTERNAL"]);
            Assert.DoesNotContain("LOCAL", app.config.Environment.Keys);
            Assert.Equal(23, app.config.FontSize);

            app.ui.Settings.ToggleSettings();
            app.ui.Settings.SelectPage(TerminalSettingsPage.Terminal);
            app.ui.Settings.Setting(TerminalIds.Scrollback);
            app.State.settingValue = "4500";
            app.ui.Settings.SaveSettings();
            Assert.True(app.State.settingsSaved);
            app.ui.Settings.Setting(TerminalIds.Scrollback);
            app.State.settingValue = "5600";
            Assert.True(app.ui.Settings.FinishField());
            app.ui.Settings.Setting(TerminalIds.Close);
            Assert.Equal(4500, app.config.Scrollback);
            Assert.Equal(4500, TerminalConfiguration.Load(path).Scrollback);
            Assert.True(app.State.settingsSaved);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void InvalidFontAndEnvironmentCanBeDiscardedWithoutClearingOtherErrors()
    {
        using var app = MouseApplication();
        app.config.FontSize = 19;
        app.config.Environment["KEEP"] = "old";
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Font);
        app.ui.Settings.Setting(TerminalIds.FontSize);
        app.State.settingValue = string.Empty;
        Assert.False(app.ui.Settings.FinishField());
        Assert.Equal(TerminalStrings.FontSizeMustBeNumber, app.State.error);
        app.ui.Settings.Setting(TerminalIds.Close);
        Assert.False(app.State.settingsVisible);
        Assert.Null(app.State.error);
        Assert.Equal(19, app.config.FontSize);

        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Environment);
        app.ui.Settings.Setting(TerminalIds.EnvironmentVariables);
        app.State.settingValue = "invalid";
        Assert.False(app.ui.Settings.FinishField());
        Assert.Equal(TerminalStrings.InvalidEnvironmentEntry, app.State.error);
        var keyboard = KeyboardAt();
        app.inputController.Keyboard.KeyDown(keyboard, Key.Escape, 0);
        Assert.True(app.State.settingsVisible);
        Assert.Null(app.State.settingField);
        Assert.Null(app.State.error);
        Assert.Equal("old", app.config.Environment["KEEP"]);
        app.State.error = "external error";
        app.ui.Settings.Setting(TerminalIds.Close);
        Assert.Equal("external error", app.State.error);
    }

    [Fact]
    public void SettingsDropdownsSelectOptionsWithMouseAndKeyboardWithoutCycling()
    {
        using var app = MouseApplication();
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Terminal);
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var field = app.State.settingsFieldRects[TerminalIds.ScrollbackMode];
        app.inputController.Mouse.MouseDown(MouseAt(field.MidX, field.MidY), MouseButton.Left);
        app.ui.Render(canvas, bounds);
        Assert.Equal(TerminalIds.ScrollbackMode, app.State.settingsDropdown);
        Assert.Equal(TerminalScrollbackMode.RingBuffer, app.config.ScrollbackMode);
        Assert.Equal(["ring", "page"], app.State.settingsDropdownRects.Select(value => value.Value));
        var page = app.State.settingsDropdownRects.Single(value => value.Value == "page").Rect;
        app.inputController.Mouse.MouseDown(MouseAt(page.MidX, page.MidY), MouseButton.Left);
        Assert.Equal(TerminalScrollbackMode.PageBuffer, app.config.ScrollbackMode);
        Assert.Null(app.State.settingsDropdown);
        app.ui.Render(canvas, bounds);
        app.inputController.Mouse.MouseDown(MouseAt(field.MidX, field.MidY), MouseButton.Left);
        app.inputController.Keyboard.KeyDown(KeyboardAt(), Key.Escape, 0);
        Assert.Equal(TerminalScrollbackMode.PageBuffer, app.config.ScrollbackMode);
        Assert.Null(app.State.settingsDropdown);

        app.ui.Settings.SelectPage(TerminalSettingsPage.Cursor);
        app.ui.Render(canvas, bounds);
        field = app.State.settingsFieldRects[TerminalIds.Cursor];
        app.inputController.Mouse.MouseDown(MouseAt(field.MidX, field.MidY), MouseButton.Left);
        app.ui.Render(canvas, bounds);
        Assert.Equal(["block", "beam", "underline"], app.State.settingsDropdownRects.Select(value => value.Value));
        var keyboard = KeyboardAt();
        app.inputController.Keyboard.KeyDown(keyboard, Key.End, 0);
        app.inputController.Keyboard.KeyDown(keyboard, Key.Enter, 0);
        Assert.Equal("underline", app.config.Cursor);
        app.ui.Render(canvas, bounds);
        app.inputController.Mouse.MouseDown(MouseAt(field.MidX, field.MidY), MouseButton.Left);
        app.inputController.Keyboard.KeyChar(keyboard, 'b');
        app.inputController.Keyboard.KeyDown(keyboard, Key.Enter, 0);
        Assert.Equal("block", app.config.Cursor);
    }

    [Fact]
    public void NumericSettingsRejectLettersAndAllowOnlyOneFontDecimal()
    {
        using var app = MouseApplication();
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Font);
        var keyboard = KeyboardAt();
        app.ui.Settings.Setting(TerminalIds.FontSize);
        Press(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.A, 0);
        Release(keyboard, Key.ControlLeft);
        foreach (var value in "2x1") app.inputController.Keyboard.KeyChar(keyboard, value);
        Assert.Equal("21", app.State.settingValue);
        app.inputController.Keyboard.KeyChar(keyboard, '.');
        app.inputController.Keyboard.KeyChar(keyboard, '5');
        app.inputController.Keyboard.KeyChar(keyboard, '.');
        app.inputController.Keyboard.KeyChar(keyboard, '2');
        var separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        Assert.Equal("21" + separator + "52", app.State.settingValue);
        app.inputController.Keyboard.KeyDown(keyboard, Key.Enter, 0);
        Assert.Equal(21.52f, app.config.FontSize);
        app.ui.Settings.Setting(TerminalIds.FontSize);
        keyboard.ClipboardText = "x2y4";
        Press(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.A, 0);
        app.inputController.Keyboard.KeyDown(keyboard, Key.V, 0);
        Release(keyboard, Key.ControlLeft);
        Assert.Equal("24", app.State.settingValue);
        Assert.True(app.ui.Settings.FinishField());
        Assert.Equal(24, app.config.FontSize);

        app.ui.Settings.SelectPage(TerminalSettingsPage.Terminal);
        app.ui.Settings.Setting(TerminalIds.Scrollback);
        Press(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.A, 0);
        Release(keyboard, Key.ControlLeft);
        foreach (var value in "1a2.3") app.inputController.Keyboard.KeyChar(keyboard, value);
        Assert.Equal("123", app.State.settingValue);
        Assert.True(app.ui.Settings.FinishField());
        Assert.Equal(123, app.config.Scrollback);
        app.ui.Settings.Setting(TerminalIds.Scrollback);
        Press(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.A, 0);
        Release(keyboard, Key.ControlLeft);
        foreach (var value in "-1a-2") app.inputController.Keyboard.KeyChar(keyboard, value);
        Assert.Equal("-12", app.State.settingValue);
        Assert.True(app.ui.Settings.FinishField());
        Assert.Equal(-12, app.config.Scrollback);
        app.ui.Settings.Setting(TerminalIds.Scrollback);
        keyboard.ClipboardText = "x-3y4";
        Press(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.A, 0);
        app.inputController.Keyboard.KeyDown(keyboard, Key.V, 0);
        Release(keyboard, Key.ControlLeft);
        Assert.Equal("-34", app.State.settingValue);
        Assert.True(app.ui.Settings.FinishField());
        Assert.Equal(-34, app.config.Scrollback);
        app.ui.Settings.Setting(TerminalIds.Scrollback);
        app.State.settingValue = "12.5";
        Assert.False(app.ui.Settings.FinishField());
        Assert.Equal(TerminalStrings.ScrollbackMustBeWhole, app.State.error);
    }

    [Fact]
    public void ProfileToolbarKeepsSelectionAndActionsVisibleWhileEditingFields()
    {
        using var app = MouseApplication();
        app.config.Profiles = [new TerminalProfile { Name = "first", Shell = "shell-one" }, new TerminalProfile { Name = "second", Shell = "shell-two" }];
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Profiles);
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        Assert.Same(app.config.Profiles[0], app.State.editProfile);
        var selector = app.State.settingsFieldRects[TerminalIds.ProfileSelection];
        var defaultField = app.State.settingsFieldRects[TerminalIds.DefaultProfile];
        Assert.True(selector.Top < app.State.settingsRects.Single(value => value.Label == TerminalIds.ProfileName).Rect.Top);
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.NewProfile);
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.DiscoverProfiles);
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.ImportAlacritty);
        app.inputController.Mouse.MouseDown(MouseAt(selector.MidX, selector.MidY), MouseButton.Left);
        app.ui.Render(canvas, bounds);
        var second = app.State.settingsDropdownRects.Single(value => value.Value == "second").Rect;
        app.inputController.Mouse.MouseDown(MouseAt(second.MidX, second.MidY), MouseButton.Left);
        Assert.Same(app.config.Profiles[1], app.State.editProfile);
        app.ui.Render(canvas, bounds);
        var shell = app.State.settingsFieldRects[TerminalIds.ProfileShell];
        app.inputController.Mouse.MouseDown(MouseAt(shell.MidX, shell.MidY), MouseButton.Left);
        var keyboard = KeyboardAt();
        Press(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.A, 0);
        Release(keyboard, Key.ControlLeft);
        foreach (var value in "new-shell") app.inputController.Keyboard.KeyChar(keyboard, value);
        Assert.True(app.ui.Settings.FinishField());
        Assert.Equal("new-shell", app.config.Profiles[1].Shell);
        app.inputController.Mouse.MouseDown(MouseAt(defaultField.MidX, defaultField.MidY), MouseButton.Left);
        app.ui.Render(canvas, bounds);
        second = app.State.settingsDropdownRects.Single(value => value.Value == "second").Rect;
        app.inputController.Mouse.MouseDown(MouseAt(second.MidX, second.MidY), MouseButton.Left);
        Assert.Equal("second", app.config.DefaultProfile);
    }

    [Fact]
    public void EnvironmentVariablesUseEditableRowsAndPreserveValuesContainingEqualsAndSemicolons()
    {
        using var app = MouseApplication();
        app.config.Environment["OLD"] = "first";
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Environment);
        using var bitmap = new SKBitmap(1000, 620);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 1000, 620);
        app.ui.Render(canvas, bounds);
        var field = app.State.settingsEnvironmentRects.Single(value => value.Label == TerminalIds.EnvironmentPrefix + "global:0:value").Rect;
        app.inputController.Mouse.MouseDown(MouseAt(field.MidX, field.MidY), MouseButton.Left);
        var keyboard = KeyboardAt();
        Press(keyboard, Key.ControlLeft);
        app.inputController.Keyboard.KeyDown(keyboard, Key.A, 0);
        Release(keyboard, Key.ControlLeft);
        foreach (var value in "a=b;c") app.inputController.Keyboard.KeyChar(keyboard, value);
        Assert.True(app.ui.Settings.FinishField());
        Assert.Equal("a=b;c", app.config.Environment["OLD"]);
        app.ui.Render(canvas, bounds);
        var add = app.State.settingsRects.Single(value => value.Label == TerminalIds.AddEnvironment).Rect;
        app.inputController.Mouse.MouseDown(MouseAt(add.MidX, add.MidY), MouseButton.Left);
        app.ui.Render(canvas, bounds);
        foreach (var value in "NEW") app.inputController.Keyboard.KeyChar(keyboard, value);
        field = app.State.settingsEnvironmentRects.Single(value => value.Label == TerminalIds.EnvironmentPrefix + "global:1:value").Rect;
        app.inputController.Mouse.MouseDown(MouseAt(field.MidX, field.MidY), MouseButton.Left);
        foreach (var value in "value") app.inputController.Keyboard.KeyChar(keyboard, value);
        Assert.True(app.ui.Settings.FinishField());
        Assert.Equal("value", app.config.Environment["NEW"]);
        app.ui.Render(canvas, bounds);
        var remove = app.State.settingsEnvironmentRects.Single(value => value.Label == TerminalIds.EnvironmentPrefix + "global:0:remove").Rect;
        app.inputController.Mouse.MouseDown(MouseAt(remove.MidX, remove.MidY), MouseButton.Left);
        Assert.True(app.ui.Settings.FinishField());
        Assert.DoesNotContain("OLD", app.config.Environment.Keys);
        Assert.Equal("value", app.config.Environment["NEW"]);
    }

    [Fact]
    public void CompactProfileAndEnvironmentEditorsRemainReachableAndScrollable()
    {
        using var app = MouseApplication();
        app.config.Profiles = [new TerminalProfile { Name = "first", Shell = "shell-one" }];
        app.config.Environment["A"] = "1";
        app.config.Environment["B"] = "2";
        app.config.Environment["C"] = "3";
        app.ui.Settings.ToggleSettings();
        app.ui.Settings.SelectPage(TerminalSettingsPage.Profiles);
        using var bitmap = new SKBitmap(400, 400);
        using var canvas = new SKCanvas(bitmap);
        var bounds = new UiRect(0, 0, 400, 400);
        app.ui.Render(canvas, bounds);
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.ProfileSelection);
        Assert.Contains(app.State.settingsRects, value => value.Label == TerminalIds.NewProfile);
        app.State.settingsScroll = 4;
        app.ui.Render(canvas, bounds);
        var environment = app.State.settingsRects.Single(value => value.Label == TerminalIds.ProfileEnvironment).Rect;
        Assert.True(environment.Bottom <= 344);
        app.ui.Settings.SelectPage(TerminalSettingsPage.Environment);
        app.ui.Render(canvas, bounds);
        environment = app.State.settingsRects.Single(value => value.Label == TerminalIds.EnvironmentVariables).Rect;
        Assert.Contains(app.State.settingsEnvironmentRects, value => value.Label == TerminalIds.EnvironmentPrefix + "global:0:name");
        Assert.DoesNotContain(app.State.settingsEnvironmentRects, value => value.Label == TerminalIds.EnvironmentPrefix + "global:2:name");
        app.inputController.Mouse.MouseScroll(MouseAt(environment.MidX, environment.MidY), new ScrollWheel(0, -1));
        app.ui.Render(canvas, bounds);
        Assert.Contains(app.State.settingsEnvironmentRects, value => value.Label == TerminalIds.EnvironmentPrefix + "global:1:name");
        app.inputController.Mouse.MouseScroll(MouseAt(environment.MidX, environment.MidY), new ScrollWheel(0, -1));
        app.ui.Render(canvas, bounds);
        Assert.Contains(app.State.settingsEnvironmentRects, value => value.Label == TerminalIds.EnvironmentPrefix + "global:2:name");
    }
}
