# Scrollback reflow, pane focus, and hover semantics

## Changes

- Reflowed main-screen and history logical lines together for both ring and page storage. Hard line breaks remain separate; soft wraps and wide-character padding are reconstructed. The cursor and viewport anchor are mapped, and shell-integration coordinates and graphics history follow reflow. Alternate-screen resize preserves the saved main screen and history.
- Added layout focus tracking. DEC 1004 focus-out/focus-in follows pane, tab, window, close, detach, attach, and restore changes without duplicate notifications.
- Kept `FocusOnHover` separate from Alacritty `mouse.hide_when_typing`. Added independent pointer hiding, TOML keys, settings text, and documentation. The pointer reappears on movement or mouse input.
- Added focused tests for both storage modes, cross-boundary reflow, wide cells, graphemes, links, styles, viewport and shell anchors, focus transitions, Alacritty import, configuration round-trips, and pointer interaction. Updated existing clipping expectations where preservation now takes precedence.

## Validation

- Baseline before edits: 39 focused tests passed.
- `dotnet test Kazeterm.slnx`: 505 passed, 4 skipped; skips are Windows-native GUI tests on this host.
- `pwsh -NoProfile -File scripts/check-workspace.ps1`: passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1`: 9 regression tests passed.
- `git diff --check`: passed.
- Ablation: focused tests disable and enable hover independently from pointer hiding, and exercise ring versus page storage, focused versus unfocused windows, and disabled versus unlimited history.
