namespace Kaze.Terminal;

using System.Globalization;
using System.Text;
using ConsoleAppFramework;
using Kaze.Rendering;
using Kaze.Terminal.UI;
using Kaze.Terminal.VT;
using Silk.NET.Input.Glfw;
using Silk.NET.Windowing.Glfw;

internal static class Program
{
    private static int Main(string[] args)
    {
        return RunCli(args, LaunchGui, Console.Out, Console.Error);
    }

    internal static int RunCli(string[] args, Action<LaunchOptions> launchGui, TextWriter stdout, TextWriter stderr)
    {
        var (normalized, execCommand, execArgs) = PreprocessArgs(args);
        var exitCode = 0;

        ConsoleApp.Log = message => stdout.WriteLine(message);
        ConsoleApp.LogError = message =>
        {
            stderr.WriteLine(message);
            exitCode = 1;
        };

        var app = ConsoleApp.Create();

        // Root command: launch GUI or send remote control request.
        app.Add("", (
            string? shell = null,
            string? workingDirectory = null,
            string? backend = null,
            string? profile = null,
            string? config = null,
            bool noRestore = false,
            string? remote = null,
            string? command = null,
            string? target = null,
            string? text = null) =>
        {
            if (remote is not null)
            {
                if (command is null)
                {
                    stderr.WriteLine(TerminalStrings.RemoteCommandRequired);
                    exitCode = 1;
                    return;
                }
                if (command == "events")
                    TerminalRemoteControl.StreamEvents(remote, stdout.WriteLine, CancellationToken.None).GetAwaiter().GetResult();
                else
                    stdout.WriteLine(TerminalRemoteControl.Send(remote, new TerminalRemoteRequest { Command = command, Target = target, Text = text }).GetAwaiter().GetResult());
                return;
            }

            var options = new LaunchOptions
            {
                Shell = execCommand ?? shell,
                CommandArguments = execCommand is not null ? execArgs : null,
                Directory = workingDirectory,
                Backend = backend,
                Profile = profile,
                Config = config,
                Restore = !noRestore && execCommand is null
            };
            launchGui(options);
        });

        // Diagnostic subcommands (Ghostty '+' style and standard subcommand aliases).
        app.Add("+list-fonts|list-fonts", (string? filter = null) =>
        {
            var fonts = TerminalFontOptions.Installed();
            var matched = string.IsNullOrWhiteSpace(filter) ? fonts : TerminalFontOptions.Filter(fonts, filter);
            foreach (var font in matched) stdout.WriteLine(font);
        });

        app.Add("+list-themes|list-themes", () =>
        {
            foreach (var theme in TerminalThemes.All)
                stdout.WriteLine($"{theme.Id,-18} {theme.Name}");
        });

        app.Add("+show-config|show-config", (string? config = null, bool defaultValues = false) =>
        {
            var loaded = defaultValues ? new TerminalConfiguration() : TerminalConfiguration.Load(config);
            stdout.Write(FormatConfiguration(loaded));
        });

        app.Add("+validate-config|validate-config", (string? config = null) =>
        {
            var path = config ?? TerminalConfiguration.ConfigurationPath;
            try
            {
                if (config is not null && !File.Exists(path))
                {
                    stderr.WriteLine(TerminalStrings.ConfigurationFileMissing(path));
                    exitCode = 1;
                    return;
                }
                var loaded = TerminalConfiguration.Load(path);
                loaded.Normalize();
                stdout.WriteLine($"OK: {path}");
            }
            catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
            {
                stderr.WriteLine($"INVALID: {exception.Message}");
                exitCode = 1;
            }
        });

        app.Add("+ssh-terminfo|ssh-terminfo", (
            [Argument] string? destination = null,
            bool print = false,
            bool printCommand = false,
            string? installLocal = null) =>
        {
            if (print)
            {
                stdout.Write(TerminalTerminfo.Source);
                return;
            }
            if (printCommand)
            {
                stdout.WriteLine(TerminalTerminfo.BuildRemoteInstallCommand());
                return;
            }
            if (!string.IsNullOrWhiteSpace(installLocal))
            {
                var path = TerminalTerminfo.EnsureSourceMaterialized(installLocal);
                var compiled = TerminalTerminfo.TryCompileLocal(installLocal);
                stdout.WriteLine(compiled ? $"Installed compiled terminfo to {installLocal}" : $"Wrote terminfo source to {path}");
                return;
            }
            if (string.IsNullOrWhiteSpace(destination))
            {
                stdout.Write(TerminalTerminfo.Source);
                return;
            }
            var (success, output) = TerminalTerminfo.SyncOverSsh(destination);
            if (!string.IsNullOrEmpty(output)) (success ? stdout : stderr).WriteLine(output);
            if (success) stdout.WriteLine($"Synced {TerminalTerminfo.TermName} terminfo to {destination}.");
            else exitCode = 1;
        });

        var previousExitCode = Environment.ExitCode;
        Environment.ExitCode = 0;
        try
        {
            app.Run(normalized);
            if (Environment.ExitCode != 0 && exitCode == 0) exitCode = Environment.ExitCode;
        }
        finally
        {
            Environment.ExitCode = previousExitCode;
        }
        return exitCode;
    }

