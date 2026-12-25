# Exclude debug symbols from release packages

- Filter debug symbol files and dSYM directories from the temporary packaging stage before ZIP, tar, and Finder bundle creation; leave the publish input unchanged.
- Preserve native runtime assets and similarly named non-symbol files.
- Added cross-platform packaging regression fixtures for managed PDBs, native debug files, and dSYM bundles. Ablation: disabling the filter made the Windows and macOS packaging regressions fail as expected; restored the filter afterward.
- Checked an existing Windows ARM64 NativeAOT publish input that contains PDBs: the release ZIP excludes them while retaining native assets and leaves the input unchanged.
- Validation: 315 Release tests, six PowerShell workspace/packaging regressions, workspace boundaries, and git diff --check passed. The VT NuGet package also contains no debug symbols.
