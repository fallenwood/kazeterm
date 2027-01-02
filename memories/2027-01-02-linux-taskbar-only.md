# Linux taskbar-only icon

## Changes

- Removed the Linux StatusNotifierItem registration and tray activation so Kazeterm no longer adds a separate icon to the right-hand system tray. Window application identity, native icon, dock launcher, and normal focus handling remain in place.
- Removed the D-Bus dependency from the application; kept it in the test project for a real Linux session-bus regression test that checks a running native window does not register a tray item.
- Updated the README to describe the dock/taskbar without advertising a tray entry.

## Validation

- Focused Linux taskbar, application icon, native window chrome, and focus tests: 27 passed, 4 Windows-only tests skipped.
- The live Linux taskbar regression independently passed against the running native Wayland window and session bus.
- `dotnet test Kazeterm.slnx --no-restore --nologo -v:q --logger 'console;verbosity=normal'`: 537 terminal tests and 9 UI tests passed; 5 Windows-only tests skipped. The known unrelated CJK rendering performance test failed because `LastDrawRunFlushes` was 0 rather than 1–2 (`fc-match 'Noto Sans CJK SC'` resolves to Noto Sans on this host).
- `pwsh -NoProfile -File scripts/check-workspace.ps1`: passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1`: 11 passed.
- `git diff --check`: passed.
