# Staff assignment popup viewport fix

User reported the Manager service-request assignment popup exceeded the viewport and required zooming out. User explicitly requested scrolling when there are many staff.

Cause: desktop .manager-dialog had no height limit and .staff-options expanded for every row. The mobile-only rule scrolled the whole popup, including its footer.

Changed only the assignment popup in ManagerServiceRequestDetail.razor and its isolated CSS: bounded flex column using dynamic viewport height, fixed header/footer, scrollable staff list, preserved search and note outside the staff list. Body has an overflow fallback for very low viewports/expanded note/error. Other popups and assignment business logic/API remain unchanged.

Verification:
- Real Chrome layout fixture using actual page/global/AppShell CSS. Before fix, nine staff at 1440×900 pushed footer below viewport; 40 staff had no list scrolling.
- After fix, 42 combinations passed: light/dark, 1/9/40 staff, 1440×900, 1366×650, 768×700, 390×700, 320×480, 960×480 and 640×320 (limited CSS viewport, including a zoom-like case).
- Mouse-wheel input scrolled the 40-staff list; last staff reachable; footer position unchanged; header/footer within viewport; no horizontal overflow.
- Web.Client build passed, zero errors; one existing NU1900 vulnerability-feed connectivity warning. No package upgrade.
- Evidence: artifacts/staff-assignment-layout/before.json, after.json, before/after screenshots at 1440/390 light/dark, build.log. Runner: tests/frontend/staff-assignment-layout.browser.cjs.
- This is a browser layout fixture, not authenticated assignment E2E; assignment submission and production browser zoom/virtual keyboard were not exercised. No API/Web host was started. Test browsers and HTTP servers were closed.
- No commit/push/AWS deployment for this popup fix yet.
