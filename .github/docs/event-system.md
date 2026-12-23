# Remote control

The standalone terminal uses an opt-in same-user IPC protocol. It is different from the former Rust JSON event source. Enable **Settings → Environment → Remote control** and select a name. The default name is `kaze-terminal`; explicitly configured names continue to work. The wire commands and event format are unchanged.

## Command-line usage

```powershell
kazeterm --remote my-terminal --command ls
kazeterm --remote my-terminal --command new
kazeterm --remote my-terminal --command new-window
kazeterm --remote my-terminal --command focus --target <tab-id>
kazeterm --remote my-terminal --command split --target <tab-id> --text down
kazeterm --remote my-terminal --command send --target <tab-id> --text 'echo hello'
kazeterm --remote my-terminal --command get --target <tab-id>
kazeterm --remote my-terminal --command move --target <tab-id> --text 1
kazeterm --remote my-terminal --command close --target <tab-id>
kazeterm --remote my-terminal --command events
```

`--target` accepts a tab ID or display title. `move` takes a zero-based destination window index in `--text`; `split` uses `down` or defaults to a right split. `events` streams tab ID followed by base64 output. The standalone terminal uses a named pipe on Windows and a Unix-domain socket on Linux/macOS. Unix sockets use a per-user directory under the temporary directory, falling back to `/tmp` when that path would exceed the platform limit. The protocol is line-delimited JSON; `TerminalRemoteRequest` defines `command`, `target`, and `text`.

The remote server runs in the primary application window. It is not enabled by default and is not a network service. See `src/Kaze.Terminal.VT/TerminalRemoteControl.cs` and `src/Kaze.Terminal/Components/TerminalServices.cs`.
