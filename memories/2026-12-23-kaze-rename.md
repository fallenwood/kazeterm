# Kaze rename and compatibility

- Renamed the copied standalone terminal projects, paths, namespaces, resources, scripts, and documentation to Kaze. The executable and shared configuration path remain `kazeterm` / `kazeterm.toml`.
- Made `[kaze]` canonical. The legacy settings table is read, canonical fields win within one file, imports retain their existing priority, and explicit saves migrate known fields while retaining unknown keys and their comments. Window-size auto-saves do not migrate the section.
- Kept legacy environment variables as fallbacks, kept explicit remote names, changed the remote default to `kaze-terminal`, and added a read fallback for an existing workspace from the previous application-data directory when the Kaze workspace is absent. Wire-format identifiers remain stable.
- Added focused tests for config precedence and save migration, workspace fallback, environment fallback, project assembly names, and the remote default.
- Ablation: disabled legacy TOML recognition temporarily. Two alias tests failed as expected and the canonical shared-config test passed; restored the alias afterward.
- Validation: solution tests passed in Debug and Release (311 tests each); Debug and Release builds, VT package, and win-arm64 NativeAOT publish succeeded; scripts/check-workspace.ps1 and scripts/test-workspace.ps1 passed (six script regressions); git diff --check passed. NativeAOT emitted existing Silk.NET/Tomlyn trimming warnings. Linux/macOS publication and interactive GUI were not validated on this host.
