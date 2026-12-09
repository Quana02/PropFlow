# CI #17: bounded deployment checksums — 05/12/2026

## Verified result and production state

[CI #17](https://github.com/Quana02/PropFlow/actions/runs/47496224377) passed for main `b5007525fd69ac1fc444c4a3cff69d315ce09af4`, including the live transport recovery regression, PostgreSQL tests, migration rehearsal and browser E2E. Published image manifests, platform/source labels and release script were verified against Git.

Deployment did **not** complete. The original script backed up the database and failed during pre-migration table checksums. It reported `FAILED_PREVIOUS_IMAGES_RESTORED`, `additiveMigrationsRetained=false`, `databaseRestored=false`. The previous main `3745072757973b56715473273012eff062058625` remains deployed. API/Web/database/nginx were subsequently confirmed healthy; migration checkpoints, secrets and nginx hashes were unchanged.

PostgreSQL logs identify a process terminated by signal 9 while running the aggregate checksum of `administration.audit_logs`, followed by PostgreSQL recovery. The database container changed to `OOMKilled=true`; its memory limit is 384 MiB, on a 2 GiB host without swap. Do not treat the historical OOMKilled flag as proof that the database remains down.

## Correction

The script previously built and sorted a JSON array containing every full row of each table. Audit payloads can include large content, making memory usage grow with the whole table.

The replacement hashes each projected JSON row with SHA-256 in PostgreSQL, sorts only fixed-size hashes, and streams them into a counted SHA-256 fingerprint in Python. Duplicates remain significant; row ordering is irrelevant. Existing approved migration projections/exclusions remain unchanged. Every row is still checked. The query runs read-only with `work_mem=4MB`, a 120-second statement timeout and five-second lock timeout. Errors and malformed/incomplete output fail closed without exposing row data.

No RAM limit, packages, runtime, application business logic, mail settings or data were changed. No verification gate is bypassed. The updated script must be merged and included in a newly verified release bundle before deployment; the local script is not substituted into the old CI #17 bundle.

## Verification

- Nine tests passed, including a real owned PostgreSQL fixture with 600 rows of roughly 64 KiB each, limited to `work_mem=1MB`. Tests cover ordering, changed/deleted/duplicate rows, approved projections, Unicode, empty tables, Windows/Linux line endings, failed SQL and malformed/partial streams. The fixture is dropped only after its unique ownership marker is checked.
- The CI workflow now executes these tests against its existing isolated PostgreSQL service.
- Read-only AWS probe using the new helper on the actual failing audit table: **49,005 rows, 0.825 seconds**, successful fingerprint. Production entry point disabled for this probe; no deployment or writes performed.
- Evidence: `artifacts/registry-release-47496224377/`: CI/image receipts, failed apply output, rollback health, resource diagnostics, redacted PostgreSQL events, local fixture test log and bounded audit probe.

Pending: full CI on the new merged commit, deployment, and post-deployment smoke checks. CI #17 success alone is not deployment success.
