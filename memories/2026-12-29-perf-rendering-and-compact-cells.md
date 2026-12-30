# 2026-12-29 Performance Architecture Improvements (`perf`)

## Summary

Implemented three performance optimizations on branch `perf` from commit `d841b9e`:

1. **Direct GPU rendering (`Kaze.Graphics` / `Kaze.Terminal`)**
   - Extended `ISurfaceRenderer` with `SupportsDirectCanvas` and `Draw(int framebufferWidth, int framebufferHeight, Action<SKCanvas> draw)` while keeping `Draw(SKBitmap, ...)` as the software fallback.
   - Added Skia Direct3D 12 `GRContext.CreateDirect3D` + per-backbuffer `SKSurface` rendering in `D3D12SurfaceRenderer` using dedicated pre/post barrier command lists (`Present -> RenderTarget -> Present`), removing full-frame CPU `SKBitmap`, `SurfaceDamage` pixel diff, and staging upload on the Windows D3D12 hot path.
   - Updated `Application.Render.cs` to render directly to `renderer.Draw(width, height, DrawFrame)` when supported, falling back to `SKBitmap` otherwise.
   - Optimized `WgpuSurfaceRenderer.UploadBitmap` to upload 256-byte-aligned rows directly from the bitmap without a full-frame staging buffer, and sized non-aligned staging buffers to the largest dirty band only.
   - Vectorized `SurfaceDamage.Update` with `Vector256`/`Vector128` row comparison.

2. **`TerminalView` rendering and row caching (`Kaze.Terminal.UI`)**
   - Remapped cached row bitmaps by `RowVersion` / stable `RowIdentity` so scrolling reuses unchanged row bitmaps instead of redrawing every shifted row.
   - Replaced global Kitty graphics cache bypass with per-row overlap checks (`RowHasMiddleGraphics`) for middle-z (`-1073741824 <= z < 0`) placements.
   - Split `DrawRow` into a coalesced background span pass (merging contiguous cells sharing the same non-default background into one `DrawRect`) and a foreground glyph pass reading `CompactCell` directly from `TerminalBufferSnapshot`.
   - Disabled CPU row bitmap indirection automatically when drawing onto a GPU-backed `SKCanvas` (`canvas.Context is not null`).

3. **Zero-GC-pointer cell storage (`Kaze.Terminal.VT`)**
   - Added 12-byte unmanaged `CompactCell`, `CompactLine` (with monotonic `Id` and lazy `int[]? Hyperlinks`), and `CompactStringPool` in `src/Kaze.Terminal.VT/CompactCell.cs`.
   - Migrated active lines, `TerminalRingScrollback`, `TerminalPageScrollback` (8-byte unmanaged `PackedCell` + lazy flat `int[]? hyperlinks`), and `TerminalBufferSnapshot` to compact unmanaged storage while preserving the public `TerminalCell` API.
   - Added `WriteUnicode` fast path in `TerminalBuffer` and preserved `lineVersions` across `ScrollUp`/`ScrollDown`.

## Validation

- `dotnet test Kazeterm.slnx`: passed (`Kaze.UI.Framework.Tests`: 9/9; `Kaze.Terminal.Tests`: 433 passed, 4 opt-in native tests skipped).
- `KAZE_TEST_NATIVE_WINDOWS=1 dotnet test tests/Kaze.Terminal.Tests/Kaze.Terminal.Tests.csproj --filter "FullyQualifiedName~WindowsDirect3DWindowCanPresentTransparentAndOpaqueFrames"`: passed (verified `D3D12SurfaceRenderer.SupportsDirectCanvas == true` and direct GPU `Draw` across transparency and resize).
- `pwsh -NoProfile -File scripts/check-workspace.ps1` and `scripts/test-workspace.ps1`: passed (all 9 checks).
- Benchmarks (`dotnet run -c Release --project benchmarks/Kaze.Terminal.Benchmarks -- --performance` and `--memory`) vs `d841b9e`:
  - `parse ASCII`: `0.0252 ms -> 0.0127 ms` (`0 B/op`)
  - `parse styled ASCII`: `0.0261 ms -> 0.0094 ms` (`0 B/op`)
  - `parse CJK`: `0.0302 ms -> 0.0290 ms`
  - 10,000-row `Plain` memory: Ring `25.96 MB -> 10.32 MB` (-60%), Page `12.94 MB -> 6.56 MB` (-49%)
  - 10,000-row `Styled` memory: Ring `26.87 MB -> 13.77 MB` (-49%), Page `13.09 MB -> 9.86 MB` (-25%)
- Not run: `KAZE_TEST_NATIVE_WGPU=1` native wgpu presentation test and Release `PublishAot` publish.
