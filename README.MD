# Kazeterm

A lightweight cross-platform terminal emulator for Windows, Linux, and macOS. Kazeterm is the standalone C# terminal in the Kaze workspace. It uses .NET 11, NativeAOT, Silk.NET, Direct3D 12/wgpu, and SkiaSharp.

## Screenshot

![Screenshot](./assets/screenshots/Screenshot_2026-03-14.webp "Screenshot")

## Run

Install the .NET 11 SDK. The SDK pin is in `global.json`; package versions are managed centrally in `Directory.Packages.props`.

```powershell
dotnet restore Kazeterm.slnx
dotnet run --project src/Kaze.Terminal/Kaze.Terminal.csproj
```

Windows defaults to Direct3D 12. Use `--backend directx12` or `--backend d3d12` explicitly, or select wgpu with `--backend wgpu`. Linux and macOS use wgpu. `KAZE_BACKEND` is also supported; an explicit `--backend` takes precedence. The `KAZE_UI_SCALE` environment variable overrides automatic display scaling; values from `0.75` to `3` are accepted, including percentages such as `125%`. Linux also accepts `KAZE_LINUX_IME_BACKEND`.

On Linux/Wayland, Kazeterm draws its own title bar; drag an empty part of it to move the window. Linux desktops with a StatusNotifierItem host (such as COSMIC) can display Kazeterm in the tray; clicking it restores the most recently focused window. To make the launcher available to the dock, install `assets/linux/kazeterm.desktop` to `~/.local/share/applications/kazeterm.desktop` and place `assets/icons/kazeterm.png` at `~/.local/share/icons/hicolor/608x608/apps/kazeterm.png`. The executable must be on `PATH`.

Unix terminals advertise `TERM=xterm-256color` so nested shells, including PowerShell started from Bash, get reliable cursor movement and completion redraws. Kazeterm's extended terminfo is still installed locally when `tic` is available and can be selected explicitly with `TERM=xterm-kazeterm`.

```powershell
dotnet run --project src/Kaze.Terminal/Kaze.Terminal.csproj -- --help
dotnet run --project src/Kaze.Terminal/Kaze.Terminal.csproj -- --shell pwsh --working-directory . --no-restore
```

Use `--profile <name>` to select a shell profile and `--config <path>` to select a TOML file. `--no-restore` starts without restoring saved terminal tabs and panes. Windows prefers `pwsh`, `powershell`, then `cmd`; Unix uses `$SHELL` or `/bin/sh`.

## Terminal features

- Horizontal or vertical tabs, tab reordering, pinning and groups; recursive horizontal/vertical split panes, directional focus, and pane swapping.
- Native window controls, a resizable tab sidebar, window transitions, a configurable UI style, and a workspace restored between launches.
- Search in screen and scrollback: case sensitivity, whole words, regular expressions, and previous/next navigation.
- Scrollback ring buffer (default) or Ghostty-inspired page buffer; minimap, scrollbar, selection, and clipboard.
- Shell profiles, default profile, per-profile working directories and environment, SSH aliases, and Docker/Podman discovery.
- Kitty graphics: RGB/RGBA/PNG, chunked transfers, zlib, placements and deletion, animation, and named shared memory. See [Kitty graphics](docs/kitty-graphics.md).
- OSC 7 working directories, OSC 8 hyperlinks, OSC 52 clipboard, OSC 133 prompts, and OSC 7501 program status.
- Optional same-user remote control and a configured HTTPS updater with SHA-256 verification.

| Shortcut | Action |
| --- | --- |
| `Ctrl+Shift+T` | New tab |
| `Ctrl+Shift+D` / `Ctrl+Shift+E` | Split right / down |
| `Ctrl+Shift+W` | Close pane |
| `Ctrl+Shift+F` | Search |
| `Ctrl+Shift+N` | New window |
| `F11` | Toggle fullscreen |
| `Ctrl+Shift+C` / `Ctrl+Shift+V` | Copy / paste |
| `Ctrl+F` in Settings | Search settings |

Mouse-aware programs receive mouse input. Hold `Shift` to select locally, Shift+right-click to open the pane menu, or Shift+middle-click to paste. Typing, sending a key, or pasting returns to the live screen; shell output and copying a selection keep the history position.

## Settings and workspace

The shared configuration is `%APPDATA%\kazeterm\kazeterm.toml` on Windows and `~/.config/kazeterm/kazeterm.toml` on Linux/macOS. Existing Kazeterm TOML is read without modifying imported files. The application preserves unrelated keys and comments when it saves. The standalone workspace is stored separately in the Kaze application-data directory as `terminal-workspace.json`. The former Rust workspace format is not supported.

