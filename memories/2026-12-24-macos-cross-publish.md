# macOS cross-publish from Windows

- Fixed Windows argument forwarding for the generated macOS SDK: its path no longer ends in a separator before a closing quote, and framework/library flags use separate quoted arguments. This prevents the Zig wrapper from losing the target and invoking the Windows linker.
- Updated CI and PR to use their installed Zig 0.17.1 for Unix cross-publishes, and aligned the README. Added regression coverage for workflow toolchain selection and Windows PowerShell argument forwarding.
- Validation: both macOS architectures cross-published from Windows ARM64 with Zig 0.17.1; all 328 solution tests, nine PowerShell regressions, and the workspace checker passed. Packaging and Mach-O architecture/deployment-target inspection were run for both outputs. The macOS binaries were not executed on a macOS host.
