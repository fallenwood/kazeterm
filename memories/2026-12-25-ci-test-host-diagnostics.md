# CI test host diagnostics

- Confirmed the GitHub run aborted in the Windows ARM64 test host after 115 passing terminal tests; the runner did not identify the crashing test or publish a dump.
- Made native Windows window, Direct3D 12, and wgpu integration tests explicitly opt-in so headless CI does not exercise desktop APIs. Enabled tests now fail when Windows cannot enumerate monitors or provide a desktop instead of silently returning.
- Added per-test console output, TRX results, and crash-only mini dumps to PR and release test/coverage steps, plus failure-only diagnostics artifacts and workflow regression checks.
- Validated the full solution on Windows ARM64: 382 passed and 3 native integrations skipped by default. Explicitly enabled Windows and wgpu integration tests: 14 passed, including native wgpu presentation. Both PowerShell workspace scripts passed; `git diff --check` passed.
- Also ran the CI-style coverage command locally; it passed and emitted both TRX results and Cobertura XML.
- The hosted runner crash itself was not reproduced locally, and the GitHub workflow was not rerun.
