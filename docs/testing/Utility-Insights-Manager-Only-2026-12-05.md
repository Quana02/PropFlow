# Utility consumption analysis: Manager-only access

User decision on 2026-12-05: ACCOUNTANT must not view the management utility-consumption analysis screen.

Changes:
- List, detail and Gemini explanation endpoints now require MANAGER plus the existing billing.read policy. Review already requires MANAGER plus billing.configure.
- Both /operations/utility-insights and legacy /finance/utility-insights routes require MANAGER plus billing.read. Keeping the legacy URL does not grant accountant access.
- Removed utility analysis from accountant navigation and hid the embedded reading-analysis component from non-Managers in the meter-entry dialog.
- General billing.read, accountant finance workflows, resident-specific endpoint, notifications and stored data are unchanged.

Verification completed locally:
- 40 unit tests passed: CompactNavigationTests, UtilityInsightUiTests, UtilityConsumptionTests.
- 8 integration tests passed: FinanceAccessTests, UtilityConsumptionHttpTests and Post_pull_utility_operations_check_real_sessions_role_scope_and_persisted_effects.
- HTTP tests verify ACCOUNTANT with finance permission receives 403 for list/detail/explain/review; Manager succeeds; missing Manager permission is denied; resident-only projections remain scoped. The real-session test logs in through actual authentication on a dedicated PostgreSQL fixture; external provider/directory dependencies remain isolated test substitutes. No external mail/Gemini calls or production data changes.
- Client/API/test projects built successfully. Existing NU1900 vulnerability-feed connectivity and BL0006 test-renderer warnings remain. Initial sandbox testhost launch stalled; only verified owned runner PIDs were stopped, then elevated rerun passed.
- git diff --check passed. No browser E2E performed. No AWS deployment, commit or push in this task.
- Release preparation: updated tests/frontend/utility-real-qa.cjs to retain Manager filter/responsive coverage and verify accountant menu absence, denial on both direct URLs, and API 403. node --check passed. Updated browser journey has not yet run locally; CI must execute it before deployment.

Evidence: artifacts/utility-history-20261205/accountant-unit-elevated.log and accountant-integration.log.

Release follow-up 2026-12-05: merged main 75245dab907e2e0a786af2119193d83a10972b95 includes the reviewed changes. CI #14 (47489439980) failed its combined build/test step before publication/deployment. Public job metadata only reports exit 1; authenticated log download is unavailable (403), so exact CI assertion is not independently confirmed. Full local unit suite found one remaining obsolete expectation in ClientAuthorizationRegistrationTests: ACCOUNTANT/MANAGE_FINANCE expected allowed=true. Updated it to false to match the owner's Manager-only rule; policy itself remains unchanged. Initial local full suite: 1579 passed, one failed, one skipped. Evidence: artifacts/registry-release-main-75245da/unit-all.log and unit-all-corrected.log. AWS remains on its previous healthy release; no deployment was applied.

After the test expectation correction, full local unit suite passed: **1580 passed, zero failed, one skipped**, 56 seconds. The skipped SePay real-database opt-in test was not claimed verified. Build completed with existing warnings; no package/runtime changes. The correction must be pushed/merged into main and a new immutable CI release must pass before AWS deployment.
