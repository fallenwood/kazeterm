# Font-metric UI test fixes

- Expanded profile menus to 720 pixels when space permits so long developer-shell names fit wider Linux fonts; other menus retain their existing limit.
- Added single-line font fitting for close-confirmation descriptions and compact settings actions, keeping their full labels inside their available space without changing the system font.
- Ran the three reported regressions against both the system UI font and the bundled wider monospace font; added rendering-bound checks for the close and settings text.
- Validation: focused UI regressions pass (6 cases); `dotnet test Kazeterm.slnx` passes (320 terminal and 7 UI framework tests after pulling the maximized-window change); `pwsh -NoProfile -File scripts/check-workspace.ps1` and `pwsh -NoProfile -File scripts/test-workspace.ps1` pass (6 script regressions).
