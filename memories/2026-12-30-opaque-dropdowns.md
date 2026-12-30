# Opaque dropdown menus

- Kept profile/context menus, settings dropdowns, and font suggestion dropdowns opaque, including their borders and hover/selection backgrounds, independently of the window background opacity.
- Added a shared popup palette that restores surface alpha without changing foreground, muted, accent, or window opacity.
- Added rendered regressions for dark, light/WinUI 3, and high-contrast themes at opacity 0, 0.5, and 1, plus a palette check across all themes and styles.
- Ablation: before the implementation, 6 transparent-opacity regressions failed and 3 opaque controls passed; after the implementation, all 10 new cases pass.
- Validation: `dotnet test Kazeterm.slnx` passed (519 tests; 5 native Windows integration tests skipped because `KAZE_TEST_NATIVE_WINDOWS` was not set). `pwsh -NoProfile -File scripts/test-workspace.ps1` passed all 9 workspace and packaging regressions. `git diff --check` passed.
