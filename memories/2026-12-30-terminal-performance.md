# Terminal performance improvements

- Raised the coalescing ceiling from 34 ms to 4 ms; idle and cursor scheduling are unchanged, and presentation still uses backend vsync.
- Added a reusable VT viewport snapshot with one lock, row revisions, stable cursor/scroll state, and a bounded active-row pool. Ring eviction and page packing return reusable rows without exposing scrollback references.
- Added an ASCII fast path, reusable UTF-8 decoding and character strings, stack CSI parameters, reusable OSC/APC builders, and basic ZWJ/variation-selector handling. PTY readers reuse their read buffers and avoid duplicate changed notifications for each decoded chunk.
- Cached terminal rows as transparent Skia bitmaps at device scale, batched adjacent ASCII glyphs into positioned text blobs, and indexed search highlights by row. The full-window Skia composition remains; this is not a GPU glyph atlas/instanced shader.
- Added row-band damage tracking for D3D12 and wgpu; unchanged pixel rows are not copied to upload buffers. D3D12 tracks each swap-chain buffer independently and requests native BGRA bitmaps to avoid CPU channel swizzling; wgpu updates its persistent frame texture.
- Added focused tests for snapshots, scrollback modes, Unicode, row caching and fractional DPI, damage, and frame timing. Added `--performance` for headless ablation measurements.

Validation: `dotnet test Kazeterm.slnx`, `pwsh -NoProfile -File scripts/check-workspace.ps1`, `pwsh -NoProfile -File scripts/test-workspace.ps1`, `git diff --check`, and `dotnet run -c Release --project benchmarks/Kaze.Terminal.Benchmarks -- --performance` were run. The 8,000-cell snapshot benchmark measured about 0.013–0.016 ms versus 0.144 ms for per-cell locks; warmed ASCII, styled ASCII and CJK parsing measured 0 B/op on this host. This is not an Alacritty/Ghostty or physical GPU/4K latency comparison. Windows-native tests are skipped when their opt-in environment flag is absent.
