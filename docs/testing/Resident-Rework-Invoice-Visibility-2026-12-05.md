# Existing service invoice visibility during resident rework

User reported the invoice disappeared between the workflow history and result photos during the second processing round.

Cause: resident rework correctly clears the new round's BaseServiceCost/ApprovedAdditionalCost while keeping the earlier invoice in Billing. Both resident detail views rendered the payment card only when those new-round charges were positive. The detail API already returns the existing Settlement, so the invoice itself was not lost.

Fix limited to resident presentation:
- Popup and standalone detail show the payment card if there are current charges OR an existing Settlement (preserving the existing CANCELLED exclusion).
- An existing invoice enables the card's existing loading/polling/payment display even while the rework request is SUBMITTED/IN_PROGRESS; it is not presented as an invoice awaiting new-round approval.
- Popup placement remains below history and above result photos. No invoice/payment/debt edits, new fee, schema or API changes.

Regression coverage added:
- Both views' actual ShowPayment state tested for old invoice plus zero new charges in SUBMITTED/IN_PROGRESS/RESOLVED/CLOSED, genuinely free request without invoice, current charges and cancelled request.
- Existing real HTTP/PostgreSQL rework journey now reads resident details and payment API after requesting rework and after second-round approval, asserting the original invoice ID and 30,000 outstanding remain accessible, alongside existing unchanged-invoice and fresh-Staff-result assertions.

Results: **47 unit tests and 3 HTTP/PostgreSQL fixture cases passed**, zero failures. Client and test projects built successfully, with existing NU1900 vulnerability-feed connectivity warnings; no package/runtime changes. Charged same-Staff/different-Staff cases verified the original invoice ID and full outstanding balance through both resident detail and payment API after reopening and after second-round approval. Existing checks preserved all invoice rows and required new Staff result/evidence.

Evidence: artifacts/request-timeline-layout/rework-invoice-unit.log and rework-invoice-integration.log. No browser E2E, commit, push or AWS deployment in this task. No production data changed. Test runners exited; no local API/Web host was started.
