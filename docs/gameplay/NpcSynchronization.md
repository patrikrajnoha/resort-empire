# Tourist NPC Synchronization

`TouristVisualSpawner` on `IslandContent/TouristVisuals` has **Synchronize With Service** enabled in
the Resort scene. In this mode tourists mirror the wave simulation instead of walking an ambient
loop. Everything is presentation only. The visuals read `CurrentWaveSnapshot`, `NeedCompleted`
and `WaveCompleted` and never call a gameplay command, so demand, queues, service, satisfaction
and rewards are unchanged. With the toggle off, the original ambient loop runs as before.

## What the island shows

| Gameplay state | Tourist visuals |
| --- | --- |
| Wave incoming, boat not docked | No tourists. |
| Guest admitted to service | One tourist per occupied service seat. They walk up from the pier, or step in from the building's queue if guests were waiting. |
| Guests waiting for a seat | The queue line and bubbles from `GuestQueueVisualizer` (see `GuestQueueFeedback.md`). |
| Service finished | That guest leaves the building and walks back to the pier, where the visual is returned to the pool. |
| Wave paused (pause menu, app in background) | Tourists, queues and bubbles freeze in place. Nothing is added or removed. |
| Restored active wave (Continue, or after a relaunch) | After Resume the boat docks, then guests still in service appear directly in their seats or inside their building. The restored queue lines appear immediately. No one walks in from the pier, and nobody is duplicated. |
| Wave complete | Remaining guests walk to the pier. Dissatisfied guests then leave from their building one by one with a sad bubble. |
| Results claimed (`UPGRADE` / `AWAITING_WAVE`) | All tourist visuals are cleared. |

Occupants per building are capped by what the art can show:

| Building | Cap |
| --- | --- |
| Beach Bar | Stools for its level |
| Restaurant | Dining seats for its level |
| Pool | Loungers for its level |
| Reception, Bungalows | `hiddenOccupantLimit` (2): guests are hidden inside |

`synchronizedTouristLimit` (12) caps tourists across the island. Buildings take turns, so one
busy building cannot use every tourist. Every 0.25 s, `TouristOccupancyDirector` compares the
target with the tourists already assigned. Repeated events, pauses and restores therefore
settle on the same picture rather than adding tourists.

## Dissatisfied departures

When the wave completes, `DissatisfiedGuestPlanner` counts the served guests whose wait gave
them less than full marks under the economy's own unit score (`WaveRewardCalculator`). Those
records are the ones the final wave result is computed from. A perfect wave sends nobody.

The count is scaled down to `maxDissatisfiedDepartures` (6) on `GuestQueueVisualizer`. Each
building keeps its share, and every building with unhappy guests shows at least one. Walkers
set off `departureInterval` (0.6 s) apart. They don't count against the tourist limit, so
guests still walking out after their service cannot crowd them out. Departures add no records,
penalties or score changes.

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
   Resume: no extra or duplicated guests.
5. Mid-wave, return to the main menu and press **Continue**, then **Resume**. Once the boat
   docks, in-service guests are already seated or inside, and queues match the Tablet.
6. Let the wave finish with some long waits. Guests walk to the pier, and unhappy guests leave
   with sad bubbles. The results screen's satisfaction and rewards are unaffected.
7. Claim the results: the island is empty for the next wave.
