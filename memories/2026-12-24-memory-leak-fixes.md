# Memory leak fixes

- Removed closed or detached pane UI state and split-node references, and unsubscribed removed pane output and change listeners without disposing transferred sessions.
- Pruned Kitty bitmap caches when images or placements are removed or buffers switch; bounded historical placements to scrollback and released anonymous image data when its last placement disappears.
- Removed disconnected remote event subscriptions without waiting for another publication.
- Changed memo subscriptions to weak references unless live ordinary effects depend on them, preserving fire-and-forget effects while allowing discarded memos to be collected.
- Added regressions for GC collection, Kitty history and deletion, split/tab transfer, and remote disconnects; documented placement history and layout removal notifications.
- Validation: `dotnet test Kazeterm.slnx --no-restore` passed (338 tests), `pwsh -NoProfile -File scripts/test-workspace.ps1` passed (9 tests), and `pwsh -NoProfile -File scripts/check-workspace.ps1` passed.
