# Tab groups glossary

| Term | Definition |
| --- | --- |
| Tab | A terminal workspace item containing one or more split panes. It may have one group name or none. |
| Group | Tabs with the same case-insensitive group name in a layout; no separate object or color is stored. |
| Group label | The visible group name in the tab bar. It offers rename and dissolve actions. |
| Join group | Drop a tab at the center of a grouped tab or select an existing group in the tab menu. |
| Remove from group | Select **No group**, or drop the tab at an ungrouped edge or into empty tab-bar space. The session is preserved. |
| Dissolve | Clear the group name on all its tabs, preserving tabs and sessions. |
| Pinned tab | A tab marked as pinned. Pinning does not remove its group. |
| Cross-window transfer | Move an existing tab and live shell to another window; group names are not synchronized across windows. |
| Workspace restoration | Restore tab group names and layout when enabled. Shells restart rather than surviving process exit. |

See [the tab groups ADR](tab-groups-adr.md).