    /// <summary>
    /// Extracts <c>-e &lt;cmd&gt; [args...]</c> / <c>--execute &lt;cmd&gt; [args...]</c> (capturing all remaining
    /// tokens verbatim as command arguments) and expands <c>--option=value</c> for ConsoleAppFramework compatibility.
    /// </summary>
    internal static (string[] NormalizedArgs, string? ExecCommand, string[] ExecArguments) PreprocessArgs(string[] args)
    {
        var normalized = new List<string>(args.Length);
        string? execCommand = null;
        string[] execArgs = [];

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg is "-e" or "--execute")
            {
                if (i + 1 >= args.Length)
                {
                    normalized.Add(arg);
                    break;
                }
                execCommand = args[i + 1];
                execArgs = i + 2 < args.Length ? args[(i + 2)..] : [];
                break;
            }
            if (arg.StartsWith("--", StringComparison.Ordinal) && arg.IndexOf('=') is var eq and > 2)
            {
                normalized.Add(arg[..eq]);
                normalized.Add(arg[(eq + 1)..]);
                continue;
            }
            normalized.Add(arg);
        }

        return (normalized.ToArray(), execCommand, execArgs);
    }

    internal static string FormatConfiguration(TerminalConfiguration config)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"theme = \"{config.Theme}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"ui_style = \"{config.UiStyle}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"font.family = \"{config.FontFamily}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"font.size = {config.FontSize:G}");
        if (config.BoldFontFamily is not null) sb.AppendLine(CultureInfo.InvariantCulture, $"font.bold_family = \"{config.BoldFontFamily}\"");
        if (config.ItalicFontFamily is not null) sb.AppendLine(CultureInfo.InvariantCulture, $"font.italic_family = \"{config.ItalicFontFamily}\"");
        if (config.BoldItalicFontFamily is not null) sb.AppendLine(CultureInfo.InvariantCulture, $"font.bold_italic_family = \"{config.BoldItalicFontFamily}\"");
        if (config.FallbackFontFamilies.Count > 0) sb.AppendLine($"font.fallback = [{string.Join(", ", config.FallbackFontFamilies.Select(f => $"\"{f}\""))}]");
        if (config.FontFeatures.Count > 0) sb.AppendLine($"font.features = [{string.Join(", ", config.FontFeatures.Select(f => $"\"{f}\""))}]");
        sb.AppendLine(CultureInfo.InvariantCulture, $"font.ligatures = {config.FontLigatures.ToString().ToLowerInvariant()}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"font.custom_box_drawing = {config.CustomBoxDrawing.ToString().ToLowerInvariant()}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"font.line_height = {config.LineHeight:G}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"font.cell_width = {config.CellWidthScale:G}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"font.baseline = {config.BaselineOffset:G}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"colors.minimum_contrast = {config.MinimumContrast:G}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"colors.bold_as_bright = {config.BoldAsBright.ToString().ToLowerInvariant()}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"cursor.shape = \"{config.Cursor}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"cursor.blink = {config.BlinkingCursor.ToString().ToLowerInvariant()}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"terminal.scrollback_lines = {config.Scrollback}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"terminal.scrollback_mode = \"{config.ScrollbackMode}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"terminal.shell_integration = {config.ShellIntegration.ToString().ToLowerInvariant()}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"appearance.background_opacity = {config.BackgroundOpacity:G}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"appearance.background_blur = {config.BackgroundBlur.ToString().ToLowerInvariant()}");
        if (config.BackgroundImage is not null) sb.AppendLine(CultureInfo.InvariantCulture, $"appearance.background_image = \"{config.BackgroundImage}\"");
        if (config.CustomShader is not null) sb.AppendLine(CultureInfo.InvariantCulture, $"appearance.custom_shader = \"{config.CustomShader}\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"window.width = {config.Width}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"window.height = {config.Height}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"window.restore_workspace = {config.RestoreWorkspace.ToString().ToLowerInvariant()}");
        return sb.ToString();
    }

    private static void LaunchGui(LaunchOptions options)
    {
        GlfwWindowing.RegisterPlatform();
        GlfwInput.RegisterPlatform();
        NativeWindowChrome.ConfigureLinuxPlatform();
        using var application = new Application(options);
        application.Run();
    }
}

internal sealed class LaunchOptions
{
    public string? Shell { get; set; }
    public string[]? CommandArguments { get; set; }
    public string? Directory { get; set; }
    public string? Backend { get; set; }
    public string? Profile { get; set; }
    public string? Config { get; set; }
    public bool Restore { get; set; } = true;

    internal GraphicsBackend ResolveBackend(string? environment, bool windows)
        => GraphicsBackendOptions.Resolve(this.Backend ?? environment, windows, TerminalStrings.InvalidRenderingBackend, TerminalStrings.UnsupportedRenderingBackend);
}
