# VIP visit lifecycle (SCRUM-63)

Optional VIP visits run next to the regular wave lifecycle and never replace or reset it. Request processing, the VIP UI (S6/S7/S8), rating and rewards are separate tickets. This one provides the lifecycle they plug into.

## States

```
None ──offer──▶ Available ──Accept──▶ Arriving ──notice ends──▶ Active ──Finish / time runs out──▶ Completed ──Close result──▶ None
                   │  ▲                                                                                  
         Maybe later  │ after PostponeWaves                                                            
                   ▼  │                                                                                  
                Postponed                                                                               
   Available ──Decline / expiry──▶ None
```

- **Offers:** an offer appears only from the claimed-wave count, never from wave demand. It never starts by itself.
- **Accept:** prepares one progress entry per configured request. Accepting twice is rejected, so only one active visit can exist.
- **Requests:** they can be recorded only while the visit is **Active**, using `TryRecordVipRequestCompleted(visitId, requestId, quality)`. Unfinished requests never block completion.
- **Completion:** happens once. `VipVisitCompleted` fires on the transition only, never when a completed visit is restored.
- **Closed visits:** each closed visit (declined, expired, completed, or content changed) goes into the history. Its id is never reused.

## Code

| What | Where |
|---|---|
| Lifecycle (pure C#) | `Scripts/Vip/VipVisitManager.cs`, `VipVisitSaveData.cs`, `VipVisitSnapshot.cs`, `VipVisitRules.cs` |
| Persistence and phase-safe saving | `Scripts/Progression/ResortProgressionRuntime.Vip.cs` |
| Scene API for the Home screen and S6/S7/S8 | `Scripts/Integration/ResortGameplayBootstrap.Vip.cs`: `CurrentVipVisit`, `CurrentVipResult`, `TryAccept/Postpone/Decline/FinishVipVisit`, `TryCloseVipResult`, and the `VipVisitChanged` and `VipVisitCompleted` events |
| Tests | `Tests/Gameplay/EditMode/VipVisitLifecycleTests.cs` |

`VipVisitSnapshot` provides the preview timing (`ArrivalSecondsRemaining` and `ArrivalNoticeSeconds`, matching `VipPreviewView.SetArrival`), the visit timer, the guest configuration and each request's progress.

## Saving

- **Save format:** VIP state is stored in `ProgressionSaveData.Vip`. Saves from before this change load it as a fresh state.
- **Phase-safe saving:**
  - Between waves, a VIP change is saved as a normal checkpoint.
  - During an active or paused wave, it is saved together with the active-wave checkpoint, so the wave survives.
  - During the short incoming and resolving transitions, it is saved with the next checkpoint.
- **Failed saves:** if a decision cannot be saved, it is rolled back.
- **Content updates:** a restored visit whose requests no longer match the content (for example, renamed request ids) is closed as `ContentChanged` instead of breaking the save.
- **No VIP config:** without a VIP configuration (save slot previews, cloud validation), the saved VIP state is kept unchanged.

## Timing and placeholders

- **Visit rules:** offer timing lives in the `visitRules` section of `Data/Vip/PlaceholderVipGuests.asset`. Like the content, these are **PLACEHOLDER** values:
  - first offer after 3 claimed waves;
  - 1 wave between visits;
  - Maybe later lasts 1 wave;
  - an offer expires after 2 waves;
  - guests are offered in the order Blogger → Wedding Couple → Investor → Influencer.
- **No decay while away:** offer timing counts claimed waves, so time away from the game never expires an offer.
- **Timers:** the arrival and visit timers run in game time only while the game is running and not paused (`ResortGameplayBootstrap.Update`).
- **Disabling VIP:** remove the asset from `ResortGameplayDependencySource.vipConfiguration` in `Resort.unity` to turn VIP visits off.

## Open points

- **SCRUM-20:** cloud save conflict handling for VIP state. The cloud fingerprint does not include VIP state yet.
- **Request processing:** this ticket only defines its input (`TryRecordVipRequestCompleted`).
- **Rewards and rating:** they read `CurrentVipResult` before `TryCloseVipResult` is called.
