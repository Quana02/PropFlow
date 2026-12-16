# HGT-P01 utility baseline — 06/12/2026

Owner requested a normal baseline preceding November 2026, leaving November for manual abnormal reading entry. Owner explicitly selected **readings only; preserve invoices and debt**. This supersedes the prior no-overwrite rule only for the scoped unbilled HGT-P01 baseline normalization below. Values are simulated test data, not meter observations.

AWS application and postflight passed. Three existing rows were updated under locks after a verified full backup; no usage rows were added. July/August quantities unchanged; September corrected from 3913 kWh/145 m³ (zero starting counters) to 591 kWh/17 m³. July supplies the preceding meter anchor needed for August/September comparability. Its own month lacks a June meter anchor, so it correctly becomes INSUFFICIENT; no analysis result was manually forced.

| Usage month | Electricity previous → current | kWh | Water previous → current | m³ |
|---|---|---:|---|---:|
| July 2026 | 2116.36 → 2731 | 614.64 | 93.32 → 111 | 17.68 |
| August 2026 | 2731 → 3322 | 591 | 111 → 128 | 17 |
| September 2026 | 3322 → 3913 | 591 | 128 → 145 | 17 |
| October 2026, unchanged | 3913 → 4504 | 591 | 145 → 162 | 17 |

Real production worker delivered 3/3 normal UtilityReadingSaved events with zero errors. Persisted August/September analyses are NORMAL for both utilities. November usage row count remains zero. Normalization replay dry-run updated zero rows and enqueued zero events. All financial table snapshots and all unrelated readings were protected in the transaction; apartment invoice projection and full October row also matched before/after. Four hosted services remain healthy with zero restarts. No API/Web process was started locally.

Isolated PostgreSQL rehearsal with actual BillingDbContext, UtilityConsumptionSource, UtilityConsumptionAnalyzer and ML.NET model passed. Synthetic November entry **6504 kWh counter and 222 m³ counter**, using preserved previous counters **4504/162**, gives consumption **2000 kWh / 60 m³**, both HIGH before invoice finalization. This synthetic November row existed only in the disposable fixture, which was dropped.

Resident delivery remains restricted by the real workflow: a finalized invoice, enough reference periods entitled to the same invoice recipient (configured minimum 6), and Manager confirmation. HGT-P01 currently has only one service-fee invoice period, for October usage. October finalized analysis has insufficient entitled history; finalizing November alone does not create six reference periods. No historical invoices, fake recipients, forced NORMAL results, review confirmations, resident notices or utility email were created. November entry can test the Manager pre-final anomaly workflow; complete resident delivery remains outside the authorized readings-only scope.

Backup: `before-p01-utility-20261206T033119Z.dump`; SHA256 `d59f3c850a2c41e48b004201685c053b43c75b30a68dde070317092cfea9452a`, archive list/full read verified. Plan SHA256 `a6fb329c8437be799173d39adcb8953a3e4d0c756a816e0050f33ce8792c41e8`. Server receipt `/home/ubuntu/propflow/evidence/p01-utility-20261206T033119Z.json`. Evidence/tooling in `artifacts/p01-utility-20261206/`. Temporary SSH key removed; original unchanged. No application source change, commit or deployment was performed for this data task.
