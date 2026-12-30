# 2026-12-29: Modern VT Protocols and Terminal Emulation Completion

## Summary
Completed missing modern VT protocols and terminal emulation features across `Kaze.Terminal.VT`, `Kaze.Terminal.UI`, and `Kaze.Terminal` to close the VT emulation gap with Alacritty and Ghostty while preserving zero-allocation hot-path SGR parsing and compact cell layout.

## Changes
- **Keyboard protocols (`src/Kaze.Terminal.VT/TerminalKeyEncoder.cs`, `TerminalBuffer.cs`, `TerminalSession.cs`, `TerminalKeyboardController.cs`)**:
  - Kitty Keyboard Protocol: separate main/alternate flag stacks, `CSI > flags u` (push), `CSI < count u` (pop), `CSI ? u` (query), `CSI = flags;mode u` (set/OR/AND-NOT), CSI-u encoding with modifiers and press/repeat/release event types.
  - xterm `modifyOtherKeys` (`CSI > 4;m m`, `CSI ? 4 m`) and full xterm modified cursor/function/tilde key encoding (`CSI 1;mod A~H`, `CSI N;mod ~`).
- **Modern DEC private modes & cursor control (`TerminalBuffer.cs`, `TerminalView.cs`, `Application.cs`, `TerminalPanesComponent.cs`)**:
  - `DEC 2026` Synchronized Output (suppresses intermediate `Changed` redraw notifications until disabled).
  - `DEC 1004` Focus Reporting (`CSI I` / `CSI O`) wired to `Application` window `FocusChanged`.
  - `DECSCUSR` (`CSI Ps SP q`) cursor shape and blink state (`TerminalCursorStyle`), plus `DEC 12` cursor blink control separated from `DEC 25` visibility.
  - `DEC 2027` Grapheme Cluster Mode and `DEC 2031` + `CSI ? 996 n` Color Scheme Reporting (`CSI ? 997;1n` / `2n`).
- **Extended SGR & rendering (`CompactCell.cs`, `TerminalBuffer.cs`, `TerminalBufferSnapshot.cs`, `TerminalScrollback.cs`, `TerminalPageScrollback.cs`, `TerminalView.cs`)**:
  - Zero-allocation fast-path SGR parser + full ITU `:` subparameter parser (`38:2::R:G:B`, `48:2:...`, `58:2:...`, `4:0..5`).
  - Underline styles (`Single`, `Double`, `Curly`, `Dotted`, `Dashed`), underline color (`SGR 58`/`59`), `SGR 5`/`6` Blink, `SGR 21` Double Underline, and `SGR 53`/`55` Overline stored lazily in `CompactExtendedStyle` (keeping `CompactCell` at 12 bytes) and rendered in `TerminalView`.
- **OSC / DCS / Device Queries (`TerminalProtocols.cs`, `TerminalVtHelpers.cs`, `TerminalBuffer.cs`, `Application.Render.cs`, `TerminalSessionController.cs`)**:
  - `OSC 10/11/12` & `110/111/112` dynamic foreground/background/cursor color query & override, `OSC 4`/`104` palette query/override/reset, `OSC 52` clipboard read response via `ClipboardProvider`.
  - `OSC 9;4` progress bar state, `OSC 9` & `OSC 777` desktop notifications wired into `Application.Render.cs`.
  - `DA1` (`CSI ?65;1;4;6;18;22c`), `DA2` (`CSI > c`), `XTVERSION` (`CSI > q`), `DECRQM` (`CSI ? Ps $ p` / `CSI Ps $ p`), `XTWINOPS` (`14t`/`16t`/`18t`), and `DCS + q` (`XTGETTCAP`).
- **Reflow, traditional VT, and graphics (`TerminalBuffer.cs`, `TerminalSixelDecoder.cs`, `TerminalGraphics.cs`, `WindowsPseudoTerminal.cs`)**:
  - Soft-wrapped active screen reflow on width changes (`ReflowActiveScreen`) with cursor tracking and overflow to scrollback.
  - Custom tab stops (`ESC H` HTS, `CSI g` TBC, `CSI I` CHT, `CSI Z` CBT), `DECLRMM`/`DECSLRM` (`DEC 69` + `CSI l;r s`) left/right scroll margins, and `DEC Special Graphics` (`ESC ( 0`, `ESC ) 0`, `SO`/`SI`).
  - `DCS q` Sixel decoder (`TerminalSixelDecoder`) and `OSC 1337` iTerm2 inline PNG placements.
  - Default `TERM=xterm-256color` and `COLORTERM=truecolor` on Windows ConPTY (`WindowsPseudoTerminal.cs`).
- **Tests (`tests/Kaze.Terminal.Tests/TerminalModernVtProtocolTests.cs`)**:
  - Added 10 comprehensive tests covering all new protocols, reflow, SGR rendering, Sixel, and iTerm2 images.

## Verification
- `dotnet build Kazeterm.slnx` and `dotnet build Kazeterm.slnx -c Release`: 0 warnings, 0 errors.
- `dotnet test Kazeterm.slnx`: `Kaze.UI.Framework.Tests` 9/9 passed; `Kaze.Terminal.Tests` 447 passed, 4 skipped, 0 failed.
- `pwsh -NoProfile -File scripts/check-workspace.ps1` and `scripts/test-workspace.ps1`: All checks and 9 regression tests passed.
- `dotnet run -c Release --no-build --project benchmarks/Kaze.Terminal.Benchmarks -- --performance`: `parse styled ASCII` 0.0094 ms, 0 B/op.
- `git diff --check`: Clean.
