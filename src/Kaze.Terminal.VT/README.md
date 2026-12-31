# Kaze.Terminal.VT

Cross-platform terminal emulation and native shell sessions. The package has no GUI dependency and supports NativeAOT. The package and namespace are `Kaze.Terminal.VT`. Supported target frameworks are .NET 8, 10 and 11.

Install it from NuGet:

```powershell
dotnet add package Kaze.Terminal.VT
```

```csharp
using System.Text;
using Kaze.Terminal.VT;

using var session = new TerminalSession(workingDirectory: ".");
var exited = new TaskCompletionSource<int>();
session.Output += bytes => Console.Write(Encoding.UTF8.GetString(bytes));
session.Exited += exited.SetResult;
session.Start();
session.Write("echo hello\r");
await Task.Delay(1000);
session.Write("exit\r");
Console.WriteLine($"Shell exited: {await exited.Task}");
```

`TerminalBuffer` accepts incremental UTF-8 and ANSI/VT input, tracks styled cells, the cursor, scrollback and an alternate screen, and exposes `GetCell`, `GetText`, `Resize`, and `Scroll`. A hardware-accelerated 128/256-bit scanner locates ground controls, CSI finals and OSC/APC terminators; it falls back to scalar scanning on unsupported hardware. Printable ASCII runs are written in bulk without per-character parser dispatch. `TerminalSession` provides shell input, key mapping, bracketed paste, resizing, lifecycle events, and the raw `Output` byte event. `TerminalWorkspace` manages multiple sessions and panel visibility without depending on a renderer.

`TerminalBuffer.GetLineWrap(row)` reports whether a screen or scrollback row continues on the next row through automatic wrapping, and whether its final column is padding for a wide character. Terminal selection joins soft-wrapped rows without inserting a newline; explicit line breaks remain in copied text.

For rendering, reuse a `TerminalBufferSnapshot` and call `buffer.Capture(snapshot, visibleRows)` once per frame. It copies visible cells under one lock, retains unchanged screen rows, and exposes consistent cursor and scroll state. `snapshot.RowVersion(row)` identifies a changed row or a different source row; `GetCell` reads the copy without taking the buffer lock.

`TerminalSession.SendKey` and `Paste` return to the live screen when history is being viewed; raw `Write` and incoming shell output do not change the scroll position.

`TerminalBuffer` keeps the newest scrollback rows (default 10,000), and `SetScrollbackLimit` changes the limit at runtime. A limit of 0 disables history in both modes; a negative limit retains unlimited history in Page buffer mode and disables history in Ring buffer mode. `GetCellAt` accepts negative row indexes for history: `-1` is the newest historical row, and `-ScrollbackCount` is the oldest.

`TerminalBuffer` defaults to `TerminalScrollbackMode.RingBuffer`. Use `new TerminalBuffer(scrollbackMode: TerminalScrollbackMode.PageBuffer)` or `SetScrollbackMode` to select the Ghostty-inspired page buffer; switching preserves history and the viewport unless the destination is Ring buffer with history disabled. Its fixed-size pages store contiguous, compact cells and share styles and hyperlinks within each page; a bounded pool reuses page storage. The exact row limit is preserved in both modes for positive limits. In terminal settings choose **Terminal → Scrollback mode**, or set `[kaze] scrollback_mode = "page"` (`"ring"` restores the default).

Run `dotnet run -c Release --project benchmarks/Kaze.Terminal.Benchmarks -- --filter '*TerminalScrollbackBenchmarks*'` from the repository root to compare appending, random reads and round-trip switching for blank, plain and styled output. The timing benchmarks use BenchmarkDotNet's in-process toolchain, a full 10,000-row history, 256 appended rows per invocation and 4,096 random reads per invocation. Run the same project with `-- --memory` for median retained managed bytes at 1,000 and 10,000 rows; this separate measurement includes the 24 active screen rows and excludes output payloads and setup.

