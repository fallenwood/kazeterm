# Bundled terminal font and application icon

- Embedded `assets/fonts/CascadiaCodeNF.ttf` in Kaze.Terminal.UI and selected it as the default terminal font; explicit `System` still selects the platform monospace font, and the UI font remains independent.
- Added bundled font discovery, style handling, and font license resources; publications include `LICENSE-CascadiaCodeNF`.
- Embedded `assets/icons/kazeterm.png` and set GLFW window icons on Windows/Linux; kept the Windows executable icon and macOS Finder icon path. Release archives include the PNG, and Linux archives include the desktop entry.
- Added regressions for default/configured font behavior, Nerd Font glyphs, embedded license, icon image sizes/RGBA, and archive assets. Ablation controls cover explicit System and missing UI fonts; packaging fixtures omit the icon/license from input and verify they are added without modifying that input.
- Validation: Release solution tests passed (315), six workspace/packaging script regressions passed, git diff --check passed, and Windows ARM64 NativeAOT publication plus ZIP contents passed. NativeAOT reported the existing Silk.NET/Tomlyn warnings; interactive GUI and Linux/macOS native publication were not run.
