# Windows notification sender

- Replaced the `powershell.exe`/`System.Windows.Forms.NotifyIcon` subprocess with an in-process Windows Shell tray notification tied to the owning Kazeterm HWND; it uses the executable's application icon and keeps the supplied title and message.
- Added temporary tray-icon cleanup, bounded Unicode-safe text, and a localized Windows shell failure message. Linux and macOS notification commands remain unchanged.
- Documented the notification triggers and Windows sender; added fake-shell regressions and an opt-in native Windows test.
- Validation: `dotnet test Kazeterm.slnx` (405 passed, 4 native tests skipped); the focused Windows tests with `KAZE_TEST_NATIVE_WINDOWS=1` passed all 6 tests. `pwsh -NoProfile -File scripts/check-workspace.ps1` and `pwsh -NoProfile -File scripts/test-workspace.ps1` passed (9 script tests). `git diff --check` passed. A native probe confirmed Kazeterm's executable icon ID 32512 exists.
- Ablation: temporarily disabled the application-icon flag in the tray balloon; the targeted assertion failed as expected (expected 4, got 0). Restored the flag and reran the solution and native focused tests successfully.
