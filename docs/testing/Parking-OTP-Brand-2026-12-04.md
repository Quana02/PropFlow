# Parking draft cancellation, OTP markup and role branding — 2026-12-04

## Scope and diagnosis

This report records tests performed for the five screenshots in the current request, separately from earlier release reviews. Changes are local; no AWS deployment, demo database changes, package/runtime changes, commit or push occurred.

- Both signing roles use `RemoteSignatureOtpModal`. Its inline `minh@if` text was emitted literally by Razor. Two HtmlRenderer cases (masked email and no email) reproduced the defect before the fix.
- Deleting a parking contract draft previously wrote a tombstone and relied on periodic parking reconciliation. It did not synchronously cancel the purchase reservation. A new deletion test failed before the fix.
- Draft deletion now cancels the matching purchase, releases the spot and removes the draft document in the same PostgreSQL transaction as contract deletion. Ownership, buyer and unsigned-draft checks remain enforced. The worker still reconciles legacy tombstones. Signed contracts remain protected from draft deletion.
- Removed plate/handover display rows from Resident and management parking-map cards, and their Resident/Manager purchase summary. Staff operational actions and vehicle/handover data are preserved.
- Replaced the header brand P with the existing PropFlow SVG in the internal shared shell and Resident header, covering ADMIN, MANAGER, ACCOUNTANT, STAFF and RESIDENT. User initials and the parking P symbol are unchanged.

## New verification results

| Check | Result | Evidence |
| --- | --- | --- |
| Regression before fix | 3 expected failures | `artifacts/excel-qa/parking-ui-red.trx` |
| Complete solution build | PASS, 0 errors; 40 warnings | `artifacts/parking-ui-final-build.log` |
| API + Web publish | PASS | `artifacts/parking-ui-publish-api.log`, `artifacts/parking-ui-publish-web.log` |
| Unit suite | 1545 passed, 1 skipped | `artifacts/excel-qa/parking-ui-final-unit-elevated.trx` |
| Architecture suite | 64 passed | `artifacts/excel-qa/parking-ui-architecture.trx` |
| PostgreSQL parking and remote-contract concurrency | 8 passed | `artifacts/excel-qa/parking-ui-postgres.trx` |
| Actual browser + Web/API/PostgreSQL fixture | PASS | `artifacts/excel-real-e2e/run-20261204T141113Z-ae7a64d9/receipt.json` |
| Focused browser confirmation of loaded “Đã hủy” row and no signing action | PASS | `artifacts/excel-real-e2e/run-20261204T141746Z-d7cb9fe9/receipt.json`, `artifacts/excel-qa/parking-ui-verified-browser.trx` |

The PostgreSQL tests cover wrong Admin/buyer rejection, rollback preserving Signing + RESERVED, commit changing to Cancelled + AVAILABLE, worker compatibility and existing concurrency protections. Unit tests cover the actual OTP component rendering, deletion restrictions, unrelated contracts and code counters.

The browser journey uses real HTTPS login, actual Web/API and a dedicated disposable PostgreSQL database, with no API double/interception. It creates a parking request and a two-party draft, deletes through the contract list, and confirms immediate CANCELLED, `hasContractDraft=false` and AVAILABLE through the real APIs. The fixture deliberately has no external document-storage credentials: its expected storage 503/retry behavior is also tested; a completed external PDF signing ceremony is outside this journey.

Real logins verified the logo image loads for five roles. Light/dark screenshots cover 390/768/1440 px for parking, internal shells and Resident. Browser evidence has empty `jsErrors` and `consoleErrors`. The first draft-deletion screenshot was captured too early during navigation; its API assertions passed, but that image is not accepted as proof of the rendered cancellation label. A focused rerun waits for a loaded purchase row with the actual “Đã hủy” label before capturing it. Its initial attempt (`run-20261204T141522Z-d4df38f5`) timed out on a case-sensitive `aria-busy=false` test selector even though the failure screenshot showed “Đã hủy”; the selector was corrected to wait directly for the cancelled purchase row. No product behavior was changed for this test correction.

One existing SePay real-database unit test was skipped by its opt-in gate; it is not claimed as verified here. An initial sandbox unit run could not connect to its testhost loopback socket and was aborted; the elevated rerun above completed successfully. No actual OTP was sent, no Gmail delivery claim is made, and no production purchase was altered.

The E2E receipts verify that their fixture databases were dropped, owned API/Web/browser processes were stopped and their ports released. Detailed browser results, network records, screenshots and cleanup evidence are adjacent to each receipt. The accepted cancellation screenshot is `artifacts/excel-real-e2e/run-20261204T141746Z-d7cb9fe9/parking-deleted-draft-no-stale-signing-action.png`.

## Dashboard follow-up and release handoff

Removed the hard limit of three records from both dashboard previews. Both cards now use the available body height with independent native scrolling and fixed header/footer. Mobile cards shrink when there is little content. No API, query filter, authorization or database schema changed.

- Web build: PASS, 0 warnings/errors (`artifacts/dashboard-fill-build.log`).
- Browser layout fixture using current global and compiled scoped CSS: 48 combinations passed (320/390/760/820/1024/1440 px, light/dark, short/long/few records).
- Native mouse-wheel down/up verified over both lists at 390/1440 px and in both themes, with stationary footers (`artifacts/dashboard-wheel-browser.log`). This is a layout/interaction fixture, not a new authenticated dashboard E2E.
- Owned browser PID 15724 stopped; ports 51293/51295 released.

Release request check: GitHub main still resolves to `b0f784f50d3ad6fd866bba14516700b3276eb2fc`; these changes remain uncommitted on local `feature/fe02-resident-management`. Therefore no main-based CI artifact contains these fixes yet. Preserve the owner-managed commit/push/PR flow, then build and deploy the resulting immutable main SHA.

Include the tracked source/test changes for this task and `docs/requirements/FE-04-Parking-Workspace.md`, plus these new files:

- `tests/PropFlow.UnitTests/RemoteSignatureOtpRenderingTests.cs`
- `docs/testing/Parking-OTP-Brand-2026-12-04.md`

Do not bulk-add the pre-existing untracked deployment scripts, datasets, backups or artifacts. The earlier `docs/deployment/cicd-guided-release.md` working-copy change is separate from these application fixes.
