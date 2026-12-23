# Windows workflow coverage check

- Fixed the workspace regression that did not recognize the coverage steps on Windows CRLF checkouts. The regex now accepts LF and CRLF and optional trailing whitespace.
- The workflow regression now checks the build matrix and coverage conditions with both LF and CRLF for CI and PR. The workflows did not change.
- Validation: all 7 PowerShell regressions and the workspace checker passed. An ablation check showed the original regex found 2 conditions with LF and 0 with CRLF; the fixed regex found 2 with each. `git diff --check` passed.
- `dotnet build Kazeterm.slnx` succeeded with 0 warnings and 0 errors. `dotnet test Kazeterm.slnx` had 327 passes and 1 failure in `WindowsTaskbarRestoreReturnsAMaximizedWindowToItsOriginalMonitor(glfw: True)`. The failure also occurred when rerun separately: expected work area `(0, 0, 1664, 1061)`, actual `(0, 0, 2496, 1592)`. No native window code changed.
