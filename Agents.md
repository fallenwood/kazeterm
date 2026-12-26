# Agent Guide

## Repository

Kazeterm is a C# / .NET 11 standalone terminal in the Kaze workspace. Preserve the Kaze project and namespace names. The executable is `kazeterm`. Keep changes focused and preserve cross-platform behavior.

## Workspace layout

- `src/Kaze.Terminal`: native standalone executable, application lifecycle, controllers, and terminal settings.
- `src/Kaze.Terminal.VT`: headless VT parser, styled buffer, scrollback, shell sessions, PTYs, configuration, and protocols. This project has no GUI dependency.
- `src/Kaze.Terminal.UI`: shared Skia terminal viewport, rendering, themes, and selection.
- `src/Kaze.UI.Framework`: signals, components, layout, and embedded Lucide icons.
- `src/Kaze.Workbench.UI`: generic shell and split-pane components.
- `src/Kaze.Graphics`: Direct3D 12 and wgpu presentation backends.
- `src/Kaze.Platform`: native platform integration and input methods.
- `tests/Kaze.Terminal.Tests`: terminal, UI, and native shell tests.
- `tests/Kaze.UI.Framework.Tests`: UI reactivity and layout tests.
- `benchmarks/Kaze.Terminal.Benchmarks`: terminal scrollback benchmarks.

## Working rules

- Read the full implementation and its callers before changing shared behavior.
- Keep the headless VT project independent of Skia, Silk.NET, and application configuration UI.
- Keep project references and dependency direction explicit; run `pwsh -NoProfile -File scripts/check-workspace.ps1` after changing project boundaries.
- Manage NuGet versions centrally in `Directory.Packages.props`; do not add package versions to individual project files.
- Keep Windows and Unix code behind platform checks. Windows uses ConPTY; Linux and macOS use native PTYs.
- Keep `TerminalIds` and wire-format identifiers stable. Put user-facing text in `src/Kaze.Terminal.VT/TerminalStrings.resx` and expose it in `TerminalStrings.cs`.
- For UI state changes, invalidate rendering when required. Keep `UiRoot` and component ownership clear; use existing components and helpers.
- The standalone terminal shares the existing Kazeterm TOML settings path. Preserve unknown TOML keys and imported files when changing configuration logic. The standalone TOML section is named `kaze`; preserve compatibility with existing settings aliases.
- Keep repository scripts and their tests in PowerShell 7 (`pwsh`). Do not edit generated `bin/`, `obj/`, `artifacts/`, or `coverage/` files.
- Follow the repository formatting configuration and C# file-scoped namespaces. Preserve resource names and embedded icon paths.
- Follow `.editorconfig` and C# file-scoped namespaces. Preserve resource names and embedded icon paths.

## Build and validation

```powershell
dotnet restore Kazeterm.slnx
dotnet build Kazeterm.slnx
dotnet test Kazeterm.slnx
dotnet test tests/Kaze.Terminal.Tests/Kaze.Terminal.Tests.csproj --filter FullyQualifiedName~TerminalFeatureTests
pwsh -NoProfile -File scripts/check-workspace.ps1
pwsh -NoProfile -File scripts/test-workspace.ps1
```

Windows defaults to Direct3D 12; other platforms use wgpu. Publish the standalone application for the target runtime with `dotnet publish src/Kaze.Terminal/Kaze.Terminal.csproj -c Release -r <runtime> --self-contained true -o artifacts/terminal-<runtime>`. NativeAOT on Linux requires Clang and zlib development headers.

## After modification

1. Summarize the changes in the current iteration and save them to `memories/<YYYY-mm-dd>-<title>.md`.
2. Review `git diff` for accidental or platform-specific regressions.
3. Run the focused tests and script tests for changed areas; run `dotnet test Kazeterm.slnx` when shared behavior changes.
4. Report commands actually run and validation skipped.
