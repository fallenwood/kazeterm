# ADR: Standalone tab groups

The copied standalone terminal uses `TerminalTab.Group`, a nullable group name, in `src/Kaze.Terminal.VT/TerminalLayout.cs`. Group names are case-insensitive and must be unique when renamed. Groups are not separate persisted objects; each tab stores its group name, and an empty group disappears automatically.

## Behavior

- A tab belongs to at most one group. Members are placed together when joining through the supported drag and menu operations.
- A tab can be pinned and grouped; there is no pinned-tab exclusion in the standalone layout.
- Dropping the center of a tab onto another tab creates or joins a group. Dropping by an edge reorders or removes a tab from its group when its destination differs. Dropping into empty tab-bar space removes membership.
- The **Set group** menu lists existing groups and **No group**; it does not create new names. A new group created by dragging receives an automatically generated name.
- The group header and a grouped tab offer rename and dissolve actions. Dissolve removes membership without closing tabs or shells. Renaming an existing group must use a unique nonempty name.
- Cross-window tab transfer transfers the existing session. The transferred tab retains its group name; the destination layout does not synchronize group objects across windows.
- Workspace state restores each tab's group name when workspace restoration is enabled; shell processes are recreated on restart.

See [the glossary](tab-groups-glossary.md) and `tests/Kaze.Terminal.Tests/TerminalUiTests.TabGroups.cs`.
