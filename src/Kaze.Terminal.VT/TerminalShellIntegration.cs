namespace Kaze.Terminal.VT;

using System.Text;

/// <summary>Semantic zone kind emitted by OSC 133 shell integration.</summary>
public enum TerminalSemanticZoneKind : byte
{
    None = 0,
    Prompt = 1,
    CommandInput = 2,
    CommandOutput = 3
}

/// <summary>A recorded OSC 133 prompt/command/output block anchored to absolute buffer line numbers.</summary>
public sealed class TerminalPromptBlock
{
    public long PromptRow { get; internal set; }
    public int PromptColumn { get; internal set; }
    public long? InputStartRow { get; internal set; }
    public int InputStartColumn { get; internal set; }
    public long? OutputStartRow { get; internal set; }
    public int OutputStartColumn { get; internal set; }
    public long? OutputEndRow { get; internal set; }
    public int OutputEndColumn { get; internal set; }
    public int? ExitCode { get; internal set; }
    public bool ClickEvents { get; internal set; }
    public string? Aid { get; internal set; }
    public bool Completed { get; internal set; }
}

/// <summary>Tracks OSC 133 A/B/C/D semantic prompt blocks and supports navigation, selection, and prompt cursor relocation.</summary>
public sealed class TerminalShellIntegrationState
{
    private const int MaxBlocks = 2048;
    private readonly List<TerminalPromptBlock> blocks = [];
    private TerminalPromptBlock? active;
    private TerminalSemanticZoneKind zone;

    public IReadOnlyList<TerminalPromptBlock> Blocks => this.blocks;
    public TerminalPromptBlock? ActiveBlock => this.active;
    public TerminalSemanticZoneKind CurrentZone => this.zone;
    public bool InPrompt => this.zone is TerminalSemanticZoneKind.Prompt or TerminalSemanticZoneKind.CommandInput;
    public bool InCommandInput => this.zone == TerminalSemanticZoneKind.CommandInput;
    public int? LastExitCode { get; private set; }

    public void HandleOsc133(string data, long absoluteRow, int column)
    {
        if (string.IsNullOrEmpty(data)) return;
        var kind = data[0];
        var options = data.Length > 2 && data[1] == ';' ? data[2..] : string.Empty;
        switch (kind)
        {
            case 'A':
                if (this.active is { Completed: false } unfinished)
                {
                    if (unfinished.OutputStartRow is not null && unfinished.OutputEndRow is null)
                    {
                        unfinished.OutputEndRow = absoluteRow;
                        unfinished.OutputEndColumn = column;
                    }
                    unfinished.Completed = true;
                }
                var block = new TerminalPromptBlock
                {
                    PromptRow = absoluteRow,
                    PromptColumn = column,
                    ClickEvents = HasOption(options, "click_events=1") || HasOption(options, "cl=m"),
                    Aid = GetOption(options, "aid")
                };
                this.blocks.Add(block);
                if (this.blocks.Count > MaxBlocks) this.blocks.RemoveRange(0, this.blocks.Count - MaxBlocks);
                this.active = block;
                this.zone = TerminalSemanticZoneKind.Prompt;
                break;

            case 'B':
                if (this.active is null)
                {
                    this.active = new TerminalPromptBlock { PromptRow = absoluteRow, PromptColumn = 0 };
                    this.blocks.Add(this.active);
                }
                this.active.InputStartRow = absoluteRow;
                this.active.InputStartColumn = column;
                this.zone = TerminalSemanticZoneKind.CommandInput;
                break;

            case 'C':
                if (this.active is not null)
                {
                    this.active.OutputStartRow = absoluteRow;
                    this.active.OutputStartColumn = column;
                }
                this.zone = TerminalSemanticZoneKind.CommandOutput;
                break;

            case 'D':
                int? exitCode = null;
                if (options.Length > 0)
                {
                    var semi = options.IndexOf(';');
                    var first = semi >= 0 ? options[..semi] : options;
                    if (int.TryParse(first, out var parsed)) exitCode = parsed;
                }
                this.LastExitCode = exitCode;
                if (this.active is not null)
                {
                    this.active.OutputEndRow = absoluteRow;
                    this.active.OutputEndColumn = column;
                    this.active.ExitCode = exitCode;
                    this.active.Completed = true;
                }
                this.zone = TerminalSemanticZoneKind.None;
                break;
        }
    }

