# macOS NativeAOT cross publishing

- Added `Fallenwood.PublishAotCross` 0.6.0 centrally for the standalone terminal on non-macOS hosts. Native macOS builds retain Xcode because this package version does not detect that host.
- Added Windows x64 CI jobs for `osx-x64` and `osx-arm64`; retained the native macOS ARM64 verification job without duplicate release uploads. Pull requests package and upload both Windows cross-built outputs.
- Added generated minimal linker stubs for macOS frameworks and Swift libraries, disabled unavailable symbol stripping only for cross builds, and preserved the .NET macOS 14 deployment target. An Apple SDK is not copied.
- Updated packaging to preserve executable permissions in macOS ZIP and tar archives on Windows and to include a checked-in Finder icon fallback. Covered Intel and ARM64 packages and native linker stub generation in tests.
- Validation: solution restore and all 328 .NET tests passed; six PowerShell workspace/packaging regressions and the workspace checker passed. Linux cross-publishes and packages for `osx-x64` and `osx-arm64` succeeded; Mach-O architecture and deployment target 14.0 were inspected. Windows and macOS hosts were not available locally.
