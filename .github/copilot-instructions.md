# Copilot Instructions for Kazeterm

Kazeterm is a standalone C# / .NET 11 terminal. The Kaze project and namespace names are canonical; the application assembly and executable are `kazeterm`.

## Commands

```powershell
dotnet restore Kazeterm.slnx
dotnet build Kazeterm.slnx
dotnet test Kazeterm.slnx
dotnet run --project src/Kaze.Terminal/Kaze.Terminal.csproj
pwsh -NoProfile -File scripts/check-workspace.ps1
pwsh -NoProfile -File scripts/test-workspace.ps1
```

Run focused terminal tests with `dotnet test tests/Kaze.Terminal.Tests/Kaze.Terminal.Tests.csproj --filter FullyQualifiedName~TerminalFeatureTests`. Package versions are centralized in `Directory.Packages.props`. Build and publish in `Release` for NativeAOT; use the target runtime and the packaging script described in the README.

## Architecture

- `Kaze.Terminal` owns native window lifecycle and controllers; it is the only composition root.
- `Kaze.Terminal.VT` is headless. It owns terminal sessions, PTYs, parser and protocols, scrollback, configuration and remote control. It must not reference GUI packages or editor projects.
- `Kaze.Terminal.UI` draws the terminal and shared controls with SkiaSharp.
- `Kaze.Graphics` provides D3D12 and wgpu backends; `Kaze.Platform` provides native platform services.
- `Kaze.UI.Framework` provides signals and retained components; `Kaze.Workbench.UI` provides generic shell and split layouts.

Keep user-facing strings in `src/Kaze.Terminal.VT/TerminalStrings.resx` and `TerminalStrings.cs`. Preserve stable `TerminalIds` and wire protocol names. The application reads Kazeterm TOML, and `[kaze]` is canonical; the legacy `[silky]` section is still accepted. Do not edit generated output directories. Repository scripts and tests use PowerShell 7. See `Agents.md` and `docs/architecture.md` for full guidance.
