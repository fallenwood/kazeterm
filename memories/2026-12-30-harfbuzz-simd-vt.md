# HarfBuzz rendering and SIMD VT parsing

- Added `SkiaSharp.HarfBuzz` to terminal UI and the matching HarfBuzz Linux native assets to the standalone application. Windows and macOS native assets are transitively supplied by HarfBuzzSharp.
- Terminal text uses HarfBuzz for ASCII glyph lookup and complex cell shaping. Shaped blobs are cached, fonts fall back by codepoint, and adjacent Arabic/Hebrew/Indic/other supported script cells are shaped together while preserving terminal column positions.
- Added a 128/256-bit VT scanner with scalar fallback and state-specific masks for printable ground text, CSI parameters/finals, OSC/APC terminators and raw UTF-8 boundaries. Ground ASCII runs are bulk-written, including repeated-character fills; decoded Unicode is processed without breaking incremental UTF-8 or VT state.
- Added tests for vector/scalar equivalence, chunk boundaries, OSC/APC/CSI caps, combining marks, font fallback and contextual Arabic shaping. Added SIMD/scalar parser and scanner measurements to `--performance`.

Validation: `dotnet restore Kazeterm.slnx`, focused terminal tests, `dotnet test Kazeterm.slnx`, `pwsh -NoProfile -File scripts/check-workspace.ps1`, `pwsh -NoProfile -File scripts/test-workspace.ps1`, `git diff --check`, and the Release `--performance` benchmark were run. The 4,096-byte scanner measured approximately 0.0001 ms SIMD versus 0.0042 ms scalar on the host; repeated ASCII parsing measured approximately 0.024 ms versus 0.11 ms scalar. These are headless microbenchmarks, not frame-time or cross-terminal comparisons.
