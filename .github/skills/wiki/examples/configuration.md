The standalone terminal uses `kazeterm.toml`. On Windows the path is `%APPDATA%\kazeterm\kazeterm.toml`; on Linux and macOS it is `~/.config/kazeterm/kazeterm.toml`. The app shares this file with existing Kazeterm settings. The `[kaze]` table contains the standalone-only fields; the legacy `[silky]` table is still accepted.

The config file can be opened from the terminal menu or settings. Hot reload observes the primary file and recursive imports. Imported files have higher priority, and later imports override earlier ones; imported files are never modified by the settings editor.

## Configuration sections

### Terminal

| Key | Type | Default | Description |
| --- | --- | --- | --- |
| `terminal.scrollback_lines` | integer | `10000` | Positive limits retain that many rows; `0` disables history. Negative values enable unlimited history only in Page buffer mode. |
| `terminal.copy_on_select` | boolean | `false` | Copy selected text automatically. |
| `kaze.scrollback_mode` | string | `"ring"` | Choose `"ring"` or `"page"`. |

### Appearance

| Key | Type | Default | Description |
| --- | --- | --- | --- |
| `colors.theme` | string | `"one"` | `"one"` is Fluent; `"one-dark"`, `"kanagawa"`, and `"solarized"` select other theme families. |
| `colors.theme_mode` | string | `"dark"` | `"dark"` or `"light"` selects a variant when available. |
| `kaze.ui_style` | string | `"default"` | `"default"` or `"winui3"`. |
| `kaze.ui_font_size` | number | `18` | Interface font size from `8` to `32`. |

Use `src/Kaze.Terminal.VT/TerminalKazeConfiguration.cs` and `TerminalConfiguration.cs` as the source of truth when adding more fields.
