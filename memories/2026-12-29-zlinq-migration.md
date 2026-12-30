# 2026-12-29: Replace System.Linq with Cysharp ZLinq

## Summary
Introduced Cysharp `ZLinq` (`1.6.1`) and `ZLinq.DropInGenerator` (`1.6.1`) across the source projects that use LINQ (`Kaze.Terminal.VT`, `Kaze.Terminal.UI`, `Kaze.UI.Framework`, `Kaze.Terminal`) and removed implicit `System.Linq` imports in those projects.

## Changes
- `Directory.Packages.props`: Added central package versions for `ZLinq` (`1.6.1`) and `ZLinq.DropInGenerator` (`1.6.1`).
- `src/Kaze.Terminal.VT/Kaze.Terminal.VT.csproj`, `src/Kaze.Terminal.UI/Kaze.Terminal.UI.csproj`, `src/Kaze.UI.Framework/Kaze.UI.Framework.csproj`, `src/Kaze.Terminal/Kaze.Terminal.csproj`:
  - Referenced `ZLinq` and `ZLinq.DropInGenerator` (`PrivateAssets="all"`).
  - Added `<Using Remove="System.Linq" />` to prevent `System.Linq` fallback and eliminate extension-method ambiguities.
- `src/Kaze.Terminal.VT/ZLinqDropIn.cs`, `src/Kaze.Terminal.UI/ZLinqDropIn.cs`, `src/Kaze.UI.Framework/ZLinqDropIn.cs`, `src/Kaze.Terminal/ZLinqDropIn.cs`:
  - Added isolated per-project generated namespaces (`ZLinq.Kaze.<Project>`) with `DropInGenerateTypes.Everything` and project-local `global using` so `InternalsVisibleTo` does not leak ambiguous extensions into `Kaze.Terminal.Tests` or downstream assemblies.
- Source adaptations for `ValueEnumerable` (`ref struct`) semantics:
  - `src/Kaze.Terminal.VT/WindowsPseudoTerminal.cs`: Replaced `string.Concat(...)` on `ValueEnumerable` with `.JoinToString("")`.
  - `src/Kaze.Terminal.VT/TerminalKazeConfiguration.cs`: Replaced `Enumerable.Empty<string>()` with `System.Array.Empty<string>()`, resolved array `SequenceEqual` ambiguity with `.AsSpan().SequenceEqual(...)`, and avoided `ValueEnumerator` across `yield return` boundaries.
  - `src/Kaze.Terminal/Components/TerminalServices.cs`: Changed internal `Profiles` property to `IReadOnlyList<TerminalProfile>` materialized with `.ToArray()`.
  - `src/Kaze.Terminal/Components/TerminalUiState.cs`: Replaced `Enumerable.Range(0, 16)` with `ValueEnumerable.Range(0, 16)`.

## Verification
- `dotnet build Kazeterm.slnx`: 0 warnings, 0 errors.
- `dotnet build Kazeterm.slnx -c Release`: 0 warnings, 0 errors.
- `dotnet test Kazeterm.slnx`: `Kaze.UI.Framework.Tests` 9/9 passed; `Kaze.Terminal.Tests` 437 passed, 4 skipped (0 failed).
- `pwsh -NoProfile -File scripts/check-workspace.ps1`: Passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1`: All 9 workspace/packaging tests passed.
- `dotnet run -c Release --no-build --project benchmarks/Kaze.Terminal.Benchmarks -- --performance` and `--memory`: Completed cleanly with no regression.
- `git diff --check`: Clean.
