# Double-click selection refresh

## Changes

- Prevented unchanged empty hints, search matches, and shader configuration from clearing terminal row caches on every render.
- Keyed cached rows by their visible selection range instead of invalidating all rows for any selection or scroll movement. Unaffected rows and a selected row that moves with output can reuse their bitmaps or pictures.
- Preserved double-click word selection when the pointer moves within the selected word, including adjacent cells; movement outside the selection still extends it. Repeated focus on the same pane no longer emits layout changes.
- Suppressed pane-only hover invalidations: moving inside a pane no longer dirties the frame unless a scrollbar, divider, hyperlink cell, or another hover-sensitive UI region changes.
- Restored the outer canvas save count in a `finally` block so reusable GPU canvases cannot retain nested transforms or layers across frames.
- Added headless mouse, selection, and row-cache regressions, plus an opt-in native Windows Direct3D capture test that checks selected text and unchanged output across repeated frames.

## Validation

- `dotnet test tests/Kaze.Terminal.Tests/Kaze.Terminal.Tests.csproj --no-restore --filter 'FullyQualifiedName~TerminalPerformanceTests|FullyQualifiedName~TerminalViewTests|FullyQualifiedName~TerminalUiTests|FullyQualifiedName~TerminalInteractiveFeaturesTests|FullyQualifiedName~TerminalInputTests'`: 202 passed.
- `dotnet test Kazeterm.slnx`: 509 passed, 5 skipped (Windows-native GUI tests).
- `pwsh -NoProfile -File scripts/check-workspace.ps1`: passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1`: 9 passed.
- `git diff --check`: passed.
- Windows native investigation: launched the workspace executable with `git log` under PowerShell and `TERM=xterm-256color`; native input and frame tracing confirmed that pane-only mouse moves were repeatedly invalidating frames. A native GPU canvas ablation also reproduced cumulative position/scale changes when a nested save was not restored to the outer save count; restoring to that count kept repeated captures identical.
- Full-application Windows Direct3D reproduction: double-clicked `fallenwood` in `git log`; all 16 captures over three seconds had identical image hashes and the selection remained visible.
- Focused headless and opt-in native presentation checks: 178 passed, including the new Direct3D selection capture test.
- Ablation: unchanged state versus actual selection changes, scrolling with selection versus unaffected rows, and repeated native frames with a nested canvas save are exercised independently.