    public void Prune(long minimumAbsoluteRow)
    {
        if (this.blocks.Count == 0) return;
        var removeCount = 0;
        while (removeCount < this.blocks.Count)
        {
            var block = this.blocks[removeCount];
            var lastRow = block.OutputEndRow ?? block.OutputStartRow ?? block.InputStartRow ?? block.PromptRow;
            if (lastRow >= minimumAbsoluteRow) break;
            removeCount++;
        }
        if (removeCount > 0)
        {
            if (this.active is not null && this.blocks.IndexOf(this.active) < removeCount) this.active = null;
            this.blocks.RemoveRange(0, removeCount);
        }
    }

    internal void Reflow(Func<long, int, (long Row, int Column)> position)
    {
        foreach (var block in this.blocks)
        {
            (block.PromptRow, block.PromptColumn) = position(block.PromptRow, block.PromptColumn);
            if (block.InputStartRow is { } input) (block.InputStartRow, block.InputStartColumn) = position(input, block.InputStartColumn);
            if (block.OutputStartRow is { } start) (block.OutputStartRow, block.OutputStartColumn) = position(start, block.OutputStartColumn);
            if (block.OutputEndRow is { } end) (block.OutputEndRow, block.OutputEndColumn) = position(end, block.OutputEndColumn);
        }
    }

    public void Reset()
    {
        this.blocks.Clear();
        this.active = null;
        this.zone = TerminalSemanticZoneKind.None;
        this.LastExitCode = null;
    }

    /// <summary>Returns the absolute row of the previous prompt strictly above <paramref name="currentTopAbsoluteRow"/>.</summary>
    public long? FindPreviousPromptRow(long currentTopAbsoluteRow)
    {
        for (var i = this.blocks.Count - 1; i >= 0; i--)
        {
            if (this.blocks[i].PromptRow < currentTopAbsoluteRow) return this.blocks[i].PromptRow;
        }
        return null;
    }

    /// <summary>Returns the absolute row of the next prompt strictly below <paramref name="currentTopAbsoluteRow"/>.</summary>
    public long? FindNextPromptRow(long currentTopAbsoluteRow)
    {
        for (var i = 0; i < this.blocks.Count; i++)
        {
            if (this.blocks[i].PromptRow > currentTopAbsoluteRow) return this.blocks[i].PromptRow;
        }
        return null;
    }

    /// <summary>Returns the most recent block that has command output (preferring the last completed block, or active output).</summary>
    public TerminalPromptBlock? FindLastOutputBlock()
    {
        for (var i = this.blocks.Count - 1; i >= 0; i--)
        {
            var block = this.blocks[i];
            if (block.OutputStartRow is not null) return block;
        }
        return null;
    }

