namespace Kaze.Terminal.Tests;

using System.Diagnostics;
using System.Text;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using SkiaSharp;
using Xunit;

public sealed class TerminalShellIntegrationAndRenderingTests
{
    private sealed class MockPty : IPseudoTerminal
    {
        public List<string> Written { get; } = [];
        public bool IsRunning => true;
        public event Action<byte[], int>? Output { add { } remove { } }
        public event Action<int>? Exited { add { } remove { } }
        public event Action<string>? Error { add { } remove { } }
        public void Start() { }
        public void Write(byte[] data) => this.Written.Add(Encoding.UTF8.GetString(data));
        public void Resize(int columns, int rows) { }
        public void Dispose() { }
    }

    [Fact]
    public void Osc133TracksSemanticZonesJumpToPromptAndExtractsLastOutput()
    {
        var buffer = new TerminalBuffer(40, 4, scrollbackLimit: 100);
        // Command 1 -> pushed into scrollback once more output arrives.
        buffer.Write("\u001b]133;A;click_events=1\u001b\\$ \u001b]133;B\u001b\\echo one\r\n");
        buffer.Write("\u001b]133;C\u001b\\out-1-line1\r\nout-1-line2\r\n\u001b]133;D;0\u001b\\");
        // Command 2
        buffer.Write("\u001b]133;A\u001b\\$ \u001b]133;B\u001b\\echo two\r\n");
        buffer.Write("\u001b]133;C\u001b\\alpha\r\nbeta\r\n\u001b]133;D;42\u001b\\");
        // Prompt 3 (active input)
        buffer.Write("\u001b]133;A\u001b\\$ \u001b]133;B\u001b\\hello world");

        var integration = buffer.Protocols.ShellIntegration;
        Assert.Equal(3, integration.Blocks.Count);
        Assert.Equal(42, integration.LastExitCode);
        Assert.Equal(TerminalSemanticZoneKind.CommandInput, integration.CurrentZone);
        Assert.True(integration.Blocks[0].ClickEvents);

        // Extract last command output (from Command 2)
        Assert.True(buffer.TryGetLastCommandOutput(out var output, out var start, out var end));
        Assert.Equal("alpha\nbeta", output);
        Assert.True(end.Row >= start.Row);

        // Jump to previous prompts through scrollback (Prompt 2 at row 3, Prompt 1 at row 0), then jump back down
        Assert.Equal(0, buffer.ScrollOffset);
        Assert.True(buffer.JumpToPreviousPrompt());
        Assert.Equal(3, buffer.ScrollOffset); // top row is row 0 (Prompt 1)
        Assert.False(buffer.JumpToPreviousPrompt()); // no prompt above row 0
        Assert.True(buffer.JumpToNextPrompt());
        Assert.Equal(0, buffer.ScrollOffset); // back to live viewport (row 3 = Prompt 2..Prompt 3)
    }

    [Fact]
    public void PromptClickRelocatesCursorWithLeftAndRightArrowSequences()
    {
        var pty = new MockPty();
        using var session = new TerminalSession(pty);
        session.Buffer.Resize(40, 4);
        session.Buffer.Write("\u001b]133;A;click_events=1\u001b\\$ \u001b]133;B\u001b\\echo hello");
        // Prompt is "$ " (cols 0..1), input starts at col 2, cursor is at col 12.
        Assert.Equal(12, session.Buffer.CursorX);
        Assert.Equal(0, session.Buffer.CursorY);

        pty.Written.Clear();
        // Click on 'h' at col 7 -> delta = -5 -> 5 Left arrows (CSI D)
        Assert.True(session.TryClickPromptCursor(7, 0));
        Assert.Equal("\u001b[D\u001b[D\u001b[D\u001b[D\u001b[D", string.Concat(pty.Written));

        // Clicking inside prompt area (col 0) should not relocate
        pty.Written.Clear();
        Assert.False(session.TryClickPromptCursor(0, 0));
        Assert.Empty(pty.Written);

        // After command starts (OSC 133;C), prompt click is ignored
        session.Buffer.Write("\u001b]133;C\u001b\\");
        Assert.False(session.TryClickPromptCursor(7, 0));
    }

