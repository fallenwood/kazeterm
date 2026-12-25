# Workspace script tests

- Scoped the Windows PowerShell execution-policy override to the child process that runs the temporary compiler argument-forwarding fixture. The parent and machine execution policies are unchanged.
- Fixed the workspace dependency checker to read the project SDK attribute explicitly when a project also declares an additional SDK element. Added fixture coverage for a valid and an invalid main SDK alongside an additional SDK.
- Validation: `pwsh -NoProfile -File scripts/test-workspace.ps1` passed all nine regressions; `pwsh -NoProfile -File scripts/check-workspace.ps1` passed; `git diff --check` passed. The .NET suite was not run because only PowerShell scripts changed.
