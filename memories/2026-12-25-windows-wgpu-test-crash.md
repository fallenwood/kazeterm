# Windows wgpu test crash

- Deferred wgpu shader and presentation-pipeline creation until the first frame, so querying surface alpha and switching to Direct3D 12 transparency composition does not invoke native pipeline creation unnecessarily.
- Kept failed lazy initialization from leaving the renderer usable with partially created native resources.
- Added headless regressions for fallback selection, renderer disposal, and fallback creation failure; the Windows integration test can explicitly exercise native drawing with `KAZE_TEST_NATIVE_WGPU=1`.
- Documented the opt-in native presentation check.
- Verified `dotnet build Kazeterm.slnx -c Debug`, `dotnet test Kazeterm.slnx --no-build -c Debug` (379 tests), the opt-in Windows native wgpu presentation test, `pwsh -NoProfile -File scripts/check-workspace.ps1`, and `pwsh -NoProfile -File scripts/test-workspace.ps1` (9 tests). The original GitHub-hosted x64 failure was not reproduced locally.
