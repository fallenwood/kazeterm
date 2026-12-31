# Terminal text colors

## Changes

- Retained palette indices separately from explicit RGB colors, including compact cells, snapshots, and both scrollback modes. Public RGB equality remains unchanged.
- Rendered bold ANSI foreground colors 0–7 with their bright theme counterparts, matching fastfetch-style SGR labels. Explicit RGB and ANSI backgrounds retain their requested colors.
- Resolved OSC 4 palette overrides at render time and invalidated cached rows when overrides change or reset.
- Added parser, rendering, palette update, scrollback, and Windows PowerShell/ConPTY regression tests. The fastfetch fixture uses the actual field, title, and logo SGR and checks pixels under Fluent Dark and Kanagawa.
- Normalized shared legacy `colors.minimum_contrast` values above 21 as ratios in tenths (`45.0` becomes `4.5`). Existing 1–21 ratios remain unchanged, and unchanged legacy TOML values are preserved when other settings are saved. Exposed `colors.bold_as_bright` (default true) and propagated it to live rendering, with explicit RGB colors unaffected.
- Documented the contrast and bold configuration in `README.MD`.

## Validation

- `dotnet test Kazeterm.slnx`: 526 terminal tests and 9 UI framework tests passed; 5 opt-in Windows-native GUI tests were skipped.
- `pwsh -NoProfile -File scripts/check-workspace.ps1`: passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1`: 11 passed.
- `git diff --check`: passed.
- Ablation 1: temporarily disabled bright ANSI mapping when a theme palette was supplied; the SGR and fastfetch rendering tests both failed on the expected bright pixels. Restored the fix and reran the focused tests and full solution successfully.
- Ablation 2: temporarily disabled shared legacy contrast normalization; `45.0` became `21` and the fastfetch logo pixel failed under both Fluent Dark and Kanagawa (expected Kanagawa `#7fb4ca`). The shared configuration regression also failed at `21` instead of `4.5`. Restored the fix and reran the full solution successfully.
- The installed fastfetch v2.58.0 emits field/title/logo SGR in a headless ConPTY session with `TERM=xterm-256color` and color-disabling environment variables removed; the screenshot executable and manual Windows Terminal comparison were not verified.
