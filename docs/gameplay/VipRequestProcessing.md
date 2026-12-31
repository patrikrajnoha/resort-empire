# VIP request processing (SCRUM-66)

A VIP visit has 3 main requests and 1 bonus request. Each request moves through these states. The same states feed the Request Board (S7) cards.

```
MISSING --Fix (Materials)--> READY --Start / Serve All--> IN_PROGRESS --timer--> COMPLETED
```

| State | Meaning |
|---|---|
| **MISSING** | A consumable is missing. Either the Materials are not paid yet or decor is not placed. The request cannot start. |
| **READY** | It can start. Roster gaps (building, Spa, Manager, Specialist) do not block it. They only lower its quality cap. |
| **IN_PROGRESS** | It is running. The remaining time counts down while the visit is active. |
| **COMPLETED** | It is finished and is never restarted. Quality = the cap locked at the start. |

## Rules

- **Durations** come from `VipRequestDefinition.ProcessingSeconds` in the VIP content asset.
- **Fix** pays a MISSING request's `MaterialsRequired`. The Materials deduction and the fixed request are saved in one checkpoint. If the balance is too low or the save fails, nothing changes. Materials are never taken automatically. Buildings, Spa, staff and decor cannot be fixed with Materials. Fix is allowed while the VIP is arriving or during the visit.
- **Start / Serve All:** Start runs one READY request. Serve All starts every READY request with one save and skips MISSING ones. Starting a request twice is rejected.
- **Quality:** the quality cap is locked when the request starts. Full roster → 1. Any roster gap → the request's `UnpreparedQualityCap`. The visit can complete without maximum quality.
- **Speed Up** spends `EnergyBoostCost` Energy and cuts the remaining time by `EnergyBoostTimeReduction` (the existing Speed Up tuning, 3 Energy and 50%). It is allowed once per request and only while the request is in progress.
- **No Workers:** VIP requests never use Worker Allocation (S3). They do not change the wave clock, the guest queues or the active wave.
- **End of visit:** requests that are still in progress when the visit ends are stopped, and they do not count as completed. `VipVisitResult` reports the completed main requests and the bonus request.

## Events and API

| What | Where |
|---|---|
| Rules (pure C#) | `VipVisitManager.TryStartRequest`, `StartReadyRequests`, `TryFixRequest`, `TrySpeedUpRequest`, `Advance` |
| Runtime commands (with saving) | `ResortProgressionRuntime.TryStartVipRequest`, `TryServeAllVipRequests`, `TryFixVipRequest`, `TrySpeedUpVipRequest`, `VipSpeedUpCost` |
| Scene access | the same methods on `ResortGameplayBootstrap`, plus `CurrentVipReadiness` and `CurrentVipVisit` |
| Request finished | `VipRequestCompleted(visitId, request)`. It is raised once, and not again after a load. |
| Visit finished | `VipVisitCompleted(result)` (SCRUM-63) |
| Spending | `TransactionCommitted` with `VipRequestFixed` (`MaterialsBefore`/`MaterialsAfter`) or `VipRequestSpedUp` (Energy) |

`VipRequestState` exposes `InProgress`, `RemainingSeconds`, `Progress` (0–1), `Fixed`, `SpedUp`, `Completed` and `Quality` for the card UI.

## Saving

Each request saves `Fixed`, `InProgress`, `RemainingSeconds`, `SpedUp`, `QualityCap`, `Completed` and `Quality` inside `ProgressionSaveData.Vip`. After a load:

- In-progress requests continue with their remaining time.
- Completed requests stay completed.
- A paid Fix is not charged again.

Contradictory data is rejected as corrupt, for example a request that is both in progress and completed, or a negative remaining time.

Spending commands (Fix, Speed Up) save immediately. They are refused during short wave transitions (incoming → active, completion) so that resources and VIP state never disagree.

## Not in this ticket

The Request Board UI, hiring and purchasing, the Materials income, wave simulation, VIP rating and rewards, and Worker reassignment.
