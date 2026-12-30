# 2026-12-29: Interactive Features (Hints, Selection, Super Keybindings, Panes & Command Palette)

## Summary
Implemented four groups of Alacritty/Ghostty interactive features across `Kaze.Terminal.VT`, `Kaze.Terminal.UI`, and `Kaze.Terminal`:

1. **Hints Mode & Rich Links**:
   - Added `src/Kaze.Terminal.VT/TerminalHints.cs` (`TerminalHints`, `TerminalHint`, `TerminalHintRule`, `TerminalHintKind`) scanning visible viewport URLs, OSC 8 hyperlinks, file paths (`path:line:col` for Unix/relative/Windows paths), Git commit SHAs (7–40 hex), and custom regex rules (`[[hints.rules]]`), generating prefix-free keyboard labels.
   - Extended `TerminalLinks.Find` to recognize `path:line:col` file paths and custom regex link rules.
   - Added hints badge/highlight rendering in `TerminalView.DrawHintsOverlay` and keyboard capture in `TerminalKeyboardController` (`Ctrl+Shift+U` to toggle; type label to open, `Shift` + label to copy, `Esc` to exit).

2. **Selection Enhancements**:
   - Triple-click logical line selection (`TerminalView.LineAt`, soft-wrap aware, trims trailing whitespace) in `TerminalMouseController`.
   - `Alt+Drag` rectangular/block selection (`TerminalView.Select(..., block: true)`, block highlight & column-slice `SelectedText`).
   - Configurable `[selection] semantic_escape_chars` word delimiters (`TerminalConfiguration.SemanticEscapeChars` + `TerminalView.WordAt`).
   - Linux X11/Wayland Primary Selection in `TerminalClipboard` (`WritePrimary` / `ReadPrimary` via `wl-copy`/`wl-paste`, `xclip`, `xsel`, plus in-process fallback), auto-written on selection and pasted on middle-click.

3. **Super / Cmd Keybindings**:
   - Extended `TerminalKeyBindings.Key` and `TerminalKeyBindings.Normalize` to accept `Super`/`Cmd`/`Command`/`Meta`/`Win` and `Option`/`Opt`, and `TerminalKazeConfiguration.FromKey` to parse `cmd-`/`super-`/`opt-`.
   - Updated `TerminalKeyboardController` key resolution, repeat gating, key capture, and debug display to include the `Super` modifier.

4. **Panes & Command Palette**:
   - Added `TerminalLayout.ToggleZoom`, `TerminalLayout.Equalize` (leaf-weighted axis equalization), and `TerminalLayout.ResizePane` (`Ctrl+Shift+Z`, `Ctrl+Shift+=`, `Ctrl+Alt+Arrow`, plus remote `zoom`/`equalize`); `TerminalPanesComponent` renders the zoomed pane full-area.
   - Added fuzzy-filtered Command Palette overlay in `TerminalOverlayComponent` (`Ctrl+Shift+P`, keyboard navigation + click execution).
   - Added stable `TerminalIds` / `TerminalStrings` / `TerminalStrings.resx` entries.

## Validation
- `dotnet build Kazeterm.slnx -c Debug` — 0 warnings, 0 errors.
- `dotnet build Kazeterm.slnx -c Release` — 0 warnings, 0 errors.
- `dotnet test Kazeterm.slnx --no-build` — `Kaze.UI.Framework.Tests`: 9/9 passed; `Kaze.Terminal.Tests`: 472 passed, 4 skipped, 0 failed.
- `pwsh -NoProfile -File scripts/check-workspace.ps1` — passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1` — all 9 workspace/packaging regression tests passed.
