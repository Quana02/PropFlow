# Manager request timeline height and realtime scroll

User request: match the processing timeline height to the request information card, scroll older events upward inside it, show latest at the bottom initially and automatically return to latest on each new realtime activity even when currently scrolled up.

Implementation:
- ManagerServiceRequestDetail keeps its existing realtime refresh queue and API. Backend activities already sort by CreatedAt then Id; that order is retained.
- Page-scoped JS module observes the actual request-overview height and activity DOM. The timeline card height follows the information card, including resizing after AI/description changes. Only the list scrolls; its header remains visible.
- Initial population, request navigation and changed activity IDs scroll to the end. Unrelated renders preserve an older-history reading position. New activity explicitly overrides that position as requested.
- Page disposal disconnects observers, cancels the animation frame and releases JS references. No global document query, page scroll-to-bottom or periodic polling added.

Verification completed:
- Web.Client build passed (zero errors; existing NU1900 feed warning).
- Eleven unit tests passed: realtime refresh queue, service-request realtime authentication/notifier/token tests and ManagerRequestOverview tests.
- Real Chrome fixture used the actual JS module and page/AppShell CSS: 20 cases passed at 1440/1024/768/390/320 widths, light/dark, 500/900px reference card heights. Confirmed matching height, bottom on load, wheel scroll to older events, stable position for unrelated mutations, two successive new-activity inserts forcing bottom, resize synchronization, no horizontal overflow or JS exceptions. Observer disposal stopped further scrolling.
- First fixture run had a cold-browser initial-frame timing failure; added compositor warm-up/settling before assertions and reran all cases successfully. No assertion was removed.
- Evidence: artifacts/request-timeline-layout/receipt.json, screenshots, build.log, unit.log. Runner: tests/frontend/request-timeline-layout.browser.cjs.
- Limits: browser fixture inserts activity DOM to exercise actual presentation observers. This task did not run an authenticated multi-browser SignalR delivery E2E or change a production service request. Existing realtime queue behavior was verified separately by unit tests; transport code was unchanged.
- No commit, push or AWS deployment in this task. All owned test browsers/HTTP servers/test runners closed; no API/Web host started.
