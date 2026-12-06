# CI #16 — transport timeout, 05/12/2026

## Evidence

- Failed main: `fbab85eed3afe7c3c54a6c8a362142734f4a8600`.
- Run: https://github.com/Quana02/PropFlow/actions/runs/47494641259/job/145594878397
- Read the actual authenticated GitHub job log: build passed; unit results were 1 failed, 1,586 passed, 1 skipped. The sole failure was `EmergencyCallTransportTests.Failed_transport_fallback_does_not_crash_activation_and_polling_recovers`, `TimeoutException` at line 48, waiting ten seconds for `ActivateAsync`.
- Release image publication was skipped. No AWS deployment was attempted for this failed run.
- The unchanged local suite passed: 1,587 passed, 1 skipped (`artifacts/ci16-diagnosis/unit-all.log`). The CI timeout has not been reproduced locally; scheduler contention is a hypothesis, not a proven application defect.

## Scoped correction

The live SignalR socket fixture now runs in an xUnit collection with parallelization disabled, so its real connection deadlines do not compete with unrelated CPU-heavy fixtures. Its outer activation/recovery watchdogs allow 30 seconds for CI scheduling overhead; the production five-second connection deadline and three-second retry interval are unchanged.

The fixture also asserts that the server actually rejected a transport request before recovery, waits for the client's connection event instead of polling every 50 ms, and explicitly asserts the recovered connected state. Only the production polling loop may reconnect: the test makes no second activation/start call. The zero-write and null-current-call assertions remain. The authentication session is disposed with the fixture.

No application, workflow, package, runtime, authorization, invoice or mail configuration changes are included.

## Verification

- Targeted live transport test: PASS, followed by five additional consecutive PASS runs (`transport-targeted.trx`, `transport-repeat-1.trx` through `transport-repeat-5.trx`).
- Entire rebuilt unit assembly: **1,587 passed, 1 skipped, 0 failed**, 58 seconds (`artifacts/ci16-diagnosis/unit-final.trx`). The pre-existing skipped test was not enabled or removed by this change.
- Build succeeded. Existing NU1900 warnings report unavailable NuGet vulnerability metadata; no packages were changed.
- `git diff --check` passed for the scoped change.

All test receipts are under `artifacts/ci16-diagnosis/`. Local socket tests require execution outside the restricted sandbox; the initial sandbox run was interrupted before a fixture listener started and is not counted as a test result.

CI on the newly merged commit must still pass all release gates before publication and deployment. A passing local unit suite does not establish that all browser/PostgreSQL release gates passed.
