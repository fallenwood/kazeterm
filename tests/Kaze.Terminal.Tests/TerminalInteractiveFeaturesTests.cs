namespace Kaze.Terminal.Tests;

using Kaze.Terminal;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Kaze.UI.Framework.Components;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using SkiaSharp;
using Xunit;

public sealed class TerminalInteractiveFeaturesTests
{
    // ── Hints & Rich Links ─────────────────────────────────────────────

    [Fact]
    public void HintsScanDetectsUrlsFilePathsGitHashesAndCustomRules()
    {
        var buffer = new TerminalBuffer(100, 10);
        buffer.Write("See https://example.com/docs and src/Kaze/Foo.cs:42:7\r\n");
        buffer.Write("Commit 60fa911b2a fixed ISSUE-1234\r\n");

        var rules = new[] { new TerminalHintRule("issue", @"ISSUE-\d+", "open", "https://tracker.local/") };
        var hints = TerminalHints.Scan(buffer, rules);

        Assert.Contains(hints, h => h.Kind == TerminalHintKind.Url && h.Target == "https://example.com/docs");
        Assert.Contains(hints, h => h.Kind == TerminalHintKind.FilePath && h.Target == "src/Kaze/Foo.cs:42:7");
        Assert.Contains(hints, h => h.Kind == TerminalHintKind.GitHash && h.Target == "60fa911b2a" && h.Action == "copy");
        Assert.Contains(hints, h => h.Kind == TerminalHintKind.Custom && h.Target == "https://tracker.local/ISSUE-1234");
        Assert.Equal(hints.Count, hints.Select(h => h.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void HintsGeneratePrefixFreeLabelsWhenCountExceedsAlphabet()
    {
        var labels = TerminalHints.GenerateLabels(30, "asdf");
        Assert.Equal(30, labels.Length);
        Assert.Equal(30, labels.Distinct().Count());
        foreach (var label in labels)
            Assert.True(label.Length >= 2);
    }

    [Fact]
    public void FileLocationParserExtractsPathLineAndColumn()
    {
        Assert.True(TerminalHints.TryParseFileLocation("src/Foo/Bar.cs:42:10", out var path, out var line, out var col));
        Assert.Equal("src/Foo/Bar.cs", path);
        Assert.Equal(42, line);
        Assert.Equal(10, col);

        Assert.True(TerminalHints.TryParseFileLocation(@"C:\repo\src\App.cs:128", out var winPath, out var winLine, out var winCol));
        Assert.Equal(@"C:\repo\src\App.cs", winPath);
        Assert.Equal(128, winLine);
        Assert.Null(winCol);

        Assert.False(TerminalHints.TryParseFileLocation("https://example.com:8080/a", out _, out _, out _));
    }

    [Fact]
    public void TerminalLinksFindSupportsPathLineColAndCustomRegexRules()
    {
        var buffer = new TerminalBuffer(80, 4);
        buffer.Write("at src/Program.cs:19:5 and TICKET-99");
        var rules = new[] { new TerminalHintRule("ticket", @"TICKET-\d+", "open", "https://bugs.test/") };

        var fileLink = TerminalLinks.Find(buffer, 6, 0);
        Assert.NotNull(fileLink);
        Assert.Equal("src/Program.cs:19:5", fileLink.Value.Target);

        var customLink = TerminalLinks.Find(buffer, 30, 0, rules);
        Assert.NotNull(customLink);
        Assert.Equal("https://bugs.test/TICKET-99", customLink.Value.Target);
    }

    // ── Selection Enhancements ─────────────────────────────────────────

    [Fact]
    public void SemanticEscapeCharsControlWordSelectionBoundaries()
    {
        var buffer = new TerminalBuffer(40, 3);
        buffer.Write("foo-bar/baz.txt (hello)");
        using var view = new TerminalView(16);

        // Default semantic escape chars include space and parens, not '-', '/', or '.'
        var word = view.WordAt(buffer, (4, 0));
        Assert.Equal("foo-bar/baz.txt", word);

        // Custom escape chars treating '-' and '/' as separators
        view.SemanticEscapeChars = " -/";
        var splitWord = view.WordAt(buffer, (4, 0));
        Assert.Equal("bar", splitWord);
    }

    [Fact]
    public void TripleClickLineSelectionSelectsEntireLogicalLineIncludingSoftWrap()
    {
        var buffer = new TerminalBuffer(10, 4);
        buffer.Write("abcdefghijklmno\r\nsecond");
        using var view = new TerminalView(16);

        var selected = view.LineAt(buffer, 0);
        Assert.Equal("abcdefghijklmno", selected);

        var second = view.LineAt(buffer, 2);
        Assert.Equal("second", second);
    }

    [Fact]
    public void RectangularBlockSelectionExtractsColumnSliceAcrossRows()
    {
        var buffer = new TerminalBuffer(20, 4);
        buffer.Write("111AAA999\r\n222BBB888\r\n333CCC777");
        using var view = new TerminalView(16);

        view.Select(buffer, (3, 0), extend: false, block: true);
        view.Select(buffer, (6, 2), extend: true, block: true);

        Assert.True(view.IsBlockSelection);
        Assert.Equal("AAA\nBBB\nCCC", view.SelectedText(buffer));
    }

    // ── Super / Cmd Keybindings ────────────────────────────────────────

    [Fact]
    public void KeyBindingsNormalizeAndResolveSuperAndCmdModifiers()
    {
        Assert.Equal("Super+T", TerminalKeyBindings.Normalize("Cmd+t"));
        Assert.Equal("Ctrl+Super+F", TerminalKeyBindings.Normalize("Command+Control+f"));
        Assert.Equal("Alt+Super+Space", TerminalKeyBindings.Normalize("Meta+Option+space"));
        Assert.Equal("Super+C", TerminalKeyBindings.Key("C", control: false, shift: false, alt: false, super: true));

        var map = new Dictionary<string, string>(TerminalKeyBindings.Defaults, StringComparer.Ordinal)
        {
            [TerminalIds.NewTab] = "Super+T"
        };
        Assert.Equal(TerminalIds.NewTab, TerminalKeyBindings.Resolve(map, "Super+T"));
    }

    [Fact]
    public void KazeConfigurationRoundTripsSuperBindingsAndHintsSettings()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kazeterm-interactive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "kazeterm.toml");
            File.WriteAllText(path, """
                [selection]
                semantic_escape_chars = " ,;:"

                [hints]
                alphabet = "qwerasdf"

                [[hints.rules]]
                name = "jira"
                pattern = "PROJ-[0-9]+"
                action = "open"
                prefix = "https://jira.local/browse/"

                [keybindings]
                "cmd-shift-p" = "toggle_command_palette"
                """);

            var loaded = TerminalConfiguration.Load(path);
            Assert.Equal(" ,;:", loaded.SemanticEscapeChars);
            Assert.Equal("qwerasdf", loaded.HintAlphabet);
            Assert.Single(loaded.HintRules);
            Assert.Equal("jira", loaded.HintRules[0].Name);
            Assert.Equal("PROJ-[0-9]+", loaded.HintRules[0].Pattern);
            Assert.Equal("https://jira.local/browse/", loaded.HintRules[0].Prefix);
            Assert.Equal("Shift+Super+P", loaded.KeyBindings[TerminalIds.CommandPalette]);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ── Panes: Zoom, Equalize, Resize ──────────────────────────────────

    [Fact]
    public void LayoutSupportsZoomEqualizeAndKeyboardResizeSplits()
    {
        using var layout = new TerminalLayout();
        var tab = layout.Add(shell: "kaze-missing-shell");
        var first = tab.Active!;
        var second = layout.Split(tab, vertical: true, shell: "kaze-missing-shell");
        var third = layout.Split(tab, vertical: true, shell: "kaze-missing-shell");

        // Zoom active pane
        Assert.True(layout.ToggleZoom(tab));
        Assert.Same(third, tab.Zoomed);
        // Switching focus unzooms
        layout.Focus(tab, first);
        Assert.Null(tab.Zoomed);
        // Zoom toggle off
        Assert.True(layout.ToggleZoom(tab));
        Assert.False(layout.ToggleZoom(tab));
        Assert.Null(tab.Zoomed);

        // Resize pane left/right adjusts split ratio
        var beforeRatio = tab.Root!.Ratio;
        Assert.True(layout.ResizePane(tab, vertical: true, delta: 0.10f));
        Assert.True(tab.Root!.Ratio > beforeRatio);

        // Equalize distributes 3 vertical columns to 1/3 and 1/2
        layout.Equalize(tab);
        Assert.InRange(tab.Root!.Ratio, 0.32f, 0.35f);
        Assert.InRange(tab.Root!.Second!.Ratio, 0.49f, 0.51f);
        Assert.NotNull(second);
    }

    // ── Command Palette & Hints Mode ───────────────────────────────────

    [Fact]
    public void CommandPaletteFuzzyFiltersAndExecutesActions()
    {
        var config = new TerminalConfiguration { RestoreWorkspace = false };
        using var app = new Application(new LaunchOptions { Restore = false }, new TerminalWindowManager(), config, _ => new FakeWindow());
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        app.layout.Split(tab, vertical: true, shell: "kaze-missing-shell");

        app.inputController.Keyboard.ExecuteAction(TerminalIds.CommandPalette);
        Assert.Equal(TerminalIds.CommandPalette, app.State.overlay);

        var filtered = app.ui.Overlay.FilteredCommands("zm pn");
        Assert.Contains(filtered, item => item.Action == TerminalIds.ZoomPane);

        // Render palette and hints overlay without errors
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        app.ui.Render(canvas, new UiRect(0, 0, 800, 600));
        Assert.NotEmpty(app.State.paletteRects);

        app.ui.Overlay.Cancel();
        Assert.Null(app.State.overlay);
    }

    [Fact]
    public void HintsModeActivatesAndOpensOrCopiesMatchedHint()
    {
        var config = new TerminalConfiguration { RestoreWorkspace = false };
        using var app = new Application(new LaunchOptions { Restore = false }, new TerminalWindowManager(), config, _ => new FakeWindow());
        var tab = app.layout.Add(shell: "kaze-missing-shell");
        tab.Active!.Session!.Buffer.Write("Visit https://kaze.dev now");

        Uri? opened = null;
        app.inputController.Mouse.OpenLink = uri => opened = uri;

        app.inputController.Keyboard.ToggleHints();
        Assert.True(app.State.hintsActive);
        var hint = Assert.Single(app.State.activeHints);

        // Render with hints overlay
        using var bitmap = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bitmap);
        app.ui.Render(canvas, new UiRect(0, 0, 800, 600));

        // Typing label opens the URL and exits hints mode
        var key = Enum.Parse<Key>(hint.Label.ToUpperInvariant());
        app.inputController.Keyboard.KeyDown(new FakeKeyInput(), key, 0);

        Assert.False(app.State.hintsActive);
        Assert.Equal(new Uri("https://kaze.dev"), opened);
    }

    private sealed class FakeKeyInput : IKeyboard
    {
        public string Name => "Fake";
        public int Index => 0;
        public bool IsConnected => true;
        public IReadOnlyList<Key> SupportedKeys => [];
        public string ClipboardText { get; set; } = string.Empty;
        public event Action<IKeyboard, Key, int>? KeyDown { add { } remove { } }
        public event Action<IKeyboard, Key, int>? KeyUp { add { } remove { } }
        public event Action<IKeyboard, char>? KeyChar { add { } remove { } }
        public bool IsKeyPressed(Key key) => false;
        public bool IsScancodePressed(int scancode) => false;
        public void BeginInput() { }
        public void EndInput() { }
    }

    private sealed class FakeWindow : IWindow
    {
        public nint Handle => 0;
        public bool IsClosing { get; set; }
        public bool IsInitialized => false;
        public bool IsEventDriven { get; set; }
        public bool ShouldSwapAutomatically { get; set; }
        public bool IsVisible { get; set; } = true;
        public Vector2D<int> Position { get; set; } = new(50, 50);
        public Vector2D<int> Size { get; set; } = new(1000, 700);
        public Vector2D<int> FramebufferSize => this.Size;
        public double FramesPerSecond { get; set; }
        public double UpdatesPerSecond { get; set; }
        public GraphicsAPI API => GraphicsAPI.None;
        public bool VSync { get; set; }
        public VideoMode VideoMode => default;
        public int? PreferredDepthBufferBits => null;
        public int? PreferredStencilBufferBits => null;
        public Vector4D<int>? PreferredBitDepth => null;
        public int? Samples => null;
        public string Title { get; set; } = "Kazeterm";
        public WindowState WindowState { get; set; }
        public WindowBorder WindowBorder { get; set; }
        public bool TransparentFramebuffer => false;
        public bool TopMost { get; set; }
        public IWindowHost? Parent => null;
        public IMonitor? Monitor { get; set; }
        public Silk.NET.Core.Contexts.IGLContext? SharedContext => null;
        public string? WindowClass => null;
        public bool IsContextControlDisabled { get; set; }
        public double Time => 0;
        public Silk.NET.Core.Contexts.IGLContext? GLContext => null;
        public Silk.NET.Core.Contexts.IVkSurface? VkSurface => null;
        public Silk.NET.Core.Contexts.INativeWindow? Native => null;
        public Rectangle<int> BorderSize => default;
        public event Action<Vector2D<int>>? Move { add { } remove { } }
        public event Action<WindowState>? StateChanged { add { } remove { } }
        public event Action<string[]>? FileDrop { add { } remove { } }
        public event Action<Vector2D<int>>? Resize { add { } remove { } }
        public event Action<Vector2D<int>>? FramebufferResize { add { } remove { } }
        public event Action? Closing { add { } remove { } }
        public event Action<bool>? FocusChanged { add { } remove { } }
        public event Action? Load { add { } remove { } }
        public event Action<double>? Update { add { } remove { } }
        public event Action<double>? Render { add { } remove { } }
        public void Initialize() { }
        public void Run(Action onFrame) { }
        public IWindow CreateWindow(WindowOptions opts) => this;
        public void DoRender() { }
        public void DoUpdate() { }
        public void DoEvents() { }
        public void ContinueEvents() { }
        public void Reset() { }
        public void Focus() { }
        public void Close() { this.IsClosing = true; }
        public void SetWindowIcon(ReadOnlySpan<Silk.NET.Core.RawImage> icons) { }
        public Vector2D<int> PointToClient(Vector2D<int> point) => point;
        public Vector2D<int> PointToScreen(Vector2D<int> point) => point;
        public Vector2D<int> PointToFramebuffer(Vector2D<int> point) => point;
        public object Invoke(Delegate d, params object[] args) => d.DynamicInvoke(args)!;
        public void Dispose() { }
    }
}
