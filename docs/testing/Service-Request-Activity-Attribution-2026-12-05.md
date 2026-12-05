# Service request activity attribution

User reported a resident rework decision displayed as a Manager decision, under a fixed “Kết quả Staff gửi” heading.

Diagnosis: backend ResidentCompletionStore already persists the resident PerformedBy, title “Cư dân yêu cầu làm lại”, and RESOLVED → SUBMITTED transition. Manager rework uses the same REWORK_REQUESTED event type but its own actor/title and IN_PROGRESS destination. The Manager UI discarded persisted titles in favor of a type-only label, then reused the Staff-result review UI for every history entry. No production database repair or schema change is needed.

Changes:
- ServiceRequestActivityPresentation uses persisted workflow titles first; legacy rework fallback distinguishes SUBMITTED (resident) from IN_PROGRESS (Manager). Ambiguous legacy events remain neutral rather than assigning a role without evidence.
- Content headings distinguish resident, Manager and Staff workflow actions. Only WORK_RESULT_ADDED is a Staff result. Closing attribution distinguishes resident acceptance from Manager close using their recorded titles.
- Manager timeline, accessible button label and popup subtitle share the same presentation rule. Non-result history opens as “Chi tiết cập nhật”; it no longer shows Staff evidence warnings, acceptance notes/cost text or review controls. Existing result eligibility and backend authorization are unchanged. Actual attached evidence remains available.
- Inspected Staff history (already uses persisted titles) and resident projection (already distinguishes resident rework/acceptance); no changes needed there.

Verification:
- 37 unit tests passed: activity presentation, Manager review and overview coverage. Includes both rework actors, proposal/approval/consent, progress/result, closing, stored titles and ambiguous legacy records.
- Two real HTTP/PostgreSQL fixture integration tests passed: existing Staff completion/Manager rework journey and new Resident rework journey after Manager resolution. The new test checks persisted resident actor/title/SUBMITTED transition, then passes the actual Manager history projection through presentation rules; separately verifies Staff result and Manager resolution actor/heading. Actual login/authorization and database used; isolated evidence/realtime test adapters remain in the existing fixture.
- Client/API/test builds passed. Existing NU1900 package vulnerability-feed connectivity warnings remain; no package/runtime upgrade.
- Evidence: artifacts/request-timeline-layout/attribution-unit.log and attribution-integration.log. git diff --check passed.
- No authenticated browser E2E or AWS change in this task. No production data edits, commit, push or deploy. Owned test runners exited; no API/Web listening host was started.
