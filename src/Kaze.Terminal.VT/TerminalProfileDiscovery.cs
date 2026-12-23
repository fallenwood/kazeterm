namespace Kaze.Terminal.VT;

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

public static class TerminalProfileDiscovery
{
    public static IEnumerable<TerminalProfile> Ssh(string? path = null, string? shell = null)
    {
        path ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config");
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) yield break;
        var ssh = shell ?? Find("ssh") ?? (OperatingSystem.IsWindows() ? @"C:\Windows\System32\OpenSSH\ssh.exe" : "/usr/bin/ssh");
        if (shell is null && !File.Exists(ssh)) yield break;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targets = new List<(string Name, string? User, string? Port)>();
        var visited = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var names = Array.Empty<string>(); string? user = null; string? port = null;
        void Flush()
        {
            foreach (var name in names)
            {
                if (name.IndexOfAny(['*', '?', '!']) >= 0 || !seen.Add(name)) continue;
                targets.Add((name, user, port));
            }
        }
        void Read(string file)
        {
            file = Path.GetFullPath(file);
            if (!visited.Add(file) || !File.Exists(file)) return;
            foreach (var line in File.ReadLines(file))
            {
                var match = Regex.Match(line, @"^\s*([A-Za-z][A-Za-z0-9]*)(?:\s*=\s*|\s+)(.*)$");
                if (!match.Success) continue;
                var directive = match.Groups[1].Value;
                var values = Tokens(match.Groups[2].Value);
                if (values.Count == 0) continue;
                if (directive.Equals("Host", StringComparison.OrdinalIgnoreCase))
                {
                    Flush(); names = values.ToArray(); user = port = null;
                }
                else if (directive.Equals("Match", StringComparison.OrdinalIgnoreCase))
                {
                    Flush(); names = []; user = port = null;
                }
                else if (directive.Equals("Include", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var pattern in values) foreach (var included in Includes(pattern, Path.GetDirectoryName(path)!)) Read(included);
                }
                else if (directive.Equals("User", StringComparison.OrdinalIgnoreCase)) user = values[0];
                else if (directive.Equals("Port", StringComparison.OrdinalIgnoreCase)) port = values[0];
            }
        }
        Read(path);
        Flush();
        foreach (var target in targets)
        {
            var args = new List<string>();
            if (target.Port is not null) { args.Add("-p"); args.Add(target.Port); }
            args.Add(target.User is null ? target.Name : target.User + "@" + target.Name);
            yield return new TerminalProfile { Name = "SSH " + target.Name, Shell = ssh, Arguments = args };
        }
    }

    private static List<string> Tokens(string value)
    {
        var tokens = new List<string>();
        var token = new StringBuilder();
        var quote = '\0';
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (character == '\\' && index + 1 < value.Length) { token.Append(value[++index]); continue; }
            if (quote != '\0')
            {
                if (character == quote) quote = '\0';
                else token.Append(character);
            }
            else if (character is '"' or '\'') quote = character;
            else if (character == '#') break;
            else if (char.IsWhiteSpace(character))
            {
                if (token.Length > 0) { tokens.Add(token.ToString()); token.Clear(); }
            }
            else token.Append(character);
        }
        if (token.Length > 0) tokens.Add(token.ToString());
        return tokens;
    }

    private static IEnumerable<string> Includes(string pattern, string directory)
    {
        if (pattern.StartsWith("~/", StringComparison.Ordinal)) pattern = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), pattern[2..]);
        if (!Path.IsPathRooted(pattern)) pattern = Path.Combine(directory, pattern);
        var root = Path.GetPathRoot(pattern)!;
        var parts = pattern[root.Length..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return Expand(root, 0);

        IEnumerable<string> Expand(string current, int index)
        {
            if (index == parts.Length) yield break;
            var part = parts[index];
            if (part == "**")
            {
                if (index + 1 == parts.Length)
                {
                    if (Directory.Exists(current)) foreach (var file in Directory.EnumerateFiles(current, "*", SearchOption.AllDirectories)) yield return file;
                }
                else
                {
                    foreach (var file in Expand(current, index + 1)) yield return file;
                    if (Directory.Exists(current)) foreach (var child in Directory.EnumerateDirectories(current)) foreach (var file in Expand(child, index)) yield return file;
                }
            }
            else if (index + 1 == parts.Length)
            {
                if (part.IndexOfAny(['*', '?']) < 0) { var file = Path.Combine(current, part); if (File.Exists(file)) yield return file; }
                else if (Directory.Exists(current)) foreach (var file in Directory.EnumerateFiles(current, part)) yield return file;
            }
            else if (part.IndexOfAny(['*', '?']) < 0)
            {
                foreach (var file in Expand(Path.Combine(current, part), index + 1)) yield return file;
            }
            else if (Directory.Exists(current)) foreach (var child in Directory.EnumerateDirectories(current, part)) foreach (var file in Expand(child, index + 1)) yield return file;
        }
    }

    public static async Task<IReadOnlyList<TerminalProfile>> Containers(CancellationToken cancellation = default)
    {
        var result = new List<TerminalProfile>();
        foreach (var engine in new[] { "docker", "podman" })
        {
            if (Find(engine) is not { } executable) continue;
            try
            {
                var start = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                foreach (var argument in new[] { "ps", "--format", "{{.Names}}" }) start.ArgumentList.Add(argument);
                using var process = Process.Start(start);
                if (process is null) continue;
                var output = process.StandardOutput.ReadToEndAsync(cancellation);
                var error = process.StandardError.ReadToEndAsync(cancellation);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                deadline.CancelAfter(TimeSpan.FromSeconds(2));
                try { await process.WaitForExitAsync(deadline.Token); }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { if (!process.HasExited) process.Kill(true); continue; }
                if (process.ExitCode != 0) continue;
                await error;
                foreach (var line in (await output).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (Regex.IsMatch(line, @"^[A-Za-z0-9][A-Za-z0-9_.-]*$")) result.Add(new TerminalProfile { Name = engine + " " + line, Shell = executable, Arguments = ["exec", "-it", line, "/bin/sh"] });
                }
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException) { continue; }
        }
        return result;
    }

    public static string? Find(string name)
    {
        if (Path.IsPathRooted(name)) return File.Exists(name) ? name : null;
        var extensions = OperatingSystem.IsWindows() ? new[] { ".exe", ".cmd", ".bat", "" } : new[] { "" };
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        foreach (var extension in extensions)
        {
            var candidate = Path.Combine(directory, name + extension);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