    [Fact]
    public void ShellIntegrationPrepareLaunchMaterializesScriptsAndConfiguresShells()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kazeterm-si-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var (bashArgs, bashEnv) = TerminalShellIntegration.PrepareLaunch("/bin/bash", [], null, enabled: true, tempDir);
            Assert.Contains("--rcfile", bashArgs);
            Assert.Equal("bash", bashEnv["KAZETERM_SHELL_INTEGRATION"]);
            Assert.Equal("kazeterm", bashEnv["TERM_PROGRAM"]);
            Assert.True(File.Exists(Path.Combine(tempDir, "bash.sh")));

            var (_, zshEnv) = TerminalShellIntegration.PrepareLaunch("/bin/zsh", [], null, enabled: true, tempDir);
            Assert.Equal(Path.Combine(tempDir, "zsh"), zshEnv["ZDOTDIR"]);
            Assert.True(File.Exists(Path.Combine(tempDir, "zsh", ".zshenv")));
            Assert.True(File.Exists(Path.Combine(tempDir, "zsh", "kazeterm.zsh")));

            var (_, fishEnv) = TerminalShellIntegration.PrepareLaunch("/usr/bin/fish", [], null, enabled: true, tempDir);
            Assert.Contains(Path.Combine(tempDir, "fish"), fishEnv["XDG_DATA_DIRS"]);
            Assert.True(File.Exists(Path.Combine(tempDir, "fish", "vendor_conf.d", "kazeterm-shell-integration.fish")));

            var (_, elvEnv) = TerminalShellIntegration.PrepareLaunch("/usr/bin/elvish", [], null, enabled: true, tempDir);
            Assert.Contains(Path.Combine(tempDir, "elvish"), elvEnv["XDG_DATA_DIRS"]);
            Assert.True(File.Exists(Path.Combine(tempDir, "elvish", "lib", "kazeterm.elv")));

            var (pwshArgs, pwshEnv) = TerminalShellIntegration.PrepareLaunch("pwsh.exe", ["-NoLogo"], null, enabled: true, tempDir);
            Assert.Contains("-NoExit", pwshArgs);
            Assert.Equal("pwsh", pwshEnv["KAZETERM_SHELL_INTEGRATION"]);

            // Non-interactive commands must NOT be rewritten
            var (nonInteractive, _) = TerminalShellIntegration.PrepareLaunch("/bin/bash", ["-c", "echo hi"], null, enabled: true, tempDir);
            Assert.Equal(["-c", "echo hi"], nonInteractive);

