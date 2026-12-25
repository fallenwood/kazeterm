# Linux packages cross-built from Windows ARM64

- Added Windows ARM64 CI and PR matrix entries for `linux-x64` and `linux-arm64`, while retaining native Linux verification jobs and avoiding duplicate release uploads.
- PRs now package and upload Windows cross-built Linux and macOS targets.
- Linux ZIP and tar packaging now explicitly preserve executable permissions on Windows as well as native hosts; script fixtures cover both Linux architectures and native asset paths.
- Validation: all 328 .NET tests and six PowerShell regressions passed; workspace boundaries, git diff checks, and both workflow matrices passed. Linux ARM64 cross-published from Linux x64 and packaged; Linux x64 native publish also succeeded. Windows ARM64 was unavailable locally.
