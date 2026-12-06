# Remote contract draft status — 2026-12-04

## Finding and requested presentation change

The current two-party workflow intentionally keeps a contract in `DRAFT` while the administrator selects the signing mode, places signature fields and reaches the investor-signature step. Requesting an OTP also leaves it in `DRAFT`. Only successful signature finalization moves it to `INVESTOR_SIGNED_DRAFT`; assigning/sending to the resident moves it to `PENDING_RESIDENT_SIGNATURE`, then resident finalization reaches `COMPLETED`.

This applies both to ordinary contract creation and parking-bound drafts. The legacy `PENDING_INVESTOR_SIGNATURE` branch predates that investor-first setup workflow. Its separate UI chip/label remained even though the new setup does not enter it. There is no missing transition merely because the user exits at step 3 without signing.

Per the current user request:

- Removed the separate waiting-for-investor filter chip.
- Legacy unsigned status uses the Draft label/tone in list and detail, including the sidebar. The Draft filter includes both current and legacy values, retaining search/pagination visibility.
- Parking-purchase preparation text now says “Đang chuẩn bị hợp đồng”, covering both waiting for a signature and preparing/sending the contract without exposing the retired contract-status label.
- No backend enum, persisted state, API contract, signing/OTP authorization, expiry, edit/delete eligibility or production records were changed. Internal legacy handling remains for existing contracts; this is not a database status migration.

## New verification

- Four presentation regressions failed before the fix: obsolete filter present, old label in list/detail, legacy contract omitted by Draft filtering (`artifacts/excel-qa/investor-status-red.trx`).
- After the fix, **273 remote/parking unit tests passed**, including those regressions and two controls proving ordinary/parking contracts remain Draft before and after an unconfirmed OTP request (`artifacts/excel-qa/investor-status-green.trx`). Existing legacy signing/send, signed-contract protection and other workflow tests passed.
- **109 JavaScript tests passed** (`artifacts/investor-status-js.log`).
- Final unit-project build and Web publish passed (`artifacts/investor-status-build-final.log`, `artifacts/investor-status-publish-web.log`). Forty existing RenderTree analyzer warnings remain in the test build. An intermediate duplicate legacy sidebar switch arm was caught by compilation and removed before the final passing build.
- Real Web/API/PostgreSQL browser E2E **PASS** (`artifacts/excel-qa/investor-status-e2e.trx`, receipt `artifacts/excel-real-e2e/run-20261204T152049Z-110c126a/receipt.json`). Actual fixture logins, removed status chip, ordinary Draft row, parking signing-mode API returning Draft, cancellation/deletion regression, responsive 390/768/1440 px and light/dark were checked. No API double or request interception was used. JS/console error arrays are empty. Screenshot: `remote-real-list-1440-light.png` in the same evidence directory.
- The fixture database was dropped; owned API/Web/browser processes stopped and ports released. No real OTP email or external cloud-document signing ceremony is claimed. Legacy display/filter behavior is covered by unit tests; the browser fixture does not seed a legacy pending-investor row.

Changes await the normal owner push/main release workflow; no AWS deploy was performed in this task.