            // Disabled flag leaves launch untouched
            var (disabledArgs, disabledEnv) = TerminalShellIntegration.PrepareLaunch("/bin/bash", [], null, enabled: false, tempDir);
            Assert.Empty(disabledArgs);
            Assert.False(disabledEnv.ContainsKey("KAZETERM_SHELL_INTEGRATION"));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ShellScriptsReplaceWindowsLineEndingsAndPowerShellUsesBelMarkers()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kazeterm-si-newlines-" + Guid.NewGuid().ToString("N"));
        try
        {
            TerminalShellIntegration.EnsureScriptsMaterialized(directory);
            var paths = Directory.GetFiles(directory, "*", SearchOption.AllDirectories);
            foreach (var path in paths)
            {
                var content = File.ReadAllText(path);
                Assert.DoesNotContain("\r", content);
                File.WriteAllText(path, content.Replace("\n", "\r\n", StringComparison.Ordinal), new UTF8Encoding(false));
            }
            TerminalShellIntegration.EnsureScriptsMaterialized(directory);
            foreach (var path in paths)
            {
                Assert.DoesNotContain("\r", File.ReadAllText(path));
            }
            foreach (var shell in new[] { "bash", "zsh", "fish", "elvish", "pwsh" })
            {
                Assert.DoesNotContain("\r", TerminalShellIntegration.GetScript(shell));
            }

            var bash = Path.Combine(directory, "bash.sh");
            if (OperatingSystem.IsLinux() && File.Exists("/bin/bash"))
            {
                var start = new ProcessStartInfo("/bin/bash") { RedirectStandardError = true, UseShellExecute = false };
                start.ArgumentList.Add("-n");
                start.ArgumentList.Add(bash);
                using var process = Process.Start(start)!;
                var error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                Assert.True(process.ExitCode == 0, error);
            }

            var pwsh = TerminalShellIntegration.GetScript("pwsh");
            Assert.Contains("$end = [string][char]7", pwsh);
            Assert.Contains("133;A;click_events=1$end", pwsh);
            Assert.Contains("133;B$end", pwsh);
            Assert.DoesNotContain("$esc\\\"", pwsh);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("alias sudo='sudo env PATH=$PATH'; alias ssh='ssh -v';", "alias", "alias", "sudo env PATH=$PATH", "ssh -v")]
    [InlineData("function sudo { :; }; function ssh { :; };", "function", "function", "sudo ()", "ssh ()")]
    [InlineData("", "function", "function", "sudo ()", "ssh ()")]
    public void BashIntegrationPreservesUserAliasesAndFunctions(string setup, string sudoKind, string sshKind, string sudoText, string sshText)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/bash")) return;
        var directory = Path.Combine(Path.GetTempPath(), "kazeterm-si-bash-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            var script = Path.Combine(directory, "bash.sh");
            File.WriteAllText(script, "# Kazeterm shell integration for bash (v2)\n");
            TerminalShellIntegration.EnsureScriptsMaterialized(directory);
            Assert.StartsWith("# Kazeterm shell integration for bash (v3)", File.ReadAllText(script));
            var start = new ProcessStartInfo("/bin/bash") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            start.ArgumentList.Add("--noprofile");
            start.ArgumentList.Add("--norc");
            start.ArgumentList.Add("-O");
            start.ArgumentList.Add("expand_aliases");
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(setup + "\nsource \"$1\"\nprintf 'integrated=%s sudo=%s ssh=%s\\n' \"$KAZETERM_BASH_INTEGRATED\" \"$(type -t sudo)\" \"$(type -t ssh)\"\nif alias sudo >/dev/null 2>&1; then alias sudo; else declare -f sudo; fi\nif alias ssh >/dev/null 2>&1; then alias ssh; else declare -f ssh; fi");
            start.ArgumentList.Add("bash");
            start.ArgumentList.Add(script);
            start.Environment["HOME"] = directory;
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, error);
            Assert.DoesNotContain("syntax error", error);
            Assert.Contains($"integrated=1 sudo={sudoKind} ssh={sshKind}", output);
            Assert.Contains(sudoText, output);
            Assert.Contains(sshText, output);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void PowerShellPredictionRedrawKeepsOnlyTheCurrentCompletion()
    {
        var buffer = new TerminalBuffer(80, 8);
        buffer.Write("\u001b]133;A;click_events=1\a> \u001b]133;B\a");
        buffer.Write("\u001b[?25l\u001b[1;3H\u001b[0m\u001b[93me\u001b[0m\u001b[97;2;3mxit\u001b[0m\u001b[39;49m\u001b[0m\u001b[1;4H\u001b[?25h");
        buffer.Write("\u001b[?25l\u001b[1;3H\u001b[0m\u001b[93mex\u001b[0m\u001b[97;2;3mit\u001b[0m\u001b[39;49m\u001b[0m\u001b[1;5H\u001b[?25h");
        buffer.Write("\u001b[?25l\u001b[1;3H\u001b[0m\u001b[93mexi\u001b[0m\u001b[97;2;3mt\u001b[0m\u001b[39;49m\u001b[0m\u001b[1;6H\u001b[?25h");
        Assert.Equal("exit", buffer.GetText(0, 0)[2..6]);
        Assert.Equal(TerminalAttributes.Dim | TerminalAttributes.Italic, buffer.GetCell(5, 0).Style.Attributes);
        buffer.Write("\u001b[?25l\u001b[1;3H\u001b[0m\u001b[92mexit\u001b[39;49m\u001b[0m\u001b[1;7H\u001b[?25h");
        Assert.Equal("exit", buffer.GetText(0, 0)[2..6]);
        Assert.Equal(' ', buffer.GetText(0, 0)[6]);
        Assert.Equal(6, buffer.CursorX);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PowerShellShellIntegrationPreservesPromptAndPredictionRedraws(bool fromBash)
    {
        if (OperatingSystem.IsWindows()) return;
        if (fromBash && !File.Exists("/bin/bash")) return;
        var shell = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(directory => Path.Combine(directory, "pwsh")).FirstOrDefault(File.Exists);
        if (shell is null) return;
        var directory = Path.Combine(Path.GetTempPath(), "kazeterm-si-pwsh-" + Guid.NewGuid().ToString("N"));
        try
        {
            TerminalShellIntegration.EnsureScriptsMaterialized(directory);
            var script = Path.Combine(directory, "pwsh.ps1").Replace("'", "''");
            var setup = Path.Combine(directory, "setup.ps1");
            File.WriteAllText(setup, $"function global:prompt {{ 'PS> ' }}; {(fromBash ? "" : $". '{script}'; ")}Import-Module PSReadLine; Set-PSReadLineOption -PredictionSource History; [Microsoft.PowerShell.PSConsoleReadLine]::AddToHistory('exit')");
            using var session = new TerminalSession { ShellIntegration = false };
            var raw = new StringBuilder();
            session.Output += data => { lock (raw) raw.Append(System.Text.Encoding.UTF8.GetString(data).Replace("\u001b", "<ESC>")); };
            session.Buffer.Response += value => { lock (raw) raw.Append("[response:" + value.Replace("\u001b", "<ESC>") + "]"); };
            session.Resize(120, 24);
            if (fromBash)
            {
                session.Start("/bin/bash", ["--noprofile", "--norc", "-i"]);
                Assert.True(SpinWait.SpinUntil(() => session.Buffer.GetText().Contains("bash-", StringComparison.Ordinal), 8000), raw.ToString());
                session.Write("printf 'BASH_TERM=%s\\n' \"$TERM\"\r");
                Assert.True(SpinWait.SpinUntil(() => session.Buffer.GetText().Contains("BASH_TERM=xterm-256color", StringComparison.Ordinal), 8000), raw.ToString());
                session.Write($"'{shell.Replace("'", "'\\''")}' -NoLogo -NoProfile\r");
            }
            else session.Start(shell, ["-NoLogo", "-NoProfile"]);
            Assert.True(SpinWait.SpinUntil(() => session.Buffer.GetText().Contains("PS ", StringComparison.Ordinal), 8000), raw.ToString());
            session.Write($". '{setup.Replace("'", "''")}'\r");
            Assert.True(SpinWait.SpinUntil(() => session.Buffer.GetText(session.Buffer.CursorY, session.Buffer.CursorY).TrimEnd() == "PS>"
                && (fromBash || session.Buffer.Protocols.ShellIntegration.InCommandInput), 8000),
                $"cursor={session.Buffer.CursorX},{session.Buffer.CursorY} line={session.Buffer.GetText(session.Buffer.CursorY, session.Buffer.CursorY)} zone={session.Buffer.Protocols.ShellIntegration.CurrentZone} raw={raw}");
            var row = session.Buffer.CursorY;
            session.Write("ex");
            Assert.True(SpinWait.SpinUntil(() => session.Buffer.GetText(row, row).Contains("PS> exit", StringComparison.Ordinal), 4000));
            Assert.Equal(TerminalAttributes.Dim | TerminalAttributes.Italic, session.Buffer.GetCell(6, row).Style.Attributes);
            session.Write("i");
            Assert.True(SpinWait.SpinUntil(() => session.Buffer.CursorX == 7, 4000), $"cursor={session.Buffer.CursorX} row={row} text={session.Buffer.GetText()} raw={raw}");
            session.Write("t");
            Assert.True(SpinWait.SpinUntil(() => session.Buffer.CursorX == 8, 4000), $"cursor={session.Buffer.CursorX} row={row} text={session.Buffer.GetText()} raw={raw}");
            Assert.Equal("PS> exit", session.Buffer.GetText(row, row).TrimEnd());
            Assert.Equal(TerminalAttributes.None, session.Buffer.GetCell(7, row).Style.Attributes);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void HarfBuzzShapesProgrammingLigaturesAndRespectsOpenTypeFeatures()
    {
        using var shaper = new TerminalTextShaper();
        using var font = new SKFont(TerminalFontOptions.Match(TerminalConfiguration.DefaultFontFamily, SKFontStyle.Normal), 18);

        shaper.SetFeatures(ligatures: true, features: []);
        var ligGlyphs = new List<ushort>();
        var ligPos = new List<SKPoint>();
        Assert.True(shaper.TryShapeAsciiRun(font, "=> != ->", 0, 20, 10, ligGlyphs, ligPos));
        Assert.NotEmpty(ligGlyphs);

        shaper.SetFeatures(ligatures: false, features: []);
        var noLigGlyphs = new List<ushort>();
        var noLigPos = new List<SKPoint>();
        Assert.True(shaper.TryShapeAsciiRun(font, "=> != ->", 0, 20, 10, noLigGlyphs, noLigPos));
        Assert.NotEmpty(noLigGlyphs);

        // Bundled Cascadia Code NF contains programming ligatures, so glyph IDs differ when calt/liga are toggled.
        Assert.False(ligGlyphs.SequenceEqual(noLigGlyphs));
    }

    [Fact]
    public void ProceduralBoxDrawingBlockElementsPowerlineAndBrailleRenderPixels()
    {
        using var view = new TerminalView(16) { CustomBoxDrawing = true };
        var buffer = new TerminalBuffer(20, 3);
        buffer.Write("┌─┬─┐╭─╮\r\n");
        buffer.Write("█▀▄▌▐░▒▓\r\n");
        buffer.Write("\uE0B0\uE0B2\uE0B4\u28FF");

        using var bitmap = new SKBitmap(300, 100);
        using var canvas = new SKCanvas(bitmap);
        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.Cyan);
        view.Draw(canvas, buffer, new SKRect(0, 0, 300, 100), palette, focused: false, caret: false);

        // Full block (col 0, row 1) must be solid white across its interior with zero gaps
        var fullBlockX = (int)(10 + view.CellWidth * 0.5f);
        var fullBlockY = (int)(6 + view.CellHeight * 1.5f);
        Assert.Equal(SKColors.White, bitmap.GetPixel(fullBlockX, fullBlockY));

        // Powerline right triangle U+E0B0 (col 0, row 2) draws filled pixels on its left half
        var plX = (int)(10 + view.CellWidth * 0.25f);
        var plY = (int)(6 + view.CellHeight * 2.5f);
        Assert.Equal(SKColors.White, bitmap.GetPixel(plX, plY));

        // Braille full 8-dot U+28FF (col 3, row 2) draws visible dots
        var lit = 0;
        var bx0 = (int)(10 + view.CellWidth * 3);
        var bx1 = (int)(10 + view.CellWidth * 4);
        var by0 = (int)(6 + view.CellHeight * 2);
        var by1 = (int)(6 + view.CellHeight * 3);
        for (var py = by0; py < by1; py++)
        for (var px = bx0; px < bx1; px++)
            if (bitmap.GetPixel(px, py).Red > 128) lit++;
        Assert.True(lit >= 8);
    }

    [Fact]
    public void MinimumContrastEnforcesApcaForLowContrastText()
    {
        var darkBg = new SKColor(20, 20, 24);
        var dimFg = new SKColor(45, 45, 50);
        Assert.True(MathF.Abs(TerminalColorContrast.ApcaContrast(dimFg, darkBg)) < 20f);

        var adjusted = TerminalColorContrast.Enforce(dimFg, darkBg, 45f);
        Assert.True(MathF.Abs(TerminalColorContrast.ApcaContrast(adjusted, darkBg)) >= 45f);
        Assert.True(adjusted.Red > dimFg.Red);
        Assert.Equal(dimFg, TerminalColorContrast.Enforce(dimFg, darkBg, 0f));
        Assert.Equal(SKColors.White, TerminalColorContrast.Enforce(SKColors.White, darkBg, 45f));

        var lightBg = new SKColor(230, 230, 230);
        var lightFg = new SKColor(210, 210, 210);
        adjusted = TerminalColorContrast.Enforce(lightFg, lightBg, 45f);
        Assert.True(TerminalColorContrast.ApcaContrast(adjusted, lightBg) >= 45f);
        Assert.True(adjusted.Red < lightFg.Red);
    }

    [Fact]
    public void ApcaIsPolarityAwareAndPreservesColorWherePossible()
    {
        var blackOnWhite = TerminalColorContrast.ApcaContrast(SKColors.Black, SKColors.White);
        var whiteOnBlack = TerminalColorContrast.ApcaContrast(SKColors.White, SKColors.Black);
        Assert.True(blackOnWhite > 100f && blackOnWhite < 108f);
        Assert.True(whiteOnBlack < -100f && whiteOnBlack > -109f);
        Assert.NotEqual(blackOnWhite, -whiteOnBlack);
        Assert.Equal(0f, TerminalColorContrast.ApcaContrast(SKColors.Gray, SKColors.Gray));

        var foreground = new SKColor(120, 30, 30, 128);
        var background = new SKColor(20, 20, 24);
        var adjusted = TerminalColorContrast.Enforce(foreground, background, 75f);
        Assert.True(MathF.Abs(TerminalColorContrast.ApcaContrast(adjusted, background)) >= 75f);
        Assert.True(adjusted.Red > adjusted.Green && adjusted.Green == adjusted.Blue);
        Assert.Equal((byte)128, adjusted.Alpha);
        Assert.Equal(SKColors.White, TerminalColorContrast.Enforce(foreground, new SKColor(48, 48, 48), 106f).WithAlpha(255));

        Assert.True(TerminalColorContrast.IsDecorative(0x2500));
        Assert.True(TerminalColorContrast.IsDecorative(0x2588));
        Assert.True(TerminalColorContrast.IsDecorative(0x25D7));
        Assert.True(TerminalColorContrast.IsDecorative(0x1FB3B));
        Assert.True(TerminalColorContrast.IsDecorative(0xE0B0));
        Assert.False(TerminalColorContrast.IsDecorative(0xF00C));
        Assert.False(TerminalColorContrast.IsDecorative(0x2800));
    }

    [Fact]
    public void FocusedBlockCursorInvertsTextAndUnfocusedRendersHollowBlock()
    {
        using var view = new TerminalView(18) { CursorShape = "block" };
        var buffer = new TerminalBuffer(10, 2);
        buffer.Write("X");
        buffer.Write("\u001b[1;1H"); // move cursor back onto 'X'

        var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White);
        var bounds = new SKRect(0, 0, 200, 80);

        // Focused solid block cursor: solid white background + dark inverted 'X' pixels inside cell
        using (var focusedBmp = new SKBitmap(200, 80))
        using (var canvas = new SKCanvas(focusedBmp))
        {
            view.Draw(canvas, buffer, bounds, palette, focused: true, caret: true);
            var x0 = 10;
            var y0 = 6;
            var x1 = (int)(10 + view.CellWidth);
            var y1 = (int)(6 + view.CellHeight);
            var whiteCount = 0;
            var darkCount = 0;
            for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var p = focusedBmp.GetPixel(x, y);
                if (p == SKColors.White) whiteCount++;
                else if (p.Red < 80 && p.Green < 80 && p.Blue < 80) darkCount++;
            }
            Assert.True(whiteCount > 20, "Solid block cursor background should be opaque cursor color.");
            Assert.True(darkCount > 5, "Text inside solid block cursor should be rendered in contrasting inverted color.");
        }

        // Unfocused hollow block cursor: border lit with cursor color, interior background remains black (not solid filled)
        var emptyBuffer = new TerminalBuffer(10, 2);
        using (var unfocusedBmp = new SKBitmap(200, 80))
        using (var canvas = new SKCanvas(unfocusedBmp))
        {
            view.Draw(canvas, emptyBuffer, bounds, palette, focused: false, caret: true);
            // Top border pixel should be white (cursor outline)
            Assert.True(unfocusedBmp.GetPixel(10 + (int)(view.CellWidth / 2), 6).Red > 180);
            // Center interior pixel should remain black
            Assert.Equal(SKColors.Black, unfocusedBmp.GetPixel(10 + (int)(view.CellWidth / 2), 6 + (int)(view.CellHeight / 2)));
        }
    }

    [Fact]
    public void CustomPostProcessShaderAndBackgroundImageApplyToViewport()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kazeterm-render-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // Create a solid green 8x8 PNG background image
            var bgPath = Path.Combine(tempDir, "bg.png");
            using (var bgBmp = new SKBitmap(8, 8))
            {
                bgBmp.Erase(new SKColor(0, 200, 0, 255));
                using var img = SKImage.FromBitmap(bgBmp);
                using var data = img.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(bgPath, data.ToArray());
            }

            using var view = new TerminalView(16);
            view.SetBackgroundImage(bgPath, opacity: 1f, fit: "stretch");
            var buffer = new TerminalBuffer(10, 2);
            var palette = new TerminalPalette(SKColors.Black, SKColors.White, SKColors.Blue, SKColors.White);
            var bounds = new SKRect(0, 0, 120, 60);

            using (var bmp = new SKBitmap(120, 60))
            using (var canvas = new SKCanvas(bmp))
            {
                view.Draw(canvas, buffer, bounds, palette, focused: false, caret: false);
                var sample = bmp.GetPixel(60, 30);
                Assert.True(sample.Green >= 190 && sample.Red < 20, $"Expected green background image pixel, got {sample}");
            }

            // Apply an inline SkSL post-processing shader that swaps G -> R (green becomes red)
            const string swapShader = """
uniform shader iChannel0;
uniform float2 iResolution;
uniform float iTime;
half4 main(float2 coord) {
    half4 c = iChannel0.eval(coord);
    return half4(c.g, c.r, c.b, c.a);
}
""";
            Assert.True(view.SetCustomShader(swapShader));
            Assert.True(view.HasActiveCustomShader);
            Assert.Null(view.CustomShaderError);

            using (var bmp = new SKBitmap(120, 60))
            using (var canvas = new SKCanvas(bmp))
            {
                view.Draw(canvas, buffer, bounds, palette, focused: false, caret: false);
                var sample = bmp.GetPixel(60, 30);
                Assert.True(sample.Red >= 190 && sample.Green < 20, $"Expected shader-swapped red pixel, got {sample}");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FineGrainedFontAndAppearanceConfigurationRoundTripsThroughToml()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kazeterm-cfg-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "kazeterm.toml");
            var config = new TerminalConfiguration
            {
                FontFamily = "Cascadia Code NF",
                BoldFontFamily = "Consolas",
                ItalicFontFamily = "Consolas",
                BoldItalicFontFamily = "Consolas",
                FallbackFontFamilies = ["Microsoft YaHei", "Segoe UI Emoji"],
                FontFeatures = ["calt=1", "ss01=1"],
                FontLigatures = true,
                CustomBoxDrawing = true,
                LineHeight = 1.6f,
                CellWidthScale = 1.1f,
                BaselineOffset = 1.5f,
                MinimumContrast = 60f,
                BackgroundImage = "wallpaper.png",
                BackgroundImageOpacity = 0.35f,
                BackgroundImageFit = "contain",
                CustomShader = "crt.sksl",
                ShellIntegration = false
            };
            config.Save(path);

            var loaded = TerminalConfiguration.Load(path);
            Assert.Equal("Consolas", loaded.BoldFontFamily);
            Assert.Equal("Consolas", loaded.ItalicFontFamily);
            Assert.Equal("Consolas", loaded.BoldItalicFontFamily);
            Assert.Equal(["Microsoft YaHei", "Segoe UI Emoji"], loaded.FallbackFontFamilies);
            Assert.Equal(["calt=1", "ss01=1"], loaded.FontFeatures);
            Assert.True(loaded.FontLigatures);
            Assert.True(loaded.CustomBoxDrawing);
            Assert.Equal(1.6f, loaded.LineHeight, 2);
            Assert.Equal(1.1f, loaded.CellWidthScale, 2);
            Assert.Equal(1.5f, loaded.BaselineOffset, 2);
            Assert.Equal(60f, loaded.MinimumContrast, 2);
            Assert.Equal("wallpaper.png", loaded.BackgroundImage);
            Assert.Equal(0.35f, loaded.BackgroundImageOpacity, 2);
            Assert.Equal("contain", loaded.BackgroundImageFit);
            Assert.Equal("crt.sksl", loaded.CustomShader);
            Assert.False(loaded.ShellIntegration);

            // Verify TerminalView reflects custom cell width & line height
            using var view = new TerminalView(16);
            var baseWidth = view.CellWidth;
            var baseHeight = view.CellHeight;
            view.ApplyConfiguration(loaded);
            Assert.True(view.CellWidth > baseWidth);
            Assert.True(view.CellHeight > baseHeight);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
