# VIP readiness and quality limits (SCRUM-65)

One shared evaluation says how well the resort is prepared for a VIP visit. The VIP Preview (S6) uses it before Accept and the Request Board (S7) uses it during the visit. Both read the same data through the same rule, so they always agree.

## Two kinds of requirements

| Kind | What it covers | Effect when missing |
|---|---|---|
| **Consumable** | Materials and decor | The request is **MISSING** and cannot start. Materials are resolved with **Fix**, which the player pays explicitly (SCRUM-66). Missing decor cannot be fixed with Materials. |
| **Roster** | Required building (including **Spa**), Managers, Specialists | The request stays **READY** but its **quality cap** drops to its configured `UnpreparedQualityCap`. Roster gaps never block Accept or completing the visit. |

- **Separate from state:** quality restrictions are not a request state. A request can be READY and restricted at the same time.
- **Readable reasons:** every gap has a reason the player can read, for example "Spa not built", "Chef not hired", "Butler not hired", "Needs 2 Materials (you have 1)" or "Decor 'wedding_arch' not placed".
- **No new currency:** Materials are the only consumable currency.
- **Never automatic:** a request that needs Materials stays MISSING until the player pays its Fix, even when the balance covers it. `CanFix` tells the UI whether the balance covers the cost. Each Fix is paid once and saved with the request.
- **Unknown requirements:** an unknown venue or role, a missing list, or an invalid cap is treated as missing. It never grants full quality. An invalid cap becomes 0.
- **Read only:** the evaluation never hires staff, buys buildings or spends Materials.

Processing, Fix, Serve All and Speed Up are described in [VipRequestProcessing.md](VipRequestProcessing.md).

## API

| What | Where |
|---|---|
| Evaluation rule (pure C#) | `Scripts/Vip/VipReadiness.cs`: `VipReadinessEvaluator.Evaluate(guest, resortState, requestProgress)` |
| Resort input | `Scripts/Vip/VipResortState.cs` |
| Current visit | `ResortProgressionRuntime.EvaluateVipReadiness()`, `CaptureVipResortState()`, `Materials` |
| Scene access for S6/S7 | `ResortGameplayBootstrap.CurrentVipReadiness` |

Per request (`VipRequestReadiness`):
- `State`: Missing, Ready, InProgress or Completed.
- `ConsumableShortages`, `FixMaterialsCost` and `CanFix`.
- `QualityRestrictions` and `QualityCap`, the value the VIP satisfaction calculation should use. Once a request starts, its cap is locked, so later roster changes do not change it.
- `MissingVenues`, `MissingManagers`, `MissingSpecialists`.
- `ShortageSummary` and `RestrictionSummary`, which match the UI fields `ConsumableShortage` and `QualityRestriction`.

Readiness is recalculated on every read. Re-read it after resources, buildings or the visit change.

## Where the data comes from today

| Requirement | Source | Status |
|---|---|---|
| Ordinary buildings | Building system (`BuildingStateSnapshot.IsOwned`) | Live |
| Materials | Saved Materials balance (`ProgressionSaveData.Materials`) | Live |
| Spa | Not in the building system yet (SCRUM-136 added visuals only) | Always missing, so Spa requests are always quality-limited |
| Managers and Specialists | No roster yet (SCRUM-16) | Always missing, so staff requirements are always quality-limited |
| Decor | No decor system yet | Always missing, so requests that need decor are MISSING |

When those systems exist, fill them in in `ResortProgressionRuntime.CaptureVipResortState()`. The evaluation rule doesn't change.

The placeholder VIP content (`Data/Vip/PlaceholderVipGuests.asset`) has four requests that need decor. Until decor exists they always show as MISSING. Either remove their decor requirements or add decor before playtesting.
