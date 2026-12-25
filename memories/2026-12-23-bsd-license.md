# BSD 3-Clause license and old Rust memories

- Removed 59 tracked historical memories from the former Rust application; retained the current .NET migration and Kaze rename records.
- Replaced the root GPL-3.0 license with BSD 3-Clause and updated the README. Preserved the separate Lucide and Cascadia Code licenses.
- Added the full license to the VT NuGet package and its `BSD-3-Clause` metadata. Added it to direct application publication and ZIP/tar/Finder archives without modifying published input.
- Extended packaging script regressions to check license contents in Windows/macOS ZIPs and the flat and Finder tar archives.
- Validated the workspace checker and PowerShell regressions, inspected NuGet package contents and metadata, and ran the solution tests and whitespace check.
