# Auto-close tab on shell exit

- Added `TerminalSession.HasExited` and `TerminalLayout.Exited` to track pane shell exits across tab creation, splits, workspace restore, and cross-window tab transfers without missing fast-exiting shells.
- Aligned `UnixPseudoTerminal` with `WindowsPseudoTerminal` so disposing a running session does not raise `Exited`.
- Marshaled `TerminalLayout.Exited` onto `Application.actions` and handled it via `TerminalSessionController.CloseExitedPane`:
  - Closes only the exited pane when a tab has split panes, and closes the tab when its final pane exits (including pinned tabs).
  - Closes the window immediately without confirmation when the last tab exits and `CloseOnLastTab` is enabled, or opens a fresh tab when `CloseOnLastTab` is disabled.
  - Clears active tab drag state, rename overlay, and tab context menu targeting the closed tab, and completes immediate close cleanup after `ProcessActions()` in `TerminalWindowManager.Run()`.
- Updated `src/Kaze.Terminal.VT/README.md` and added regression tests in `tests/Kaze.Terminal.Tests/TerminalUiTests.Close.cs`.
- Validation: `dotnet test tests/Kaze.Terminal.Tests/Kaze.Terminal.Tests.csproj --filter "FullyQualifiedName~TerminalUiTests"` (144 passed), `dotnet test Kazeterm.slnx` (9 passed in `Kaze.UI.Framework.Tests`, 400 passed and 4 opt-in native Windows tests skipped in `Kaze.Terminal.Tests`), `pwsh -NoProfile -File scripts/check-workspace.ps1` (passed), and `git diff --check` (passed).
