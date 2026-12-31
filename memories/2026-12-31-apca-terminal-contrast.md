# APCA terminal contrast

## Changes

- Superseded the prior `45 = 4.5` interpretation. `colors.minimum_contrast` now uses Zed-style APCA values: `0` disables adjustment, `45` is the default, and values are clamped to `0–106`.
- Implemented signed APCA 0.0.98G-4g contrast, preserving hue and saturation when lightness adjustment is sufficient, then reducing saturation, and only finally using black or white. Kept WCAG luminance for the separate cursor inversion logic.
- Applied contrast only to theme/default and ANSI `0–15` foregrounds; explicit RGB, palette indices `16–255`, and Zed's decorative Unicode ranges keep exact colors. Inverse text uses the effective foreground, and repeated color pairs are cached per render.
- Updated documentation and configuration regressions; added APCA polarity, color preservation, inverse, decorative, and Kanagawa fastfetch pixel tests.

## Validation

- Focused terminal color, shell rendering, and feature tests: 86 passed.
- `dotnet test Kazeterm.slnx`: 529 terminal and 9 UI framework tests passed; 5 opt-in Windows GUI tests skipped.
- `pwsh -NoProfile -File scripts/check-workspace.ps1`: passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1`: 11 passed.
- `git diff --check`: passed.
- Ablation: temporarily applied contrast to application colors and decorative glyphs; the explicit-color and inverse pixel regressions both failed. Restored the exclusions.
