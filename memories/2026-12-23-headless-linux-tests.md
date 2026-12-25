# Headless Linux test fixes

- Added a window factory to the standalone application so tests can inject an uninitialized Silk window without registering GLFW or needing a display. New windows inherit the factory; production still defaults to Silk's native window platform.
- Added a headless test window and routed terminal application tests through it. Added a regression for window options and factory inheritance.
- Added the centrally versioned Linux NoDependencies SkiaSharp native assets explicitly to both test projects; the UI framework test project previously only had the managed package transitively.
- Ablation: ignoring the injected factory made the new regression fail (expected two factory calls, observed zero); restored the factory afterward.
- Validation: 316 Debug and 316 Release tests passed on Windows; six PowerShell workspace/packaging regressions and dependency boundaries passed; a Linux x64 test build included `libSkiaSharp.so`. Linux test execution was unavailable on this Windows host.
