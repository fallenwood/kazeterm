# Linux desktop and shell fixes

## Changes

- Added Linux StatusNotifierItem registration and tray activation, restoring the most recently focused window and falling back to the primary window. The service publishes a Kazeterm icon and tooltip and is optional when no tray host is present.
- Kept Kazeterm's custom title bar and controls on Linux/Wayland, including COSMIC, while adding compositor-native dragging and edge resizing for the custom bar without server-side decorations. X11 keeps the existing drag behavior. Updated the Linux desktop entry for startup notifications and documented launcher installation.
- Normalized generated shell scripts and terminfo source to LF, repaired stale CRLF installations, and used BEL terminators in PowerShell semantic markers.
- Preserved user-defined Bash `sudo`/`ssh` aliases and functions instead of colliding with interactive alias expansion; guarded wrappers and used Bash's `function` declaration syntax.
- Advertised `xterm-256color` to Unix shells so nested PowerShell inherits a .NET/PSReadLine-recognized terminal and redraws history predictions without repeating text. The extended Kazeterm terminfo remains available explicitly and for remote installation.
- Added Linux session-bus tray and restoration tests, native COSMIC decoration/application-identity tests, stale CRLF/Bash syntax tests, and a real PowerShell 7 history-prediction test. Updated the Unix PTY assertion to account for local terminfo availability.

## Validation

- Focused Linux desktop, shell integration, and terminfo tests: 32 passed, 4 Windows-only tests skipped.
- `dotnet test Kazeterm.slnx --no-restore --nologo -v:q --logger 'console;verbosity=normal'`: 534 terminal tests and 9 UI framework tests passed; 5 Windows-native tests skipped. One unrelated CJK rendering performance test failed on this Linux host (`LastDrawRunFlushes` was 0; `fc-match 'Noto Sans CJK SC'` resolves to Noto Sans, not a CJK font).
- `pwsh -NoProfile -File scripts/check-workspace.ps1`: passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1`: 11 passed.
- `git diff --check`: passed.
- A live COSMIC Wayland trace confirmed `set_app_id("kazeterm")`. The session bus exposed `org.kde.StatusNotifierWatcher`; live D-Bus registration, property retrieval, and activation passed. Manual dock pinning and clicking the graphical tray icon were not exercised.
- Reproduced the additional Bash report with the user's `sudo` alias: `bash -n` passed but interactive sourcing failed. Added tests for aliases, existing functions, and clean shells.
- After the Bash fix, `dotnet test Kazeterm.slnx --no-restore --nologo -v:q --logger 'console;verbosity=normal'`: 537 terminal and 9 UI framework tests passed; 5 Windows-native tests skipped. The same unrelated CJK rendering performance test failed on this Linux host. Both workspace scripts passed again (11 script tests), as did `git diff --check`.
- Added real `Bash -> pwsh -NoLogo -NoProfile` PTY coverage with PSReadLine history prediction, plus the direct-PowerShell equivalent. The nested test confirms Bash advertises `xterm-256color` and PowerShell redraws `ex`/`i`/`t` as a single `exit`. The latest full suite passed 538 terminal and 9 UI tests, skipped 5 Windows-native tests, and had the same unrelated CJK rendering failure; both workspace scripts and `git diff --check` passed again.
- Restored the hidden window border and custom controls after the compositor title bar was reported as unwanted. Added a real Wayland test for client-side decoration mode (`set_mode(1)`), application identity, seat/pointer registration and the GLFW xdg toplevel, plus a headless custom title-bar drag/control regression.
- Focused native, title-bar, and input tests: 173 passed, 4 Windows-only skipped. The full solution again passed 538 terminal tests and 9 UI framework tests, skipped 5, and failed only the unrelated CJK rendering performance test (`LastDrawRunFlushes` 0 instead of 1–2). The workspace checker, 11 PowerShell script tests, and `git diff --check` passed. A real COSMIC drag gesture was not exercised manually.
- Fixed a Wayland startup abort (`listener function for opcode 0 of wl_pointer is NULL`) by providing non-null callbacks for every pointer event, including enter/leave/motion/frame/axis, while retaining the button callback for drag serials. The native window test verifies the complete callback table on COSMIC.
- The exact `dotnet run --project ./src/Kaze.Terminal` startup was verified on COSMIC: it rendered frames and stayed alive until a six-second timeout, without listener errors. Focused tests passed 173 with 4 Windows-only skips; the full suite again had 538 terminal and 9 UI tests pass, 5 skip, and the same unrelated CJK failure. Workspace checker, 11 script tests, and `git diff --check` passed.
