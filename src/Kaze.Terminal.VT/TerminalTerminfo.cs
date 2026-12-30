namespace Kaze.Terminal.VT;

using System.Diagnostics;
using System.Text;

/// <summary>
/// Built-in Kazeterm terminfo definition (<c>xterm-kazeterm</c> / <c>kazeterm</c>) and
/// automatic local/SSH terminfo installation helpers.
/// </summary>
public static class TerminalTerminfo
{
    public const string TermName = "xterm-kazeterm";
    public const string FallbackTermName = "xterm-256color";
    public const string ColorTerm = "truecolor";
    public const string TermProgram = "kazeterm";

    /// <summary>
    /// Standard terminfo source describing Kazeterm's full capabilities:
    /// xterm-256color base + 24-bit RGB (`RGB`/`Tc`/`setrgbf`/`setrgbb`), styled underlines
    /// (`Smulx`/`Setulc`), synchronized output (`Sync`), overline (`smol`/`rmol`), OSC 52 (`Ms`),
    /// Kitty keyboard &amp; bracketed paste, and DECSCUSR cursor shapes (`Ss`/`Se`).
    /// </summary>
    public const string Source = """
xterm-kazeterm|kazeterm|Kazeterm standalone terminal emulator,
    use=xterm-256color,
    RGB,
    Tc,
    Sync=\E[?2026%?%p1%{1}%-%tl%eh%;,
    Smulx=\E[4:%p1%dm,
    Setulc=\E[58:2::%p1%{65536}%/%d:%p1%{256}%/%{255}%&%d:%p1%{255}%&%d%;m,
    ol#0,
    Ss=\E[%p1%d q,
    Se=\E[2 q,
    Ms=\E]52;%p1%s;%p2%s\E\\,
    Cs=\E]12;%p1%s\E\\,
    Cr=\E]112\E\\,
    BD=\E[?2004l,
    BE=\E[?2004h,
    PS=\E[200~,
    PE=\E[201~,
    sitm=\E[3m,
    ritm=\E[23m,
    smxx=\E[9m,
    rmxx=\E[29m,
    dim=\E[2m,
    blink=\E[5m,
""";

    public static string DefaultTerminfoDirectory => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "kazeterm", "terminfo")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "kazeterm", "terminfo");

    /// <summary>Materializes the <c>kazeterm.terminfo</c> source file on disk and returns its path.</summary>
    public static string EnsureSourceMaterialized(string? directory = null)
    {
        var dir = directory ?? DefaultTerminfoDirectory;
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "kazeterm.terminfo");
        if (!File.Exists(path) || !string.Equals(File.ReadAllText(path), Source, StringComparison.Ordinal))
            File.WriteAllText(path, Source, new UTF8Encoding(false));
        return path;
    }

    /// <summary>
    /// Compiles <c>kazeterm.terminfo</c> into <paramref name="directory"/> using <c>tic</c> if available on Unix.
    /// Returns true if the compiled entry already exists or compilation succeeded.
    /// </summary>
    public static bool TryCompileLocal(string? directory = null)
    {
        var dir = directory ?? DefaultTerminfoDirectory;
        var sourcePath = EnsureSourceMaterialized(dir);
        if (HasCompiledEntry(dir)) return true;
        if (OperatingSystem.IsWindows()) return false;
        try
        {
            var info = new ProcessStartInfo("tic")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            info.ArgumentList.Add("-x");
            info.ArgumentList.Add("-o");
            info.ArgumentList.Add(dir);
            info.ArgumentList.Add(sourcePath);
            using var proc = Process.Start(info);
            if (proc is null) return false;
            proc.WaitForExit(3000);
            return proc.ExitCode == 0 && HasCompiledEntry(dir);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    public static bool HasCompiledEntry(string directory)
    {
        // Standard Unix terminfo subdir is first character ('x' for xterm-kazeterm) or hex ('78' on macOS).
        return File.Exists(Path.Combine(directory, "x", TermName))
            || File.Exists(Path.Combine(directory, "78", TermName));
    }

    /// <summary>
    /// Builds the remote shell command string that installs Kazeterm's terminfo on a remote SSH host
    /// via <c>tic -x -</c> (idempotent; skips work if already installed).
    /// </summary>
    public static string BuildRemoteInstallCommand()
    {
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(Source));
        return $"if ! infocmp {TermName} >/dev/null 2>&1; then mkdir -p ~/.terminfo && printf '%s' '{encoded}' | base64 -d | tic -x -o ~/.terminfo -; fi";
    }

    /// <summary>
    /// Synchronizes Kazeterm's terminfo to an SSH target (e.g. <c>user@host</c>) using the local <c>ssh</c> binary.
    /// </summary>
    public static (bool Success, string Output) SyncOverSsh(string destination, IReadOnlyList<string>? extraSshArgs = null)
    {
        if (string.IsNullOrWhiteSpace(destination))
            return (false, "SSH destination is required.");
        try
        {
            var info = new ProcessStartInfo("ssh")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            if (extraSshArgs is not null)
            {
                foreach (var arg in extraSshArgs) info.ArgumentList.Add(arg);
            }
            info.ArgumentList.Add(destination);
            info.ArgumentList.Add("mkdir -p ~/.terminfo && tic -x -o ~/.terminfo -");
            using var process = Process.Start(info);
            if (process is null) return (false, "Failed to start ssh.");
            process.StandardInput.Write(Source);
            process.StandardInput.Close();
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            var combined = (stdout + (stderr.Length > 0 ? (stdout.Length > 0 ? "\n" : "") + stderr : "")).Trim();
            return (process.ExitCode == 0, combined);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return (false, exception.Message);
        }
    }
}
