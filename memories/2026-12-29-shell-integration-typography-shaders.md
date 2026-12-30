# 2026-12-29: Shell Integration, Typography, Procedural Box Drawing, Cursor Details, and Post-Processing Shaders

## Summary
Implemented full OSC 133 shell integration with automatic script injection and closed the typography, vector box-drawing, cursor, contrast, background image, and custom shader gaps across `Kaze.Terminal.VT`, `Kaze.Terminal.UI`, and `Kaze.Terminal`.

## Changes
- **Shell Integration (`src/Kaze.Terminal.VT/TerminalShellIntegration.cs`, `TerminalProtocols.cs`, `TerminalBuffer.cs`, `TerminalSession.cs`, `TerminalLayout.cs`, `TerminalIds.cs`, `TerminalStrings.cs`, `TerminalStrings.resx`, `TerminalKeyBindings.cs`, `TerminalKeyboardController.cs`, `TerminalMouseController.cs`, `TerminalMenuComponent.cs`, `TerminalSessionController.cs`)**:
  - Added `TerminalShellIntegrationState` & `TerminalPromptBlock` tracking OSC 133 `A`/`B`/`C`/`D` semantic zones (prompt, command input, command output, exit code, `click_events=1`) anchored to absolute buffer line numbers and pruned as scrollback evicts lines.
  - Added `JumpToPreviousPrompt()` (`Ctrl+Shift+Up`), `JumpToNextPrompt()` (`Ctrl+Shift+Down`), `TryGetLastCommandOutput()` + `SelectLastCommandOutput` / `CopyLastOutput` (`Ctrl+Shift+O` and pane context menu when output exists).
  - Added `TryComputePromptClickDelta` / `TerminalSession.TryClickPromptCursor` wired into `TerminalMouseController` to relocate the shell cursor via Left/Right arrow sequences when clicking inside the active `133;B` input zone.
  - Added `TerminalShellIntegration` automatic script materialization and launch injection for `bash`, `zsh`, `fish`, `elvish`, and `pwsh` (OSC 7 + OSC 133 A/B/C/D + `ssh`/`sudo` `TERM=xterm-256color` wrappers), configurable via `terminal.shell_integration` (default `true`) and skipped for non-interactive/scripted invocations.
- **Typography, Ligatures, Box Drawing, & Contrast (`src/Kaze.Terminal.UI/TerminalTextShaper.cs`, `TerminalBoxDrawing.cs`, `TerminalColorContrast.cs`, `TerminalView.cs`, `TerminalConfiguration.cs`, `TerminalKazeConfiguration.cs`)**:
  - Added direct HarfBuzz shaping (`TryShapeAsciiRun`) with `HarfBuzzSharp.Feature` parsing for programming ligatures (`=>`, `!=`, `->`, etc.) and configurable OpenType features (`font.features`, `font.ligatures`), while keeping plain ASCII on the zero-overhead single-glyph fast path.
  - Added procedural vector rendering (`TerminalBoxDrawing`) for Box Drawing (`U+2500..U+257F`, including light/heavy/double/dashed/rounded corners/diagonals), Block Elements (`U+2580..U+259F`), Braille (`U+2800..U+28FF`), and Powerline symbols (`U+E0B0..U+E0BE`), enabled by default in `TerminalConfiguration.CustomBoxDrawing`.
  - Added fine-grained font & color TOML configuration: `font.bold_family`, `font.italic_family`, `font.bold_italic_family`, `font.fallback`, `font.features`, `font.ligatures`, `font.custom_box_drawing`, `font.line_height`, `font.cell_width`, `font.baseline`, and WCAG 2.1 `colors.minimum_contrast` (`TerminalColorContrast.Enforce`).
- **Cursor, Background Image, & Custom Post-Processing Shader (`src/Kaze.Terminal.UI/TerminalPostProcessShader.cs`, `TerminalView.cs`, `TerminalConfiguration.cs`, `TerminalKazeConfiguration.cs`)**:
  - Solid focused block cursor now renders opaque cursor color with high-contrast inverted text/glyphs on top; unfocused pane renders a crisp hollow block cursor.
  - Added viewport background image (`appearance.background_image`, `background_image_opacity`, `background_image_fit`: `cover`/`contain`/`stretch`/`center`).
  - Added Skia Runtime Shader (`SKRuntimeEffect`) post-processing (`appearance.custom_shader` accepting file path with hot-reload on mtime change or inline SkSL source with `iChannel0`, `iResolution`, `iTime` uniforms).
- **Tests (`tests/Kaze.Terminal.Tests/TerminalShellIntegrationAndRenderingTests.cs`)**:
  - Added 9 tests covering OSC 133 semantic navigation/output extraction, prompt click cursor relocation, shell integration script injection across all 5 shells, HarfBuzz ligature shaping, procedural box/block/Powerline/Braille rendering, WCAG minimum contrast enforcement, solid inverted + hollow unfocused cursors, background image + SkSL post-processing shader, and TOML round-trip.

## Verification
- `dotnet build Kazeterm.slnx` and `dotnet build Kazeterm.slnx -c Release`: 0 warnings, 0 errors.
- `dotnet test Kazeterm.slnx`: `Kaze.UI.Framework.Tests` 9/9 passed; `Kaze.Terminal.Tests` 456 passed, 4 skipped, 0 failed.
- `pwsh -NoProfile -File scripts/check-workspace.ps1` and `scripts/test-workspace.ps1`: All boundary checks and 9 regression tests passed.
- `dotnet run -c Release --no-build --project benchmarks/Kaze.Terminal.Benchmarks -- --performance`: `parse styled ASCII` 0.0094 ms, 0 B/op.
- `git diff --check`: Clean.
