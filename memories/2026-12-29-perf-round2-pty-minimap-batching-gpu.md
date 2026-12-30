# 2026-12-29 Perf Round 2: PTY, Minimap, CJK Batching, GPU Row Cache, and Cross-Platform Direct GPU

## Summary

Implemented all three follow-up performance groups on branch `perf`:

1. **Group 1 — PTY I/O, Minimap, and Non-ASCII Glyph Batching**
   - `src/Kaze.Terminal.VT/TerminalSession.cs`: Only call `Directory.Exists` when `Protocols.WorkingDirectory` changes, removing per-read filesystem syscalls during high-throughput output.
   - `src/Kaze.Terminal.VT/WindowsPseudoTerminal.cs` & `UnixPseudoTerminal.cs`: Increased PTY read buffers from 4 KiB to 64 KiB; vectorized/accelerated `WindowsPseudoTerminal.FilterOutput` with `IndexOf(0x1b)` bulk copy when no escape sequence is active.
   - `src/Kaze.Terminal.VT/TerminalBuffer.cs`, `TerminalScrollback.cs`, `TerminalPageScrollback.cs`, `src/Kaze.Terminal.UI/TerminalScrollBar.cs`: Added single-lock `TerminalBuffer.SampleLineEnds` scanning compact cells directly and cached minimap samples per `(buffer, Version, columns, count)` via `ConditionalWeakTable`, eliminating up to ~40,000 per-frame `GetCellAt` lock/materialization calls.
   - `src/Kaze.Terminal.UI/TerminalTextShaper.cs` & `TerminalView.cs`: Added `(SKFont, codepoint) -> (resolvedFont, glyphId)` cache (`TryResolveSingleGlyph`) so CJK, box-drawing, and Nerd Font single-codepoint cells batch directly into `runGlyphs`/`SKTextBlob` runs without per-character HarfBuzz shaping; eliminated per-frame `Placements.OrderBy(...).ToArray()` LINQ allocations; replaced unbounded eviction failure when `blobs.Count >= 4096`.

2. **Group 2 — GPU Row Picture Cache & Page Scrollback Style+Link Deduplication**
   - `src/Kaze.Terminal.UI/TerminalView.cs`: Added per-row `SKPicture` cache (`rowPictures` + `RemapCachedPictures`) on GPU-backed canvases (`canvas.Context is not null`) keyed by `RowVersion`, avoiding per-frame cell traversal and `SKTextBlob` reconstruction on unchanged or scroll-shifted rows.
   - `src/Kaze.Terminal.VT/TerminalPageScrollback.cs`: Deduplicated `(TerminalStyle Style, int HyperlinkId)` jointly in per-page `Table<PackedStyle>` and removed the per-page `int[]? hyperlinks` array.

3. **Group 3 — Cross-Platform Direct GPU Rendering (macOS Metal & Linux Vulkan)**
   - `src/Kaze.Graphics/Rendering/MetalDirectRenderer.cs`: Direct macOS Metal presentation via `GRContext.CreateMetal` on `CAMetalLayer` without CPU `SKBitmap` uploads.
   - `src/Kaze.Graphics/Rendering/VulkanDirectRenderer.cs`: Direct Linux Vulkan presentation (X11/Wayland) via `GRContext.CreateVulkan` and `libvulkan.so.1` swapchain integration without extra NuGet dependencies.
   - `src/Kaze.Graphics/Rendering/WgpuSurfaceRenderer.cs`: Automatically uses `MetalDirectRenderer` on macOS and `VulkanDirectRenderer` on Linux for `SupportsDirectCanvas` / `Draw(w, h, Action<SKCanvas>)`, falling back cleanly to wgpu if unavailable.

## Validation

- `dotnet build Kazeterm.slnx`: 0 warnings, 0 errors.
- `dotnet test Kazeterm.slnx`: passed (`Kaze.UI.Framework.Tests`: 9/9; `Kaze.Terminal.Tests`: 437 passed, 4 opt-in native tests skipped), including new tests for CJK/box-drawing run batching, `SampleLineEnds`, and `WindowsPseudoTerminal.FilterOutput` fast path.
- `KAZE_TEST_NATIVE_WINDOWS=1` native D3D12 test: passed.
- `scripts/check-workspace.ps1` & `scripts/test-workspace.ps1`: all 9 checks passed.
- Release `--memory` benchmark:
  - 10,000-row `Styled` Page scrollback dropped from **`9.86 MB` -> `6.64 MB`** (`Page/Ring` = `0.48`, -49% vs `d841b9e`'s `13.09 MB`).
  - 10,000-row `Plain` Page scrollback: `6.56 MB` (`Page/Ring` = `0.64`).
- Not executed on this Windows host: runtime execution of `MetalDirectRenderer` (macOS) and `VulkanDirectRenderer` (Linux X11/Wayland); both compile cleanly with 0 warnings and have automatic wgpu fallback.
