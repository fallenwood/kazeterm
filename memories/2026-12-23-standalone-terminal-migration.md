# Standalone terminal migration

## Changes

- Copied the independent Silky terminal, VT, terminal UI, UI framework, workbench UI, graphics, platform, terminal tests, UI framework tests, and terminal benchmarks from `C:\workspace\silky`. Excluded generated `bin`/`obj` output and editor projects.
- Added `Kazeterm.slnx`, .NET 11 SDK pin, central NuGet versions, and runtime-aware publish targets. The application assembly and executable are `kazeterm`; copied project and namespace names remain intact for source compatibility.
- Replaced the former application workspace and tooling with the standalone .NET solution. Retained existing assets and third-party licenses.
- Replaced Cargo-based PR/release pipelines with .NET restore/build/test/NativeAOT publication, cross-platform runtime targets, Cobertura coverage, and release packaging. Added a PowerShell boundary checker and packaging script with dependency-free tests. macOS also gets a Finder bundle and a flat updater ZIP.
- Updated README, architecture, Kitty protocol, remote-control and tab-group documentation, VS Code setup, and contributor instructions. Preserved the shared Kazeterm TOML path and copied `[silky]` keys; the previous workspace JSON is not migrated.

## Validation and ablation

- `dotnet test Kazeterm.slnx --nologo`: 300 terminal tests and 7 UI framework tests passed (307 total).
- Focused baseline `dotnet test tests/Silky.Terminal.Tests/Silky.Terminal.Tests.csproj --filter 'FullyQualifiedName~TerminalLocalizationTests|FullyQualifiedName~TerminalPublishTests' --nologo`: 7 passed before adding the executable identity regression.
- `pwsh -NoProfile -File scripts/check-workspace.ps1`: passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1`: six regressions passed, including injected forbidden GUI and editor dependencies (negative controls), ZIP contents, and macOS bundle layout.
- `dotnet build Kazeterm.slnx -c Release --nologo`: passed, including benchmarks, with zero warnings/errors.
- `dotnet publish src/Silky.Terminal/Silky.Terminal.csproj -c Release -r win-arm64 --self-contained true -o artifacts/terminal-win-arm64 --nologo`: passed. NativeAOT reported Silk.NET/Tomlyn trimming and single-file dependency-model warnings; the native executable and runtime assets were produced.
- `dotnet run --project src/Silky.Terminal/Silky.Terminal.csproj --no-build -- --help`: passed and printed Kazeterm usage.
- `pwsh -NoProfile -File scripts/package-terminal.ps1 -Runtime win-arm64 -Tag wip`: passed; archive inspected for `kazeterm.exe`, GLFW, SkiaSharp, wgpu, ConPTY, and OpenConsole.
- `git -c core.safecrlf=false diff --check`: passed. The standalone solution contains only .NET projects.
- `dotnet test Kazeterm.slnx --no-build -c Release --nologo`: 300 terminal and 7 UI framework tests passed.
- `dotnet pack src/Silky.Terminal.VT/Silky.Terminal.VT.csproj -c Release --no-build --nologo`: produced `Silky.Terminal.VT.0.1.0.nupkg`.
- Linux/macOS native publication and interactive GUI smoke were not run locally.
