# Tourist NPC Synchronization

`TouristVisualSpawner` on `IslandContent/TouristVisuals` has **Synchronize With Service** enabled in
the Resort scene. The spawner reads `CurrentWaveSnapshot`, `NeedCompleted` and `WaveCompleted`
to route visitors and display service and queue activity. With the toggle off, tourists follow
the ambient loop.

## What the island shows

Regular waves still schedule 12, 18, 24, 26, 34, 40, 42 and 52 pier arrivals over their
90-second arrival windows. A visitor can be a representative of one real need, or
disembark without joining a service when the island has no available presentation
slot. The schedule and NPC pool do not create or complete gameplay demand.

| Gameplay state | Tourist visuals |
| --- | --- |
| Wave incoming, boat not docked | No tourists. |
| A need is admitted directly | If selected for display, a visitor walks from the boat towards its service position. |
| Guests are waiting for seats | Representatives use distinct authored queue positions in FIFO order. If a line runs out of room, the tablet still shows the full count. While they stand in line they take turns checking a phone and taking photos. |
| A need waits or is admitted between boardings, or during drain (SCRUM-139) | A visitor already ashore takes it: one walking back to the pier, or, while fewer figures are ashore than have boarded, a figure from the pier landing. This never counts as a boarding. |
| A represented waiting need is admitted | The same tourist follows the route from the line into service. A Worker transfer alone does not remove anyone from the line. |
| Service finishes | Its representative releases the position and returns to the pier, even if it was still walking. A Bar guest clears the drink prop immediately. |
| Wave paused | Tourists, queues and bubbles freeze in place. |
| Restored active wave or reopened island | The boat docks without replaying the arrival. Once presentation can resume, existing services are seated or hidden directly and waiting representatives appear in their queue positions. Only future scheduled visitors disembark. |
| Wave complete, then results claimed | Departures can finish behind the result view. Claiming the result clears any remaining visuals. |

The spawner reads FIFO waiting IDs and occupied service IDs from a read-only wave
snapshot. A visual is bound to at most one live need. Exact completion notifications
release the corresponding view, while snapshots reconcile progress across late frames,
pauses and reloads. The NPCs do not own service progress, and no new data is stored in saves.

| Building | Physical presentation |
| --- | --- |
| Reception and Bungalows | Enter and disappear inside. Hidden representatives follow the real seat count (at least two), so a guest admitted from the line keeps their figure. |
| Restaurant | Uses existing stairs, table positions and dining visuals. |
| Beach Bar | Uses the existing stools, excluding the cat's reserved stool. Only a seated representative of an active Drink service holds a drink. Line slots behind the front lie outside the walkable map: newcomers walk to the front slot and along the line, and the line steps forward slot by slot. |
| Pool | Uses the existing 3/5/7 lounger layouts for represented Relax services. |

The island marker displays the **gameplay** occupied-seat count and capacity, even
when artwork or the visitor budget can show fewer figures. The fallback for waves
without a scripted visitor count still uses the configured presentation limit of 12.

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
2. With the debug HUD or the Tablet open, compare the authoritative occupancy count with the bounded representatives at the
   Bar, Restaurant and Pool. Every visibly settled representative must back a live service.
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
