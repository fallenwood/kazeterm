# Fix Multi-Tab Group Contiguity and Redesign Tab Group UI

- Fixed tab group ordering and drag-and-drop handling so groups hold more than two tabs reliably:
  - `TerminalLayout.Add` and `TerminalLayout.AttachTab` now insert grouped tabs after the last existing member of the same group, keeping duplicated and cross-window grouped tabs contiguous.
  - `TerminalLayout.PlaceTab` and `TerminalLayout.Restore` now enforce group contiguity when tabs join, leave, or move between groups.
  - `TerminalMouseController.TabDrop` and `TryGapDrop` now clearly distinguish dropping **before a group** (outer leading edge of the group header, which draws an accent insertion line outside the group header and keeps/sets the tab ungrouped before the group) from dropping as the **first tab inside a group** (header-to-first-tab gap or leading edge of the first member tab, which draws the group outline plus a group-colored insertion line inside the container and inserts as the first member).
  - Added `Ungroup` flag on `TerminalTabDrop` so dragging an existing group member onto the leading edge of its own group header cleanly ungroups and places it immediately before the group, while dragging it onto the first member tab's leading edge reorders it to first within the group.
- Redesigned tab group UI in `TerminalChromeComponent` and `TerminalChrome`:
  - Replaced the cramped inline header that overlapped the first grouped tab with a dedicated colored group label pill (`GroupHeaderWidth`, `GroupLabelForeground` with >=4.5:1 contrast, and hover outline).
  - Added a subtle tinted group container (`GroupTint`, disabled for high-contrast themes) with a bottom accent rail in horizontal mode and a continuous left rail with indented members in vertical mode.
  - Added variable-height vertical tab scrolling (`TerminalChrome.VerticalTabOffset`) to account for vertical group header rows, excluded group headers from title-bar window drag, and updated group drag preview to draw both the full group outline and an inner insertion line showing exact target position inside the group.
- Added regression tests in `tests/Kaze.Terminal.Tests/TerminalUiTests.TabGroups.cs` covering 3–5 tab groups via center drops, inner-edge drops between group members, before-group vs. first-inside-group distinction (for both ungrouped and already-grouped tabs), vertical header-row and header-gap drops, gap drops, padding/rail drops, duplication, group-to-group moves, and group header UI/contrast checks.

## Validation

- `dotnet test Kazeterm.slnx`: passed (`Kaze.UI.Framework.Tests`: 9 passed; `Kaze.Terminal.Tests`: 413 passed, 4 skipped Windows-native interactive tests).
- `pwsh -NoProfile -File scripts/check-workspace.ps1`: passed.
- `pwsh -NoProfile -File scripts/test-workspace.ps1`: passed (9 workspace and packaging tests).
- Hands-on GUI visual inspection was not performed in this headless session.
