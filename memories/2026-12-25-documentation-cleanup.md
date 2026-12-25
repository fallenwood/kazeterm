# Documentation cleanup

- Removed obsolete branding and project references from the root and package documentation, architecture guide, contributor guide, wiki template, and migration notes.
- Updated the local configuration wiki example as well; the wiki directory is ignored by Git.
- Runtime and compatibility behavior were not changed.
- Validation: `git diff --check` passed and a case-insensitive documentation search found no remaining references. Tests were not run because only documentation changed.
