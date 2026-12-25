# Repository Atlas: Kazeterm

Kazeterm is a C# / .NET 11 standalone terminal. The Kaze project and namespace names are canonical; the application executable is `kazeterm`.

| Path | Responsibility |
| --- | --- |
| `Kazeterm.slnx` | Application, libraries, tests, and benchmarks |
| `Directory.Packages.props` | Central NuGet package versions |
| `Directory.Build.targets` | Runtime-specific ConPTY and native publish assets |
| `src/Kaze.Terminal/Program.cs` | Command-line entry and native platform registration |
| `src/Kaze.Terminal/Application.cs` | Window lifecycle and standalone composition |
| `src/Kaze.Terminal/Components/` | UI, mouse/keyboard, settings, sessions, and services |
| `src/Kaze.Terminal.VT/` | Headless VT, shell sessions, scrollback, configuration, and protocols |
| `src/Kaze.Terminal.UI/` | Skia terminal rendering, themes, selection, and chrome |
| `src/Kaze.Graphics/` | Direct3D 12 and wgpu surfaces |
| `src/Kaze.Platform/` | Windows, Linux, and macOS native integration |
| `src/Kaze.UI.Framework/` | Reactivity, retained components, layout, embedded Lucide icons |
| `src/Kaze.Workbench.UI/` | Shared workbench shell and split-pane layout |
| `tests/` | Terminal and UI framework tests |
| `benchmarks/` | Terminal scrollback benchmarks |
| `scripts/` | PowerShell boundary checks, packaging, and script tests |
| `assets/` | Kazeterm icon, screenshots, and existing documentation assets |
| `memories/` | Iteration summaries and validation records |

See [the architecture guide](docs/architecture.md) for the dependency policy and platform details.
