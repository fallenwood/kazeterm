# 2026-12-29: Cysharp ConsoleAppFramework CLI, Diagnostic Subcommands, and Terminfo Toolchain

## Summary
Introduced Cysharp `ConsoleAppFramework` (v5.8.1, source-generated, zero-reflection, NativeAOT-compatible) in `src/Kaze.Terminal`, added `-e <cmd> [args...]` arbitrary command launch, Ghostty-style diagnostic subcommands, and Kazeterm's dedicated `xterm-kazeterm` terminfo with local compilation and SSH synchronization.

## Changes
- **Dependencies (`Directory.Packages.props`, `src/Kaze.Terminal/Kaze.Terminal.csproj`)**:
  - Added central package version `ConsoleAppFramework` `5.8.1` and referenced it with `PrivateAssets="all"` in `Kaze.Terminal`.
- **CLI & Diagnostic Subcommands (`src/Kaze.Terminal/Program.cs`, `Application.cs`, `TerminalSessionController.cs`)**:
  - Rewrote CLI parsing with `ConsoleApp.Create()` (`ConsoleAppFramework`).
  - Added `-e` / `--execute <cmd> [args...]` preprocessing that captures the command and all trailing arguments verbatim into `LaunchOptions.Shell` and `LaunchOptions.CommandArguments`, disables workspace restoration for command launches, and forwards arguments through `TerminalSessionController.NewTab()`.
  - Added Ghostty-compatible diagnostic subcommands (and non-`+` aliases):
    - `+list-fonts` / `list-fonts` (`--filter`)
    - `+list-themes` / `list-themes`
    - `+show-config` / `show-config` (`--config`, `--default-values`)
    - `+validate-config` / `validate-config` (`--config`)
    - `+ssh-terminfo` / `ssh-terminfo` (`[destination]`, `--print`, `--print-command`, `--install-local`)
  - Preserved all existing flags (`--shell`, `--working-directory`, `--backend`, `--profile`, `--config`, `--no-restore`, `--remote`, `--command`, `--target`, `--text`, `--help`) and `--option=value` syntax.
- **Dedicated Terminfo & PTY Environment (`src/Kaze.Terminal.VT/TerminalTerminfo.cs`, `WindowsPseudoTerminal.cs`, `UnixPseudoTerminal.cs`, `TerminalShellIntegration.cs`)**:
  - Added `TerminalTerminfo` defining `xterm-kazeterm` (inheriting `xterm-256color` + `RGB`, `Tc`, `Sync` DEC 2026, `Smulx`/`Setulc` styled/colored underlines, `Ss`/`Se` DECSCUSR, `Ms` OSC 52, bracketed paste, italic/strikethrough/dim/blink).
  - Added `EnsureSourceMaterialized`, `TryCompileLocal` (`tic -x -o`), `BuildRemoteInstallCommand`, and `SyncOverSsh`.
  - Updated `WindowsPseudoTerminal.BuildEnvironment` to always inject `TERM=xterm-256color`, `COLORTERM=truecolor`, and `TERM_PROGRAM=kazeterm` when unset.
  - Updated `UnixPseudoTerminal` to compile/use `xterm-kazeterm` via `TERMINFO_DIRS` when `tic` succeeds, falling back seamlessly to `xterm-256color`, and updated shell integration `ssh`/`sudo` wrappers.
- **Tests (`tests/Kaze.Terminal.Tests/TerminalCliAndTerminfoTests.cs`)**:
  - Added 4 tests verifying `-e` verbatim argument forwarding, root options & `--help`, `+list-fonts` / `+list-themes` / `+show-config` / `+validate-config`, `+ssh-terminfo` modes, and `WindowsPseudoTerminal.BuildEnvironment` defaults.

## Verification
- `dotnet build Kazeterm.slnx` and `dotnet build Kazeterm.slnx -c Release`: 0 warnings, 0 errors.
- `dotnet test Kazeterm.slnx`: `Kaze.UI.Framework.Tests` 9/9 passed; `Kaze.Terminal.Tests` 460 passed, 4 skipped, 0 failed.
- `pwsh -NoProfile -File scripts/check-workspace.ps1` and `scripts/test-workspace.ps1`: All boundary checks and 9 regression tests passed.
- `git diff --check`: Clean.