`TerminalLayout` manages tabs and recursive split panes. `Exited` reports when a pane's shell exits for tabs currently attached to the layout. `PaneRemoved` reports a removed subtree (including tab closes and detaches); subscribers should release pane-specific state recursively without disposing transferred sessions. `TerminalSearch` searches screen and scrollback, including case, whole-word and regular-expression options. `TerminalConfiguration` provides shell profiles and shared Kazeterm TOML settings only. `TerminalWorkspaceState` provides separate JSON workspace persistence. `TerminalBuffer.Protocols` exposes OSC 7 working directories, OSC 8 hyperlinks, OSC 52 clipboard, OSC 133 prompts and OSC 7501 program status.

`TerminalConfiguration` uses `[kaze]` for standalone fields. `TerminalConfigurationWatcher` observes the primary TOML and recursive imports, including missing files created later and atomic replacements. Subscribe to `Changed` and marshal `Reload` to the UI thread when the configuration is shared with windows. `Reload` returns whether effective settings or errors changed and exposes failures through `Error`; `Save` and `SaveWindowSize` suppress self-triggered reloads. `ConfigurationConflicts` identifies local edits that differ from external edits to the same fields; the local values stay active and explicit saves preserve the disk values for those fields.

`TerminalBuffer.Graphics` parses Kitty APC graphics, including chunked direct RGB/RGBA/PNG transfers, zlib, image IDs and numbers, placement, cropping and deletion. By default placements move the cursor right and down by their cell rectangle; `C=1` explicitly suppresses movement. `TerminalGraphics.SetCellSize` configures pixel-to-cell conversion for inferred placement sizes; `CursorMoveBy` reports column and row movement, and `CursorMove` remains available for row-only subscribers. Re-transmitting an explicit image ID replaces its data and previous placements; omit the ID for independent images, or use `a=p` to place existing data again without replacing its previous placements. Animation supports frame loading/editing (`a=f`), frame composition (`a=c`), playback and loop controls (`a=a`), gapless frames, and feature queries (`a=q,e=f|a|c`). `t=s` reads base64-encoded named shared memory objects (`S` size, `O` offset), including uncompressed raw data and PNG, and zlib-compressed data. POSIX names are passed unchanged to `shm_open`/`shm_unlink`; successful reads unlink the object, while Windows closes only its own mapping handle. `TerminalGraphics.Changed` reports frame changes; `TerminalGraphics.Advance` supports manual timing when constructed with `timerEnabled: false`. The Windows shared-memory path is covered by tests; Linux and macOS are implemented but were not run on those platforms here.

`TerminalBuffer` bounds Kitty placements to the configured scrollback history; clearing scrollback removes historical placements, while clearing the visible display preserves them. Reset removes all graphics data and placements. `TerminalProfileDiscovery` reads SSH hosts and discovers running Docker/Podman containers without modifying them. `TerminalAlacrittyImport` imports common Alacritty TOML settings, and `TerminalKeyBindings` provides customizable action bindings and conflict detection. `TerminalRemoteControl` provides opt-in same-user IPC and removes event subscriptions when a client disconnects; `TerminalUpdate` validates a configured HTTPS update manifest and SHA-256 download and extracts gzip-compressed tar or ZIP bundles.

`TerminalStrings` provides shared UI and diagnostic text from embedded `.resx` resources. English is the only bundled language; `TerminalIds` keeps action names and wire identifiers stable independently of translations.

Windows uses ConPTY (Windows 10 1809 or later); Linux and macOS use a native pseudo-terminal. The NuGet package includes Microsoft's ConPTY host for Windows x64, ARM64 and x86 to forward Kitty graphics sequences; builds from source copy only the selected runtime (or the SDK host architecture when none is specified). When the bundled runtime assets are unavailable, the inbox ConPTY is used. The default shell is `pwsh`, `powershell`, or `cmd` on Windows, and `$SHELL` or `/bin/sh` on Unix. `Start(shell, arguments)` selects a different shell explicitly.

The package uses the BSD 3-Clause License, included as `LICENSE`. The bundled Microsoft ConPTY binaries use the MIT License, included as `ConPTY-LICENSE.txt`.
