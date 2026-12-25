# Release archive formats

- Windows releases use ZIP; Linux and macOS releases use tar.gz only. The macOS Finder bundle remains a separate tar.gz, and matching stale Unix ZIPs are removed when repackaging.
- Updated the updater to extract gzip-compressed tar with built-in .NET APIs, retaining ZIP support and rejecting unsafe paths and links. No external archive dependency is required.
- Updated packaging and updater regressions and documented the release formats.
- Validation: all nine PowerShell regressions passed; the workspace checker and `git diff --check` passed; `dotnet test Kazeterm.slnx` passed (398 tests, three opt-in native Windows tests skipped).