    private static bool HasOption(string options, string flag)
    {
        if (string.IsNullOrEmpty(options)) return false;
        foreach (var part in options.Split(';'))
            if (part.Equals(flag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string? GetOption(string options, string key)
    {
        if (string.IsNullOrEmpty(options)) return null;
        var prefix = key + "=";
        foreach (var part in options.Split(';'))
            if (part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return part[prefix.Length..];
        return null;
    }
}

/// <summary>Built-in Shell Integration scripts and automatic launch injection for bash, zsh, fish, elvish, and PowerShell.</summary>
public static class TerminalShellIntegration
{
    public const string DisableEnvVar = "KAZETERM_SHELL_INTEGRATION_DISABLED";

    public static string? DetectShellKind(string? shellPath)
    {
        if (string.IsNullOrWhiteSpace(shellPath)) return null;
        var name = Path.GetFileNameWithoutExtension(shellPath.Replace('\\', '/')).ToLowerInvariant();
        return name switch
        {
            "bash" => "bash",
            "zsh" => "zsh",
            "fish" => "fish",
            "elvish" => "elvish",
            "pwsh" or "powershell" => "pwsh",
            _ => null
        };
    }

    public static string GetScript(string shellKind) => (shellKind.ToLowerInvariant() switch
    {
        "bash" => BashScript,
        "zsh" => ZshScript,
        "fish" => FishScript,
        "elvish" => ElvishScript,
        "pwsh" => PwshScript,
        _ => string.Empty
    }).ReplaceLineEndings("\n");

    /// <summary>
    /// Prepares arguments and environment variables to automatically inject shell integration
    /// without breaking custom user commands or non-interactive flags.
    /// </summary>
    public static (string[] Arguments, Dictionary<string, string> Environment) PrepareLaunch(
        string shellPath,
        string[] arguments,
        IReadOnlyDictionary<string, string>? baseEnvironment,
        bool enabled,
        string? integrationDirectory = null)
    {
        var env = baseEnvironment is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(baseEnvironment, StringComparer.Ordinal);
        env["TERM_PROGRAM"] = "kazeterm";
        env["KAZETERM_RESOURCES_DIR"] = integrationDirectory ?? DefaultIntegrationDirectory;

        if (!enabled || (env.TryGetValue(DisableEnvVar, out var disabled) && disabled is "1" or "true"))
            return (arguments, env);

        var kind = DetectShellKind(shellPath);
        if (kind is null) return (arguments, env);

        var dir = integrationDirectory ?? DefaultIntegrationDirectory;
        try
        {
            EnsureScriptsMaterialized(dir);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (arguments, env);
        }

        // Only inject for interactive launches (skip -c / -Command / -File / script paths).
        if (!IsInteractiveLaunch(kind, arguments)) return (arguments, env);

        return kind switch
        {
            "bash" => PrepareBash(arguments, env, dir),
            "zsh" => PrepareZsh(arguments, env, dir),
            "fish" => PrepareFish(arguments, env, dir),
            "elvish" => PrepareElvish(arguments, env, dir),
            "pwsh" => PreparePwsh(arguments, env, dir),
            _ => (arguments, env)
        };
    }

    public static string DefaultIntegrationDirectory => OperatingSystem.IsWindows()
        ? Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "kazeterm", "shell-integration")
        : Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), ".config", "kazeterm", "shell-integration");

    public static void EnsureScriptsMaterialized(string directory)
    {
        Directory.CreateDirectory(directory);
        WriteIfChanged(Path.Combine(directory, "kazeterm.terminfo"), TerminalTerminfo.Source);
        WriteIfChanged(Path.Combine(directory, "bash.sh"), GetScript("bash"));
        var zshDir = Path.Combine(directory, "zsh");
        Directory.CreateDirectory(zshDir);
        WriteIfChanged(Path.Combine(zshDir, ".zshenv"), ZshEnvWrapper.ReplaceLineEndings("\n"));
        WriteIfChanged(Path.Combine(zshDir, "kazeterm.zsh"), GetScript("zsh"));
        var fishDir = Path.Combine(directory, "fish", "vendor_conf.d");
        Directory.CreateDirectory(fishDir);
        WriteIfChanged(Path.Combine(fishDir, "kazeterm-shell-integration.fish"), GetScript("fish"));
        var elvishDir = Path.Combine(directory, "elvish", "lib");
        Directory.CreateDirectory(elvishDir);
        WriteIfChanged(Path.Combine(elvishDir, "kazeterm.elv"), GetScript("elvish"));
        WriteIfChanged(Path.Combine(directory, "pwsh.ps1"), GetScript("pwsh"));
    }

    private static bool IsInteractiveLaunch(string kind, string[] arguments)
    {
        foreach (var arg in arguments)
        {
            if (kind == "pwsh")
            {
                if (arg.Equals("-Command", StringComparison.OrdinalIgnoreCase)
                    || arg.Equals("-c", StringComparison.OrdinalIgnoreCase)
                    || arg.Equals("-File", StringComparison.OrdinalIgnoreCase)
                    || arg.Equals("-f", StringComparison.OrdinalIgnoreCase)
                    || arg.Equals("-EncodedCommand", StringComparison.OrdinalIgnoreCase)
                    || arg.Equals("-NoProfile", StringComparison.OrdinalIgnoreCase)
                    || arg.Equals("-NoExit", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            else
            {
                if (arg is "-c" or "--command" or "-e" or "--rcfile" or "--init-file" or "--norc" or "--noprofile" or "-f")
                    return false;
                if (!arg.StartsWith('-')) return false;
            }
        }
        return true;
    }

    private static (string[] Arguments, Dictionary<string, string> Environment) PrepareBash(string[] arguments, Dictionary<string, string> env, string dir)
    {
        var script = Path.Combine(dir, "bash.sh").Replace('\\', '/');
        env["KAZETERM_SHELL_INTEGRATION"] = "bash";
        // For login shells (-l / --login), pass ENV or --rcfile; --rcfile is cleanest for interactive bash.
        if (arguments.Any(a => a is "-l" or "--login"))
        {
            env["KAZETERM_BASH_LOGIN"] = "1";
        }
        var filtered = arguments.Where(a => a is not ("-l" or "--login")).ToList();
        var next = new List<string>(filtered.Count + 2) { "--rcfile", script };
        next.AddRange(filtered);
        return (next.ToArray(), env);
    }

    private static (string[] Arguments, Dictionary<string, string> Environment) PrepareZsh(string[] arguments, Dictionary<string, string> env, string dir)
    {
        var zshDir = Path.Combine(dir, "zsh");
        if (env.TryGetValue("ZDOTDIR", out var existing) && !string.IsNullOrEmpty(existing))
            env["KAZETERM_ORIG_ZDOTDIR"] = existing;
        else if (System.Environment.GetEnvironmentVariable("ZDOTDIR") is { Length: > 0 } sysZdot)
            env["KAZETERM_ORIG_ZDOTDIR"] = sysZdot;
        env["ZDOTDIR"] = zshDir;
        env["KAZETERM_SHELL_INTEGRATION"] = "zsh";
        return (arguments, env);
    }

    private static (string[] Arguments, Dictionary<string, string> Environment) PrepareFish(string[] arguments, Dictionary<string, string> env, string dir)
    {
        var fishRoot = Path.Combine(dir, "fish");
        var existing = env.TryGetValue("XDG_DATA_DIRS", out var val) ? val : System.Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
        env["XDG_DATA_DIRS"] = string.IsNullOrEmpty(existing) ? fishRoot + ":/usr/local/share:/usr/share" : fishRoot + ":" + existing;
        env["KAZETERM_SHELL_INTEGRATION"] = "fish";
        return (arguments, env);
    }

    private static (string[] Arguments, Dictionary<string, string> Environment) PrepareElvish(string[] arguments, Dictionary<string, string> env, string dir)
    {
        var elvishRoot = Path.Combine(dir, "elvish");
        var existing = env.TryGetValue("XDG_DATA_DIRS", out var val) ? val : System.Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
        env["XDG_DATA_DIRS"] = string.IsNullOrEmpty(existing) ? elvishRoot + ":/usr/local/share:/usr/share" : elvishRoot + ":" + existing;
        env["KAZETERM_SHELL_INTEGRATION"] = "elvish";
        return (arguments, env);
    }

    private static (string[] Arguments, Dictionary<string, string> Environment) PreparePwsh(string[] arguments, Dictionary<string, string> env, string dir)
    {
        var script = Path.Combine(dir, "pwsh.ps1");
        env["KAZETERM_SHELL_INTEGRATION"] = "pwsh";
        var next = new List<string>(arguments.Length + 3);
        next.AddRange(arguments);
        next.Add("-NoExit");
        next.Add("-Command");
        next.Add($". '{script.Replace("'", "''")}'");
        return (next.ToArray(), env);
    }

    private static void WriteIfChanged(string path, string content)
    {
        content = content.ReplaceLineEndings("\n");
        if (File.Exists(path) && string.Equals(File.ReadAllText(path), content, StringComparison.Ordinal)) return;
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    private const string BashScript = """
# Kazeterm shell integration for bash (v3)
if [ -n "$KAZETERM_BASH_LOGIN" ]; then
  unset KAZETERM_BASH_LOGIN
  [ -r /etc/profile ] && . /etc/profile
  if [ -r "$HOME/.bash_profile" ]; then . "$HOME/.bash_profile"
  elif [ -r "$HOME/.bash_login" ]; then . "$HOME/.bash_login"
  elif [ -r "$HOME/.profile" ]; then . "$HOME/.profile"
  fi
else
  [ -r /etc/bash.bashrc ] && . /etc/bash.bashrc
  [ -r "$HOME/.bashrc" ] && . "$HOME/.bashrc"
fi

if [ -z "$KAZETERM_BASH_INTEGRATED" ]; then
  KAZETERM_BASH_INTEGRATED=1
  __kazeterm_in_cmd=0

  __kazeterm_osc7() {
    local pwd_uri="${PWD// /%20}"
    printf '\e]7;file://%s%s\e\\' "${HOSTNAME:-localhost}" "$pwd_uri"
  }

  __kazeterm_preexec() {
    if [ "$__kazeterm_in_cmd" = "0" ]; then
      __kazeterm_in_cmd=1
      printf '\e]133;C\e\\'
    fi
  }

  __kazeterm_precmd() {
    local rc=$?
    if [ "$__kazeterm_in_cmd" = "1" ]; then
      printf '\e]133;D;%s\e\\' "$rc"
      __kazeterm_in_cmd=0
    fi
    __kazeterm_osc7
    printf '\e]133;A;click_events=1\e\\'
  }

  # Wrap ssh/sudo to auto-sync Kazeterm terminfo on remote hosts (or fall back cleanly to xterm-256color)
  if ! declare -F ssh >/dev/null 2>&1 && ! alias ssh >/dev/null 2>&1; then
    function ssh {
      local ti="${KAZETERM_RESOURCES_DIR}/kazeterm.terminfo"
      if [ "${TERM:-}" = "xterm-kazeterm" ] && [ -r "$ti" ] && [ -z "${KAZETERM_SSH_NO_SYNC:-}" ]; then
        command ssh "$@"
      else
        TERM=xterm-256color command ssh "$@"
      fi
    }
  fi
  if ! declare -F sudo >/dev/null 2>&1 && ! alias sudo >/dev/null 2>&1; then
    function sudo { command sudo TERM="${TERM:-xterm-256color}" TERMINFO_DIRS="${TERMINFO_DIRS:-}" "$@"; }
  fi

  trap '__kazeterm_preexec' DEBUG
  if [ -n "$PROMPT_COMMAND" ]; then
    PROMPT_COMMAND="__kazeterm_precmd; $PROMPT_COMMAND"
  else
    PROMPT_COMMAND="__kazeterm_precmd"
  fi
  PS1="${PS1}\[\e]133;B\e\\\]"
fi
""";

    private const string ZshEnvWrapper = """
# Kazeterm zsh bootstrap
if [ -n "$KAZETERM_ORIG_ZDOTDIR" ]; then
  ZDOTDIR="$KAZETERM_ORIG_ZDOTDIR"
  unset KAZETERM_ORIG_ZDOTDIR
else
  unset ZDOTDIR
fi
[ -r "${ZDOTDIR:-$HOME}/.zshenv" ] && . "${ZDOTDIR:-$HOME}/.zshenv"
if [[ -o interactive ]] && [ -r "${KAZETERM_RESOURCES_DIR}/zsh/kazeterm.zsh" ]; then
  . "${KAZETERM_RESOURCES_DIR}/zsh/kazeterm.zsh"
fi
""";

    private const string ZshScript = """
# Kazeterm shell integration for zsh (v2)
if [ -z "$KAZETERM_ZSH_INTEGRATED" ]; then
  KAZETERM_ZSH_INTEGRATED=1
  autoload -Uz add-zsh-hook

  __kazeterm_precmd() {
    local rc=$?
    if [ -n "$__kazeterm_cmd_started" ]; then
      printf '\e]133;D;%s\e\\' "$rc"
      unset __kazeterm_cmd_started
    fi
    printf '\e]7;file://%s%s\e\\' "${HOST:-localhost}" "${PWD// /%20}"
    printf '\e]133;A;click_events=1\e\\'
  }

  __kazeterm_preexec() {
    __kazeterm_cmd_started=1
    printf '\e]133;C\e\\'
  }

  add-zsh-hook precmd __kazeterm_precmd
  add-zsh-hook preexec __kazeterm_preexec
  PROMPT="${PROMPT}%{\e]133;B\e\\%}"

  if ! whence -w ssh | grep -q function; then
    ssh() {
      local ti="${KAZETERM_RESOURCES_DIR}/kazeterm.terminfo"
      if [ "${TERM:-}" = "xterm-kazeterm" ] && [ -r "$ti" ] && [ -z "${KAZETERM_SSH_NO_SYNC:-}" ]; then
        command ssh "$@"
      else
        TERM=xterm-256color command ssh "$@"
      fi
    }
  fi
  if ! whence -w sudo | grep -q function; then
    sudo() { command sudo TERM="${TERM:-xterm-256color}" TERMINFO_DIRS="${TERMINFO_DIRS:-}" "$@"; }
  fi
fi
""";

    private const string FishScript = """
# Kazeterm shell integration for fish (v2)
status is-interactive; or exit
if not set -q __kazeterm_integrated
  set -g __kazeterm_integrated 1

  function __kazeterm_precmd --on-event fish_prompt
    set -l rc $status
    if set -q __kazeterm_in_cmd
      printf '\e]133;D;%d\e\\' $rc
      set -e __kazeterm_in_cmd
    end
    printf '\e]7;file://%s%s\e\\' (hostname) (string replace -a ' ' '%20' -- $PWD)
    printf '\e]133;A;click_events=1\e\\'
  end

  function __kazeterm_preexec --on-event fish_preexec
    set -g __kazeterm_in_cmd 1
    printf '\e]133;C\e\\'
  end

  function __kazeterm_post_prompt --on-event fish_postexec
    printf '\e]133;B\e\\'
  end
end
""";

    private const string ElvishScript = """
# Kazeterm shell integration for elvish (v2)
set edit:before-readline = (conj $edit:before-readline {
  printf "\e]7;file://localhost%s\e\\" $pwd
  printf "\e]133;A;click_events=1\e\\"
})
set edit:after-readline = (conj $edit:after-readline {|_|
  printf "\e]133;C\e\\"
})
set edit:after-command = (conj $edit:after-command {|m|
  var rc = 0
  if (not (eq $m[error] $nil)) { set rc = 1 }
  printf "\e]133;D;%d\e\\" $rc
})
""";

    private const string PwshScript = """
# Kazeterm shell integration for PowerShell (v2)
if (-not $global:__KazetermIntegrated) {
    $global:__KazetermIntegrated = $true
    $global:__KazetermOrigPrompt = $function:prompt
    $global:__KazetermInCmd = $false

    function global:prompt {
        $lastSuccess = $?
        $rc = if ($lastSuccess) { 0 } elseif ($null -ne $global:LASTEXITCODE -and $global:LASTEXITCODE -ne 0) { $global:LASTEXITCODE } else { 1 }
        $esc = [string][char]27
        $end = [string][char]7
        $out = ""
        if ($global:__KazetermInCmd) {
            $out += "$esc]133;D;$rc$end"
        }
        $global:__KazetermInCmd = $true
        $path = $executionContext.SessionState.Path.CurrentLocation.ProviderPath
        if ($path) {
            $uri = [System.UriBuilder]::new([System.Uri]::new($path)).Uri.AbsoluteUri
            $out += "$esc]7;$uri$end"
        }
        $out += "$esc]133;A;click_events=1$end"
        $inner = if ($global:__KazetermOrigPrompt) { & $global:__KazetermOrigPrompt } else { "PS $($executionContext.SessionState.Path.CurrentLocation)> " }
        return "$out$inner$esc]133;B$end"
    }
}
""";
}
