# Standalone terminal migration

## Changes

- Copied the independent terminal, VT, terminal UI, UI framework, workbench UI, graphics, platform, terminal tests, UI framework tests, and terminal benchmarks from the source checkout. Excluded generated `bin`/`obj` output.
- Added `Kazeterm.slnx`, .NET 11 SDK pin, central NuGet versions, and runtime-aware publish targets. The application assembly and executable are `kazeterm`; copied project and namespace names remain intact for source compatibility.
- Replaced the former application workspace and tooling with the standalone .NET solution. Retained existing assets and third-party licenses.
- Replaced Cargo-based PR/release pipelines with .NET restore/build/test/NativeAOT publication, cross-platform runtime targets, Cobertura coverage, and release packaging. Added a PowerShell boundary checker and packaging script with dependency-free tests. macOS also gets a Finder bundle and a flat updater ZIP.
- Updated README, architecture, Kitty protocol, remote-control and tab-group documentation, VS Code setup, and contributor instructions. Preserved the shared Kazeterm TOML path and copied existing terminal settings keys; the previous workspace JSON is not migrated.

## Validation and ablation

- `dotnet test Kazeterm.slnx --nologo`: 300 terminal tests and 7 UI framework tests passed (307 total).
- Focused baseline: terminal localization and publish tests (7 passed before adding the executable identity regression).
- `pwsh -NoProfile -File scripts/check-workspace.ps1`: passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1`: six regressions passed, including injected forbidden GUI dependencies (negative controls), ZIP contents, and macOS bundle layout.
- `dotnet build Kazeterm.slnx -c Release --nologo`: passed, including benchmarks, with zero warnings/errors.
- NativeAOT publication to `win-arm64` passed. It reported Silk.NET/Tomlyn trimming and single-file dependency-model warnings; the native executable and runtime assets were produced in `artifacts/terminal-win-arm64`.
- Application `--help` passed and printed Kazeterm usage.
- `pwsh -NoProfile -File scripts/package-terminal.ps1 -Runtime win-arm64 -Tag wip`: passed; archive inspected for `kazeterm.exe`, GLFW, SkiaSharp, wgpu, ConPTY, and OpenConsole.
- `git -c core.safecrlf=false diff --check`: passed. The standalone solution contains only .NET projects.
- `dotnet test Kazeterm.slnx --no-build -c Release --nologo`: 300 terminal and 7 UI framework tests passed.
- VT package generation in Release mode passed and produced the `0.1.0` package.
- Linux/macOS native publication and interactive GUI smoke were not run locally.