```toml
imports = ["~/kazeterm.windows.toml"]

[colors]
theme = "one"
theme_mode = "dark"

[appearance]
background_opacity = 1.0
background_blur = false

[terminal]
scrollback_lines = 10000
copy_on_select = false

[kaze]
scrollback_mode = "page"
ui_style = "winui3"
transitions = true
ui_font_family = ""
ui_font_size = 18
```

Later imports override earlier imports; imported files override the base file. Relative paths resolve from the declaring file; nested imports are supported. `[kaze]` is the canonical standalone settings table. Explicit saves preserve unknown keys. The settings page can edit profiles, keybindings, theme, UI and terminal fonts, cursor, environment, notifications, and updates. Save applies and persists; Close discards unapplied edits. The primary TOML and recursive imports hot-reload, including newly created files and atomic replacements. Local unsaved conflicts are reported and take precedence over external edits to the same field.

Cascadia Code NF is bundled and selected as the default terminal font; no installation is required. Choose **Font → Font family** to select another installed font, or `System` for the platform monospace font. The UI font remains independent and uses the platform default unless changed.

In **Terminal → Scrollback mode**, choose Ring buffer or Page buffer. `0` disables history in both modes. A negative limit enables unlimited history only in Page buffer mode. History reflows when the terminal width changes. In **Panes → Focus on hover**, enable pointer movement to focus split panes. In **Terminal → Hide mouse when typing**, hide the pointer while typing; moving the mouse shows it again. The independent TOML keys are `[terminal] focus_terminal_on_hover` and `hide_mouse_when_typing`. In **Appearance → UI style**, choose Default or WinUI 3. `ui_style = "default"` restores the original style. Fluent, Solarized, One, and Kanagawa themes are available; `theme = "one"` selects Fluent in shared TOML.

`[colors] minimum_contrast` uses APCA perceptual contrast, from `0` (disabled) to `106`; the default is `45`. Values `60`, `75`, and `90` are progressively stronger targets. Only theme/default and ANSI `0–15` foregrounds are adjusted; explicit RGB, palette indices `16–255`, and decorative separators retain their colors. `[colors] bold_as_bright = true` (the default) uses bright ANSI colors for bold text; set it to `false` to keep the normal ANSI colors.

In **Preferences → Notifications**, enable notifications for terminal bells and OSC 7501 program statuses (`done`, `blocked`, or `error`). Notifications are off by default; ordinary shell commands do not trigger them automatically. Windows sends notifications from Kazeterm itself, without launching PowerShell. Linux requires `notify-send`; macOS uses `osascript`.

In **Appearance**, set **Background opacity** from `0` (fully transparent) to `1` (opaque, the default); terminal and interface text remain opaque. Enable **Blur behind window** to blur the desktop when transparency is active, if supported. The equivalent TOML keys are `[appearance] background_opacity` and `background_blur`. Transparency requires compositor support; blur is supported on Windows and macOS, not on Linux/Wayland. Windows also requires **Settings → Personalization → Colors → Transparency effects**; if that is off, Kazeterm keeps the transparent backdrop without blur. If wgpu cannot present transparent frames on Windows, Kazeterm switches to Direct3D 12 composition when transparency is enabled. Settings and external TOML changes apply to open windows.

### Remote control and updates

Remote control is disabled by default. Enable it in **Settings → Environment** and choose a name. The default name is `kaze-terminal`. See [remote control](.github/docs/event-system.md) for commands and event output. The copied standalone remote protocol differs from the former Rust event system.

To check for updates, configure an HTTPS manifest URL in **Settings → Updates**. The JSON manifest needs `version`, `url`, and a 64-character SHA-256 `sha256`. The download must match the digest and can be one executable or a bundle: `.zip` for Windows or `.tar.gz` for Linux/macOS. The updater does not automatically discover GitHub releases.

## Build and test

```powershell
dotnet build Kazeterm.slnx
dotnet test Kazeterm.slnx
pwsh -NoProfile -File scripts/check-workspace.ps1
pwsh -NoProfile -File scripts/test-workspace.ps1
```

Invariant globalization is enabled for all projects in `Directory.Build.props`; the application and tests use the invariant culture and English resources.

Focused tests and coverage:

```powershell
dotnet test tests/Kaze.Terminal.Tests/Kaze.Terminal.Tests.csproj --filter FullyQualifiedName~TerminalFeatureTests
dotnet test tests/Kaze.UI.Framework.Tests/Kaze.UI.Framework.Tests.csproj
dotnet test Kazeterm.slnx --collect:"XPlat Code Coverage" --results-directory coverage
```

