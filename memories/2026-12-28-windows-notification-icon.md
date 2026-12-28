# Windows notification icon duplication

- Removed the explicit balloon icon flag so Windows does not draw the Kazeterm application icon again inside the notification; retained the application icon for shell attribution.
- Marked the temporary tray icon hidden, so it does not add a second visible Kazeterm icon to the taskbar while a notification is pending; retained temporary cleanup and notification title/message.
- Updated fake-shell tests to assert that adding and modifying notifications hides the tray icon and requests no balloon icon; the opt-in Windows shell API test still passes.
- Validation: `dotnet test Kazeterm.slnx` (405 passed, 4 opt-in tests skipped); Windows notification tests with `KAZE_TEST_NATIVE_WINDOWS=1` (6 passed); workspace check and 9 script regressions passed; `git diff --check` passed.
- Ablation: temporarily requested the explicit balloon icon again; the focused regression failed as expected (expected 0, got 4). Restored the no-balloon-icon flag and reran tests successfully.
