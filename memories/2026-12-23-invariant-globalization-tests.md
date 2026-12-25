# Invariant globalization and Linux test fixes

- Enabled invariant globalization across the solution in `Directory.Build.props`; the localization test uses invariant culture when enabled and still checks French fallback when normal globalization is available.
- Replaced managed `forkpty` child execution with native `posix_spawnp` and PTY file actions to prevent the multithreaded Linux test host from crashing. Added a test for controlling-terminal access, working directory, environment, and terminal size.
- Kept Unix remote-control sockets below platform path limits when the temporary directory or username is long. Normalized shell path separators for profile grouping on Linux and widened the compact settings action so its label fits.
- Validation: `dotnet test Kazeterm.slnx` passed (312 terminal tests and 7 UI framework tests); `pwsh -NoProfile -File scripts/check-workspace.ps1` and `pwsh -NoProfile -File scripts/test-workspace.ps1` passed (six script regressions).
