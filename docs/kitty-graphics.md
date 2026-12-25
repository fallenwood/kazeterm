# Kitty graphics

Kazeterm uses the copied standalone `Kaze.Terminal.VT` Kitty implementation. This is not a claim of full Kitty compatibility. The terminal viewport in `Kaze.Terminal.UI` paints stored images on top of the terminal grid; the VT project itself remains GUI-independent.

## Implemented

- Incremental APC parsing and direct RGB (`f=24`), RGBA (`f=32`, default), and PNG (`f=100`) transfers.
- Chunked transfers (`m=1`), bounded base64 chunks, and zlib-compressed raw pixels or PNG (`o=z`).
- Image IDs (`i`), image numbers (`I`), placements (`p`), cropping (`x,y,w,h`), sizing (`c,r`), offsets (`X,Y`), z-index, and deletion.
- `a=t` transmits without display; `a=T` transmits and displays; `a=p` places existing data; `a=q` validates without storing an image; `a=d` deletes.
- `C=1` keeps the cursor in place. The default moves the cursor by the placement cell rectangle; omit `i` to display independent images, or retransmit an explicit ID to replace that image and its placements.
- Animation frame loading and editing (`a=f`), composition (`a=c`), playback and looping (`a=a`), and feature queries (`a=q,e=f|a|c`).
- Named shared memory (`t=s`) supports `S` (size) and `O` (offset), raw pixels/PNG, and zlib. POSIX objects are unlinked after reading; Windows mappings are closed. The Windows shared-memory path is covered by tests; Linux/macOS are implemented but were not verified here.
- Storage limits, bounded transfer data, quiet/response flags, and stable ASCII error codes.
- Placements in scrollback are bounded by the terminal's configured history. Clearing scrollback removes historical placements; clearing the display preserves them. Reset clears all placements and image data.

## Example

Send a four-color image in PowerShell without covering the next prompt:

```powershell
[Console]::Write([char]27 + '_Ga=T,f=32,s=2,v=2,c=20,r=10,q=2;/wAA/wD/AP8AAP////8A/w==' + [char]27 + '\')
```

Omit `C=1` (or use `C=0`) for cursor movement. To place existing data without replacing previous placements, use `a=p,i=42,c=20,r=10,q=2` without a payload.

## Implementation and tests

- `src/Kaze.Terminal.VT/TerminalGraphics.cs`: command parsing, decoding, storage, placements, deletion, and protocol responses.
- `src/Kaze.Terminal.VT/TerminalGraphicsAnimation.cs`: frame loading, editing, composition, and playback.
- `src/Kaze.Terminal.VT/TerminalGraphicsMemory.cs`: named shared memory.
- `src/Kaze.Terminal.UI/TerminalView.cs`: viewport painting and selection interaction.
- `tests/Kaze.Terminal.Tests/TerminalFeatureTests.cs`: protocol, image, animation, shared memory, and integration regressions.
- `tests/Kaze.Terminal.Tests/TerminalViewTests.cs`: viewport and selection tests.

```powershell
dotnet test tests/Kaze.Terminal.Tests/Kaze.Terminal.Tests.csproj --filter FullyQualifiedName~TerminalFeatureTests
dotnet test tests/Kaze.Terminal.Tests/Kaze.Terminal.Tests.csproj --filter FullyQualifiedName~TerminalViewTests
```

The tests are local regressions, not Kitty's own test suite. Native visual parity, platform-specific shared memory, and all graphics edge cases are not claimed. The former Rust graphics documentation described a different implementation and is not current.
