namespace Kaze.Terminal;

using Silk.NET.Windowing;
using Silk.NET.Windowing.Glfw;
using Silk.NET.Input.Glfw;
using Kaze.Rendering;
using Kaze.Terminal.VT;

internal static class Program
{
    private static void Main(string[] args)
    {
        if (args.Contains("--help"))
        {
            Console.WriteLine(TerminalStrings.HelpDescription);
            Console.WriteLine(TerminalStrings.HelpUsage);
            return;
        }
        var options = new LaunchOptions();
        string? remote = null; string? command = null; string? target = null; string? text = null;
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (argument == "--no-restore") { options.Restore = false; continue; }
            if (argument.StartsWith("--backend=", StringComparison.Ordinal)) { options.Backend = argument["--backend=".Length..]; continue; }
            if (index + 1 >= args.Length) throw new ArgumentException(TerminalStrings.IncompleteOption(argument));
            switch (argument)
            {
                case "--shell": options.Shell = args[++index]; break;
                case "--working-directory": options.Directory = args[++index]; break;
                case "--backend": options.Backend = args[++index]; break;
                case "--profile": options.Profile = args[++index]; break;
                case "--config": options.Config = args[++index]; break;
                case "--remote": remote = args[++index]; break;
                case "--command": command = args[++index]; break;
                case "--target": target = args[++index]; break;
                case "--text": text = args[++index]; break;
                default: throw new ArgumentException(TerminalStrings.UnknownOption(argument));
            }
        }
        if (remote is not null)
        {
            if (command is null) throw new ArgumentException(TerminalStrings.RemoteCommandRequired);
            if (command == "events") TerminalRemoteControl.StreamEvents(remote, Console.WriteLine, CancellationToken.None).GetAwaiter().GetResult();
            else Console.WriteLine(TerminalRemoteControl.Send(remote, new TerminalRemoteRequest { Command = command, Target = target, Text = text }).GetAwaiter().GetResult());
            return;
        }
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
    public string? Directory { get; set; }
    public string? Backend { get; set; }
    public string? Profile { get; set; }
    public string? Config { get; set; }
    public bool Restore { get; set; } = true;

    internal GraphicsBackend ResolveBackend(string? environment, bool windows)
        => GraphicsBackendOptions.Resolve(this.Backend ?? environment, windows, TerminalStrings.InvalidRenderingBackend, TerminalStrings.UnsupportedRenderingBackend);
}
