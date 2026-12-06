# Resident rework before payment and fresh staff round

User decision: residents may request rework while an approved service invoice is unpaid; accepting completion still requires payment. Reassigned staff must submit a new report/evidence instead of inheriting the previous completed round.

Root causes:
- ResidentCompletionStore applied its payment guard to both acceptance and rework. The resident popup used the same CanDecide gate for both buttons, and the standalone detail hid the result dialog entry while unpaid.
- StaffServiceRequestStore marked every IN_PROGRESS/COMPLETED assignment belonging to the staff as IsFromCurrentAssignment. Reassigning the same staff left the old completed result/evidence marked current, causing StaffServiceRequestWork.Apply to jump to Manager review.

Changes:
- Payment guard runs only for accepted=true. Rework keeps authorization, RESOLVED state, expected resolution timestamp and reason validation. Existing resident-rework transition to SUBMITTED is retained; Manager still reviews/assigns a fresh round.
- Popup has separate rework eligibility. Standalone detail exposes the result dialog for RESOLVED requests regardless of debt. Wording distinguishes payment-gated acceptance from rework. Outstanding old-round invoices also prevent acceptance/rating even when the new round has no additional charge.
- Staff history identifies one current/latest assignment, preferring an active assignment; old completed assignments are retained as history with current flag=false. No old result/evidence is deleted or rewritten. Existing submission and evidence authorization remains per actual assignment.
- No invoice/payment cancellation, write-off, refund, duplicate fee or production data change. Existing round-specific invoice behavior remains intact.

Verification:
- Six HTTP/PostgreSQL fixture cases passed: resident rework with unpaid charge (same/different staff), free rework with same staff, actor attribution journey, Manager-requested rework, and old-result/reassignment protection.
- Fresh responses were passed to the actual StaffServiceRequestWork.Apply method: step 3 after accept, step 4 after new description, step 5 only after new evidence. Manager approval was rejected before the new result and again before new evidence. Old evidence remained historical. Original invoice rows were compared exactly before/after the new free rework round and matched. Unpaid acceptance, invalid short reason and duplicate rework were rejected.
- UI eligibility unit tests cover unpaid/partial/paid/free, invalid statuses, and old outstanding debt with no new charge; review, overview and attribution regressions included. See final unit log for count.
- Initial new integration test used an ID in the GET endpoint that expects requestNumber and failed 404; corrected the test route, then all six passed. This was a harness error, not bypassed validation.
- Dedicated fixture databases only; actual login/session/HTTP and PostgreSQL. Existing fixture adapters isolate evidence storage/realtime delivery. No real email/provider calls.
- No browser E2E or production deployment performed. Build/test warnings include existing NU1900 vulnerability-feed connectivity warnings; no package/runtime upgrade.

Evidence: artifacts/request-timeline-layout/resident-rework-integration.log and resident-rework-unit.log. No commit/push/deploy yet. No local API/Web host was started; test processes exited.
