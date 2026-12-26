# Linux system title bar

- Linux windows now create with hidden system decorations; Kazeterm keeps its own title bar and window controls. Windows and macOS retain their existing border configuration.
- GLFW's hidden border also disables resizing. Linux explicitly re-enables the native resizable attribute before showing the window so edge controls and minimum-size limits remain available.
- GLFW/Wayland otherwise lets libdecor negotiate server-side decorations, even with the hidden window hint. Linux disables libdecor before GLFW initialization so GLFW uses the compositor's `zxdg_decoration_manager_v1` protocol directly. The native callback is also reapplied after creation to keep decoration hidden and resizing enabled.
- Updated the terminal feature documentation and covered border selection, native decoration/resizing attributes, an isolated Wayland process that verifies `set_mode(1)` (client-side decorations), and existing title dragging and edge resizing behavior.
- Validation: `dotnet test Kazeterm.slnx` passed (367 terminal tests and 9 framework tests); `pwsh -NoProfile -File scripts/test-workspace.ps1` passed all 9 script tests; `pwsh -NoProfile -File scripts/check-workspace.ps1` and `git diff --check` passed. The live COSMIC compositor acknowledged client-side decoration mode 1 in the native Wayland trace.