Coverage writes `coverage/**/coverage.cobertura.xml`. Native shell tests launch a shell or PTY; they are separate from headless parser and UI tests. Linux native rendering requires a working X11/Wayland environment and GPU drivers; the tests do not require a visible desktop. Windows native window, Direct3D 12 and wgpu integration tests are opt-in: set `KAZE_TEST_NATIVE_WINDOWS=1` to run them on an interactive Windows desktop with GPU drivers. `KAZE_TEST_NATIVE_WGPU=1` runs just the wgpu integration test and also exercises native wgpu presentation; it checks surface capabilities and the Direct3D 12 transparency fallback. CI records test results and crash dumps for failed test or coverage steps as `test-diagnostics-<runtime>` artifacts. Windows uses ConPTY (Windows 10 1809 or later); builds bundle Microsoft's host for the selected runtime, with the inbox fallback if unavailable. Linux and macOS use native PTYs.

## Publish NativeAOT

```powershell
dotnet publish src/Kaze.Terminal/Kaze.Terminal.csproj -c Release -r win-x64 --self-contained true -o artifacts/terminal-win-x64
pwsh -NoProfile -File scripts/package-terminal.ps1 -Runtime win-x64 -Tag wip
```

Supported CI targets: `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-x64` (Intel), and `osx-arm64` (Apple Silicon). CI uses only Windows hosts: native Windows targets use their matching architecture, and both Linux and macOS architectures are cross-published from Windows ARM64 using `Fallenwood.PublishAotCross` and Zig 0.17.1. CI installs Zig for Unix targets and passes `-p:UseExternalZig=true`; local cross-builds can use the bundled Zig toolchain or install Zig on `PATH` and pass the same property. No Apple SDK is needed. Native Windows targets need the C++ toolchain. For native Linux builds outside CI, install Clang and development headers for zlib, fontconfig, OpenGL, X11, and Wayland. Native macOS builds use Xcode command-line tools. The project generates minimal linker stubs for the macOS system libraries and frameworks; their symbols resolve on macOS at runtime.

The standalone terminal publishes as `kazeterm` or `kazeterm.exe`. The packaging script includes native assets and emits `dists/kazeterm-windows-<arch>-<tag>.zip` or `dists/kazeterm-<linux|macos>-<arch>-<tag>.tar.gz`, with executable permissions preserved even when packaged on Windows. macOS additionally gets `-app.tar.gz` containing `Kazeterm.app` for Finder. The Finder icon fallback is checked in at `assets/icons/kazeterm.icns`. The flat ZIP/tar.gz archives can be used by the updater. Release archives exclude debug symbols (`.pdb`, `.dbg`, `.debug`, `.dSYM`, `.dwarf`, and `.sym`); the publish directory is left unchanged. The old Rust release assets are not compatible with this build.

## Workspace and documentation

The Kaze project and namespace names are canonical. The root solution contains only the standalone terminal and its dependencies. See [architecture](docs/architecture.md), [Kitty graphics](docs/kitty-graphics.md), and [the repository map](codemap.md).

The headless `Kaze.Terminal.VT` package can be installed or packed independently:

```powershell
dotnet add package Kaze.Terminal.VT
dotnet pack src/Kaze.Terminal.VT/Kaze.Terminal.VT.csproj -c Release -o dists
pwsh -NoProfile -File scripts/test-vt-package.ps1 -PackageDirectory dists
```

The package targets .NET 8, 10 and 11 and includes Windows ConPTY assets for x64, ARM64 and x86; it does not depend on the GUI. The dedicated [VT NuGet workflow](.github/workflows/vt-nuget.yaml) builds and tests the package independently of the standalone terminal pipeline. It uploads the `.nupkg` as a GitHub Actions artifact for master pushes, pull requests and manual runs. To publish to NuGet.org, set the `Version` in `src/Kaze.Terminal.VT/Kaze.Terminal.VT.csproj`, then push a separate `vt-v<Version>` tag (for example, `vt-v0.1.0`). The tag must match the project version and triggers only the VT pipeline; ordinary terminal release tags do not publish the VT package.

Configure [NuGet.org Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing) before the first release. Create a GitHub Actions policy for repository owner `fallenwood`, repository `kazeterm`, workflow file `vt-nuget.yaml` (filename only), and leave the environment blank. Select the NuGet.org owner that controls `Kaze.Terminal.VT` and use a package scope that includes `Kaze.Terminal.VT`. Set the GitHub Actions secret `NUGET_USER` to that NuGet.org profile name, not an email address. The publish job requests GitHub OIDC and exchanges it for a temporary NuGet credential immediately before pushing; no long-lived API key is stored in GitHub.

See [the VT package README](src/Kaze.Terminal.VT/README.md) for its API and the [terminal benchmark instructions](benchmarks/README.md).

## License

- Kazeterm is distributed under the BSD 3-Clause License; see [LICENSE](LICENSE).
- The copied Lucide icons use the ISC license in `src/Kaze.UI.Framework/Icons/LICENSE`.
- The bundled Cascadia Code NF font follows the SIL Open Font License in `assets/fonts/LICENSE`; publications include it as `LICENSE-CascadiaCodeNF`.
