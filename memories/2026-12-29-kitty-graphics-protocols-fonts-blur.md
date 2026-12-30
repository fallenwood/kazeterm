# 2026-12-29: Kitty Graphics Completeness, VT Compatibility, Font Codepoint Map & Cross-Platform Blur

## Summary
Implemented four areas closing protocol, typography, and platform gaps against Alacritty and Ghostty:

1. **Kitty Graphics Completeness**:
   - Added `src/Kaze.Terminal.VT/TerminalGraphicsPlaceholders.cs` implementing Kitty Unicode placeholders (`U+10EEEE` + full 297-entry diacritic lookup table for row/column/ID-MSB + foreground RGB image ID + underline color placement ID).
   - Extended `src/Kaze.Terminal.VT/TerminalGraphics.cs` with `t=f` (file) and `t=t` (temporary file with safe auto-deletion) transmission media, virtual placements (`U=1`), and parent-relative placements (`P`, `Q`, `H`, `V` + `ResolvePosition` chain resolution), plus updated feature query `a=q,e=...` advertisements.
   - Extended `src/Kaze.Terminal.UI/TerminalView.cs` (`DrawUnicodePlaceholders`, `EnsureImageBitmap`, `DrawGraphics`) to slice and draw virtual placements onto `U+10EEEE` placeholder cells and resolve parent-relative coordinates.

2. **VT Protocol & Compatibility Details**:
   - Added `DECFRA` (`CSI ... $ x`), `DECERA` (`CSI ... $ z`), `DECCRA` (`CSI ... $ v`), `REP` (`CSI Ps b`), and `DECRQSS` (`DCS $ q Pt ST` for ` q`, `r`, `s`, `m`) in `src/Kaze.Terminal.VT/TerminalBuffer.cs`.
   - Expanded `XTGETTCAP` capabilities in `src/Kaze.Terminal.VT/TerminalVtHelpers.cs` (`Ms`, `smol`, `rmol`, `colors`, `Co`, `Ss`, `Se`, `Cs`, `Cr`).
   - Added **Visual Bell** configuration (`kaze.visual_bell`, `kaze.visual_bell_duration_ms`) and smooth fading flash overlay in `TerminalView` / `Application.Render.cs`.
   - Rendered **OSC 9;4** progress bars directly on tabs in `TerminalChromeComponent.cs` (normal, error, paused, and animated indeterminate states).

3. **Font Fallback Chain, Codepoint Map & Color Emoji / Multi-Font Metric Alignment**:
   - Added `src/Kaze.Terminal.VT/TerminalFontCodepointRange.cs` and `[font.codepoint_map]` TOML loading in `TerminalConfiguration` / `TerminalKazeConfiguration` (supporting both `"U+4E00-U+9FFF" = "Family"` and `{ family = "...", scale = 1.05 }`).
   - Extended `src/Kaze.Terminal.UI/TerminalTextShaper.cs` to apply per-codepoint-range font overrides first, classify Color Emoji & Nerd Font PUA symbols (`IsEmojiCodepoint`, `IsNerdFontSymbol`), and compute automatic vertical metric alignment scaling (`ComputeMetricScale`, clamped to `0.72..1.15`).

4. **Cross-Platform Window Blur**:
   - Extended `src/Kaze.Platform/NativeWindowTransparency.cs` with Linux X11 compositor blur (`ApplyLinuxX11` setting/deleting `_KDE_NET_WM_BLUR_BEHIND_REGION` via `libX11.so.6`) alongside existing Windows Acrylic and macOS `NSVisualEffectView`, wired in `src/Kaze.Terminal/Application.cs`.

## Validation
- `dotnet build Kazeterm.slnx -c Release` — 0 warnings, 0 errors.
- `dotnet test Kazeterm.slnx -c Release --no-build` — `Kaze.UI.Framework.Tests`: 9/9 passed; `Kaze.Terminal.Tests`: 482 passed (10 new tests in `TerminalProtocolsGraphicsAndFontsTests`), 4 skipped, 0 failed.
- `pwsh -NoProfile -File scripts/check-workspace.ps1` — passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1` — all 9 workspace/packaging regression tests passed.
