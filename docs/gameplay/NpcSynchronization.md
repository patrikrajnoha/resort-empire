# Tourist NPC Synchronization

`TouristVisualSpawner` on `IslandContent/TouristVisuals` has **Synchronize With Service** enabled in
the Resort scene. The spawner reads `CurrentWaveSnapshot`, `NeedCompleted` and `WaveCompleted`
to route visitors and display service and queue activity. With the toggle off, tourists follow
the ambient loop.

## What the island shows

The regular waves in `DemoEconomy` schedule 12, 18, 24, 26, 34, 40, 42 and 52 visual
visitors from the docked boat. The visitor schedule uses the wave's 90-second arrival window.
Service needs have their own per-building totals. Each visitor represents a share of
that demand, and the same visual walks from the queue into service when admitted.

| Gameplay state | Tourist visuals |
| --- | --- |
| Wave incoming, boat not docked | No tourists. |
| Guest admitted to service | A visitor disembarks from the docked boat, crosses the pier, and walks to a free seat or steps in from the building's queue. |
| Guests waiting for a seat | Visitors walk to the queue. `GuestQueueVisualizer` uses simulation demand for the queue bubbles (see `GuestQueueFeedback.md`). |
| Service finished | That guest leaves the building and walks back to the pier, where the visual is returned to the pool. |
| Wave paused (pause menu, app in background) | Tourists, queues and bubbles freeze in place. Nothing is added or removed. |
| Restored active wave (Continue, or after a relaunch) | After Resume the boat appears at the dock without sailing in again (no arrival bell), then guests already present are restored in service or queue positions. The remaining scheduled visitors continue to disembark from the boat. |
| Wave complete | Remaining visitors walk to the pier. Sad bubbles can follow departing visitors. |
| Results claimed (`UPGRADE` / `AWAITING_WAVE`) | All tourist visuals are cleared. |

Occupants per building are capped by what the art can show:

| Building | Cap |
| --- | --- |
| Beach Bar | Stools for its level |
| Restaurant | Dining seats for its level |
| Pool | Loungers for its level |
| Reception, Bungalows | `hiddenOccupantLimit` (2): guests are hidden inside |

`synchronizedTouristLimit` (12) caps the fallback presentation used by configurations
without scripted guest counts. Scripted waves reuse pooled figures and limit total pier
arrivals to the configured count. Pause freezes the schedule, and restoring an active
wave resumes the schedule from its checkpoint.

## Dissatisfied departures

When the wave completes, `DissatisfiedGuestPlanner` counts the served guests whose wait gave
them less than full marks under the economy's own unit score (`WaveRewardCalculator`). Those
records are the ones the final wave result is computed from. A perfect wave sends nobody.

The count is scaled down to `maxDissatisfiedDepartures` (6) on `GuestQueueVisualizer`.
Scripted waves display this feedback using visitors already departing from each building.
Configurations without scripted guest counts can show a separate farewell walk.

## New NPC assets (SCRUM-122)

The visuals use the `touristPrefab` and `touristSprites` set on the spawner, so a new character
prefab can be dropped in. If the prefab has a component implementing `ITouristPoseView`, it is
told the pose each time it changes: `Idle`, `Walking`, `Seated` (bar stool) or `Lounging`
(pool). Use this to switch animation clips. The spawner still moves, flips (negative
`localScale.x`) and seats the prefab's `RectTransform`, so animations should not move the root.

## Manual check (Play Mode and Android)

1. Start a wave. No tourists appear until the boat docks. Then guests walk from the pier to
   buildings as service starts.
2. With the debug HUD or the Tablet open, compare each building's in-service count with its
   visible guests: stools at the bar, diners at the restaurant, loungers at the pool.
3. Leave a building unstaffed. A queue forms, and as guests are admitted they step from the
   queue into the building.
4. Open the pause menu, and also send the app to the background on Android: everything freezes.
   Resume: no extra or duplicated guests, and the docked boat does not sail in again
   (`BoatArrivalStateMachine`, SCRUM-111). If the boat was still sailing, it continues from
   where it stopped.
5. Mid-wave, return to the main menu and press **Continue**, then **Resume**. Once the boat
   docks, in-service guests are already seated or inside, and queues match the Tablet.
6. Let the wave finish with some long waits. Guests walk to the pier, and unhappy guests leave
   with sad bubbles. The results screen's satisfaction and rewards are unaffected.
7. Claim the results: the island is empty for the next wave.
