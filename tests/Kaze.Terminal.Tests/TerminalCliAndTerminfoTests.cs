namespace Kaze.Terminal.Tests;

using Kaze.Terminal;
using Kaze.Terminal.VT;
using Xunit;

public sealed class TerminalCliAndTerminfoTests
{
    [Fact]
    public void ExecuteFlagPassesCommandAndRemainingArgumentsVerbatim()
    {
        LaunchOptions? captured = null;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var code = Program.RunCli(
            ["--working-directory", "/tmp/demo", "--backend=wgpu", "-e", "pwsh", "-NoProfile", "-Command", "echo hello"],
            options => captured = options,
            stdout,
            stderr);

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, stderr.ToString());
        Assert.NotNull(captured);
        Assert.Equal("pwsh", captured!.Shell);
        Assert.NotNull(captured.CommandArguments);
        Assert.Equal(["-NoProfile", "-Command", "echo hello"], captured.CommandArguments!);
        Assert.Equal("/tmp/demo", captured.Directory);
        Assert.Equal("wgpu", captured.Backend);
        Assert.False(captured.Restore);
    }

    [Fact]
    public void RootCommandParsesStandardLaunchOptionsAndHelp()
    {
        LaunchOptions? captured = null;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var code = Program.RunCli(
            ["--shell", "bash", "--profile", "Dev", "--no-restore", "--backend=d3d12"],
            options => captured = options,
            stdout,
            stderr);

        Assert.Equal(0, code);
        Assert.NotNull(captured);
        Assert.Equal("bash", captured!.Shell);
        Assert.Null(captured.CommandArguments);
        Assert.Equal("Dev", captured.Profile);
        Assert.Equal("d3d12", captured.Backend);
        Assert.False(captured.Restore);

        // Help output via ConsoleAppFramework
        using var helpOut = new StringWriter();
        using var helpErr = new StringWriter();
        var helpCode = Program.RunCli(["--help"], _ => throw new InvalidOperationException("GUI should not start for --help"), helpOut, helpErr);
        Assert.Equal(0, helpCode);
        var helpText = helpOut.ToString();
        Assert.Contains("+list-fonts", helpText);
        Assert.Contains("+list-themes", helpText);
        Assert.Contains("+show-config", helpText);
        Assert.Contains("+validate-config", helpText);
        Assert.Contains("+ssh-terminfo", helpText);
    }

    [Fact]
    public void DiagnosticSubcommandsListFontsThemesAndShowValidateConfig()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kazeterm-cli-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // +list-fonts
            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var code = Program.RunCli(["+list-fonts", "--filter", "Cascadia"], _ => { }, stdout, stderr);
                Assert.Equal(0, code);
                Assert.Contains("Cascadia Code NF", stdout.ToString());
            }

            // +list-themes
            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var code = Program.RunCli(["+list-themes"], _ => { }, stdout, stderr);
                Assert.Equal(0, code);
                Assert.Contains("one-dark", stdout.ToString());
                Assert.Contains("kanagawa", stdout.ToString());
            }

            // +show-config & +validate-config (valid TOML)
            var validConfig = Path.Combine(tempDir, "valid.toml");
            var cfg = new TerminalConfiguration { FontSize = 22, LineHeight = 1.6f };
            cfg.Save(validConfig);

            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var code = Program.RunCli(["+show-config", "--config", validConfig], _ => { }, stdout, stderr);
                Assert.Equal(0, code);
                Assert.Contains("font.size = 22", stdout.ToString());
                Assert.Contains("font.line_height = 1.6", stdout.ToString());
            }

            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var code = Program.RunCli(["+validate-config", "--config", validConfig], _ => { }, stdout, stderr);
                Assert.Equal(0, code);
                Assert.Contains("OK:", stdout.ToString());
            }

            // +validate-config (invalid TOML returns non-zero)
            var brokenConfig = Path.Combine(tempDir, "broken.toml");
            File.WriteAllText(brokenConfig, "[font\nsize = nope");
            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var code = Program.RunCli(["+validate-config", "--config", brokenConfig], _ => { }, stdout, stderr);
                Assert.NotEqual(0, code);
                Assert.Contains("INVALID:", stderr.ToString());
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void TerminfoSubcommandAndWindowsEnvironmentExposeCapabilities()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kazeterm-ti-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            // +ssh-terminfo --print
            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var code = Program.RunCli(["+ssh-terminfo", "--print"], _ => { }, stdout, stderr);
                Assert.Equal(0, code);
                var text = stdout.ToString();
                Assert.Contains("xterm-kazeterm", text);
                Assert.Contains("Sync=", text);
                Assert.Contains("Smulx=", text);
                Assert.Contains("Setulc=", text);
            }

            // +ssh-terminfo --print-command
            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var code = Program.RunCli(["+ssh-terminfo", "--print-command"], _ => { }, stdout, stderr);
                Assert.Equal(0, code);
                Assert.Contains("tic -x -o ~/.terminfo -", stdout.ToString());
            }

            // +ssh-terminfo --install-local
            using (var stdout = new StringWriter())
            using (var stderr = new StringWriter())
            {
                var code = Program.RunCli(["+ssh-terminfo", "--install-local", tempDir], _ => { }, stdout, stderr);
                Assert.Equal(0, code);
                Assert.True(File.Exists(Path.Combine(tempDir, "kazeterm.terminfo")));
            }

            // WindowsPseudoTerminal injects TERM, COLORTERM, and TERM_PROGRAM defaults
            var block = new string(WindowsPseudoTerminal.BuildEnvironment(null));
            var entries = block.Split('\0', StringSplitOptions.RemoveEmptyEntries);
            Assert.Contains(entries, entry => entry.StartsWith("TERM=", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(entries, entry => entry.Equals("COLORTERM=truecolor", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(entries, entry => entry.Equals("TERM_PROGRAM=kazeterm", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
