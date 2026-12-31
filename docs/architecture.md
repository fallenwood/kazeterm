# Workspace architecture

Kazeterm is a C# / .NET 11 standalone terminal. The Kaze project and namespace names are canonical; the executable assembly is `kazeterm`. The root solution contains only the terminal and its dependencies.

## Project map

| Project | Responsibility |
| --- | --- |
| `src/Kaze.Terminal` | Native executable, application lifecycle, window manager, controllers, and services |
| `src/Kaze.Terminal.VT` | Headless VT parser, styled buffer, scrollback, shell sessions, PTYs, configuration, protocols, and remote control |
| `src/Kaze.Terminal.UI` | Skia terminal viewport, selection, theme palettes, chrome, fonts, and scroll controls |
| `src/Kaze.UI.Framework` | Signals, effects, memos, retained components, layout, and embedded Lucide icons |
| `src/Kaze.Workbench.UI` | Generic shell and split-pane components; no application dependency |
| `src/Kaze.Graphics` | Direct3D 12 and wgpu native surface rendering |
| `src/Kaze.Platform` | Platform integration, native window chrome, input methods, and display scale |
| `tests/Kaze.Terminal.Tests` | VT, terminal UI, configuration, native shell, and publish tests |
| `tests/Kaze.UI.Framework.Tests` | Reactivity and layout tests |
| `benchmarks/Kaze.Terminal.Benchmarks` | Ring and page scrollback performance benchmarks |

## Dependency direction

```text
Kaze.Terminal (kazeterm executable)
  ├── Kaze.Graphics
  ├── Kaze.Platform
  ├── Kaze.Terminal.UI ──> Kaze.Terminal.VT, Kaze.UI.Framework, Kaze.Workbench.UI
  ├── Kaze.UI.Framework
  └── Kaze.Workbench.UI ──> Kaze.UI.Framework
```

`Kaze.Terminal.VT` references no project and must remain independent of GUI packages. It uses Tomlyn for Kazeterm TOML and Microsoft's ConPTY package for Windows native assets. It is NativeAOT-compatible and can be packed independently for .NET 8, 10 and 11; the workspace and application still target .NET 11. The NuGet package bundles ConPTY for Windows x64, ARM64 and x86; source project references copy only the selected runtime. `Kaze.Terminal.UI` is a separate project so non-Skia hosts can use the VT package directly. The application translates settings to terminal sessions and viewport state.

`Directory.Packages.props` manages NuGet package versions centrally. `Directory.Build.targets` propagates the runtime identifier to transitive project references so ConPTY uses the selected Windows architecture, and removes stale native assets for other runtimes when republishing. The `kazeterm` assembly name is set on the executable; project and namespace names remain `Kaze.Terminal` for copied source and tests.

## Terminal and window lifecycle

1. `Program.cs` parses launch options and registers Silk.NET GLFW windowing and input.
2. `Application` resolves the rendering backend, loads shared TOML, creates the window and controllers, and initializes the terminal layout.
3. `TerminalSessionController` starts or restores shell sessions. `TerminalLayout` owns tabs and recursive split panes; a cross-window tab transfer detaches and attaches the existing session rather than restarting it.
4. `TerminalSession` provides input, resize, output, and exit events. Windows uses `WindowsPseudoTerminal` and ConPTY; Unix uses `UnixPseudoTerminal` and a native PTY.
5. `TerminalBuffer` consumes incremental UTF-8/ANSI/VT input and owns styled cells, scrollback, alternate screen, graphics, and protocols. `TerminalView` renders the cell grid through SkiaSharp.
6. `TerminalUiController` composes the declarative shell and owns settings, search, menu, overlay, and status components. The window manager shares configuration reloads and manages independent windows.

The application reads `%APPDATA%\kazeterm\kazeterm.toml` on Windows and `~/.config/kazeterm/kazeterm.toml` on Linux/macOS. Recursive TOML imports have higher priority than the base file; later imports win. `TerminalConfigurationWatcher` observes the primary file and imports, including missing files created later and atomic replacements. Explicit saves preserve unrelated keys and comments. The canonical standalone settings table is `[kaze]`. The former Rust workspace JSON is not migrated; standalone workspace persistence uses the Kaze application-data directory.

## Graphics and platform boundaries

Windows defaults to Direct3D 12; `--backend wgpu` is available there. Linux and macOS use wgpu. Skia draws in CPU memory and the selected backend presents it. The native platform layer supports window chrome, DPI and scaling, and input methods. Windows bundles the ConPTY host for the selected architecture. Unix pseudo-terminals and named shared-memory transfers are implemented; Linux/macOS shared-memory paths are not verified here.

The terminal frame scheduler caps visible rendering at 30 FPS, coalesces output, and waits for native events while idle. The blinking cursor redraws only when it changes, at 2 FPS; minimized windows do not render. Animations and input repeat timing have their own scheduling.

## Validation

```powershell
pwsh -NoProfile -File scripts/check-workspace.ps1
pwsh -NoProfile -File scripts/test-workspace.ps1
dotnet test Kazeterm.slnx
dotnet build Kazeterm.slnx -c Release
```

The PowerShell checker reads solution and project XML; it enforces known projects, allowed project edges, centralized package versions, and VT's GUI independence without restoring packages. Its tests are dependency-free. CI runs the checker, test projects, and NativeAOT publication for all supported targets. The separate [VT NuGet workflow](../.github/workflows/vt-nuget.yaml) tests, packs and publishes the headless package without depending on terminal builds or releases. Its publish job uses GitHub OIDC and NuGet.org Trusted Publishing rather than a stored API key. See [Kitty graphics](kitty-graphics.md) for protocol implementation and test commands.
