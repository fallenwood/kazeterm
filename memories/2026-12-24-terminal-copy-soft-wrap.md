# Terminal copy soft wrap

- Track automatic line wrapping separately from explicit line breaks in active and alternate screens and both scrollback modes.
- Join automatically wrapped rows when copying selected text; preserve explicit newlines and printed spaces, and omit padding for wide characters.
- Added buffer, selection, and clipboard regressions for history, mode switching, wide characters, exact-margin explicit breaks, and reverse selection.
- Validation: `dotnet test Kazeterm.slnx --no-restore` passed (347 tests), `pwsh -NoProfile -File scripts/test-workspace.ps1` passed (9 tests), and `pwsh -NoProfile -File scripts/check-workspace.ps1` passed.
