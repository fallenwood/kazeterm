# Maximized window restores to its original monitor

- Windows now remembers the monitor of each maximized window, including when it is minimized and moved off-screen. The window procedure reuses that monitor for `WM_GETMINMAXINFO` and maximized position changes; the restored normal placement is a fallback.
- The window procedure no longer overrides off-screen minimize positions or position changes that move and resize nothing. Visible proposed moves can still target another monitor.
- Added cross-platform geometry tests and Windows native integration tests that exercise a standard window and a real Silk/GLFW window on all available monitors.
- Ablation: temporarily removed saved-monitor fallback and position guards. Four of five focused tests failed, including both native window variants, which restored to the other monitor. Restored the fix afterward.
- Validation: `dotnet test Kazeterm.slnx` passed (317 terminal tests, 7 UI framework tests); `pwsh -NoProfile -File scripts/check-workspace.ps1` and `pwsh -NoProfile -File scripts/test-workspace.ps1` passed (six script regressions); `git diff --check` passed. A PowerShell-driven Kazeterm process also maximized, minimized, and restored via `SC_RESTORE` on the primary of two monitors and retained its work-area bounds.
