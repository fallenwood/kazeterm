# Zig for Windows cross-builds

- Added pinned `mlugg/setup-zig` v2.2.1 and Zig 0.17.1 to CI and PR. Only Linux and macOS matrix entries install and verify Zig; native Windows entries are unchanged.
- NativeAOT publication now passes `-p:UseExternalZig=true` only for Unix targets so `Fallenwood.PublishAotCross` uses the installed compiler instead of its bundled toolchain.
- Updated the README and added a PowerShell regression for setup, version pinning and agreement, verification, step order, and the external-toolchain flag. The new regression failed before the workflow changes and passed afterward.
- Validation: all 8 PowerShell regressions and the workspace boundary checker passed; `git diff --check` passed. PyYAML parsed and checked both workflows. `dotnet build Kazeterm.slnx --no-restore` succeeded with 0 warnings and 0 errors. The Zig 0.17.1 Windows ARM64 archive and setup action commit were confirmed via their public APIs.
- The actionlint download attempts timed out, and GitHub-hosted Windows ARM64 cross-publishing was not run locally.
