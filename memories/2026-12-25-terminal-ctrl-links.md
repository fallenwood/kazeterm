# Ctrl terminal links

- Added headless HTTP(S) link detection for plain text and OSC 8 hyperlinks, including wrapped lines, scrollback, punctuation, and wide-cell hit testing. Kept unsupported explicit schemes from opening.
- Added Ctrl-hover underlining and a hand cursor for the hovered link. Either Ctrl key plus a left click opens the link without local selection or application mouse reporting; ordinary clicks retain their behavior.
- Added parser, viewport rendering, and mouse/keyboard regressions. Kept the existing `TerminalView.Draw` overload and preserved the existing scrollback representation for wide-cell padding.
- Validation: `dotnet test Kazeterm.slnx` passed (392 tests across the solution; 3 opt-in Windows native tests skipped); `pwsh -NoProfile -File scripts/check-workspace.ps1` and `pwsh -NoProfile -File scripts/test-workspace.ps1` passed (9 script tests); `git diff --check` passed.
- Ablation: disabled plain URL detection in a temporary copy; all 8 link tests passed normally, while 5 plain/soft-wrap/history cases failed and 3 explicit/invalid controls still passed as expected.
