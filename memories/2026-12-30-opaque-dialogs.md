# Opaque dialogs

- Applied the opaque popup palette to the standard dialogs (About, rename, and close confirmation) and to the command palette.
- Kept the dimmed backdrop translucent and preserved the configured window/terminal opacity.
- Added rendered tests for dialog cards and inputs, command-palette cards/inputs/selection, and the unchanged backdrop across dark, light/WinUI 3, and high-contrast themes at opacity 0, 0.5, and 1.
- Ablation: without the change, 4 transparent-opacity cases failed and 2 opaque controls passed; with the change, all 6 cases pass.
- Validation: focused tests passed (45); `dotnet test Kazeterm.slnx` passed (525 tests; 5 native Windows integration tests skipped because `KAZE_TEST_NATIVE_WINDOWS` was not set). `pwsh -NoProfile -File scripts/test-workspace.ps1` passed all 9 workspace and packaging regressions. `git diff --check` passed.
