namespace Kaze.Terminal.Tests;

using System.Globalization;
using System.Reflection;
using System.Resources;
using Kaze.Terminal.VT;

public sealed class TerminalLocalizationTests
{
    [Fact]
    public void AllStableLabelsHaveAnEnglishResourceAndCustomLabelsRemainUnchanged()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = AppContext.TryGetSwitch("System.Globalization.Invariant", out var invariant) && invariant
                ? CultureInfo.InvariantCulture
                : CultureInfo.GetCultureInfo("fr-FR");
            foreach (var field in typeof(TerminalIds).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                var key = (string)field.GetRawConstantValue()!;
                if (field.Name is "PagePrefix" or "KeyPrefix" or "ThemePrefix" or "RemoteOk" || field.Name.StartsWith("Graphics", StringComparison.Ordinal)) continue;
                Assert.Equal(key, TerminalStrings.Label(key));
            }
            Assert.Equal("Settings", TerminalStrings.Settings);
            Assert.Equal("Open config file", TerminalStrings.OpenConfigFile);
            Assert.Equal("No matching fonts", TerminalStrings.NoMatchingFonts);
            Assert.Equal("Custom profile", TerminalStrings.Label("Custom profile"));
            Assert.Equal("shell-profile", TerminalStrings.Label("shell-profile"));
            Assert.Equal("dark", TerminalStrings.Label("dark"));
            Assert.Equal("block", TerminalStrings.Label("block"));
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Fact]
    public void InvariantGlobalizationIsEnabledForTheTestHost()
    {
        Assert.True(AppContext.TryGetSwitch("System.Globalization.Invariant", out var invariant));
        Assert.True(invariant);
        Assert.Equal(CultureInfo.InvariantCulture, CultureInfo.CurrentCulture);
    }

    [Fact]
    public void ResourceSetContainsEveryTypedAndFormattedString()
    {
        var manager = new ResourceManager("Kaze.Terminal.VT.TerminalStrings", typeof(TerminalStrings).Assembly);
        using var set = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false);
        Assert.NotNull(set);
        var keys = set.Cast<System.Collections.DictionaryEntry>().Select(entry => (string)entry.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var property in typeof(TerminalStrings).GetProperties(BindingFlags.Public | BindingFlags.Static))
            Assert.Contains(property.Name, keys);
        foreach (var key in new[] { "OpenConfigFileMenu", "IncompleteOption", "UnknownOption", "RemoteControlError", "CannotStartTerminal", "CannotWriteTerminal", "ShortcutAssigned", "DuplicateTabTitle", "NewProfileName", "WindowTitle", "UpdateAvailable", "SessionTabTitle", "GraphicsCannotOpenSharedMemory" })
            Assert.Contains(key, keys);
    }

    [Fact]
    public void MessagesKeepValuesAndProtocolCodesWhileActionIdsStayStable()
    {
        Assert.Equal("Profile 2", TerminalStrings.NewProfileName(2));
        Assert.Equal("shell copy", TerminalStrings.DuplicateTabTitle("shell"));
        Assert.Equal("Kazeterm", TerminalStrings.ApplicationName);
        Assert.Equal("shell - Kazeterm", TerminalStrings.WindowTitle("shell"));
        Assert.StartsWith("Usage: kazeterm ", TerminalStrings.HelpUsage);
        Assert.Equal("pwsh 2", TerminalStrings.SessionTabTitle("pwsh", 2));
        Assert.Equal("Incomplete option: --shell", TerminalStrings.IncompleteOption("--shell"));
        Assert.Equal("Cannot start terminal: detail", TerminalStrings.CannotStartTerminal("detail"));
        Assert.Equal("Shortcut already assigned to New tab", TerminalStrings.ShortcutAssigned(TerminalStrings.Label(TerminalIds.NewTab)));
        Assert.Equal("Update available: 2.0", TerminalStrings.UpdateAvailable(new Version(2, 0)));
        Assert.Equal("New tab", TerminalKeyBindings.Defaults.First().Key);
        Assert.Equal("New tab", TerminalKeyBindings.Resolve(new Dictionary<string, string> { [TerminalIds.NewTab] = "Ctrl+Shift+Y" }, "Ctrl+Shift+Y"));
        using var graphics = new TerminalGraphics(false);
        string? response = null;
        graphics.Response += value => response = value;
        graphics.Command("a=q,i=1,e=invalid", 0, 0);
        Assert.Contains("ENOTSUP:Unsupported graphics feature", response);
    }
}
