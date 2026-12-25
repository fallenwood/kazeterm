# Windows-only build pipeline

- Removed Linux and macOS runners from PR and release workflows; all Linux and macOS targets now cross-build on Windows ARM64.
- Kept native Windows x64 and ARM64 builds, and moved coverage to the single Windows x64 matrix entry.
- Added a PowerShell regression that verifies both workflow matrices use only Windows hosts and put every Unix target on Windows ARM64.
- Validation: all 328 .NET tests and seven PowerShell regressions passed; workspace boundaries, diff checks, and YAML matrix parsing passed. Windows ARM64 runners were not available locally.
