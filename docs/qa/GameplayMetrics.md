# Gameplay metrics and wave review

The balance runs below are historical. They use the earlier equal-demand configuration.
See the [Prototype release QA record](../release/PrototypeRelease.md#overenie-a-otvorené-body)
for the current configuration and later scoring checks.

## Export from Unity

Finish a wave, then open **Pause → Settings → Developer Mode → Diagnostics → Console** and run `export_metrics`. The console reports the new folder under `Application.persistentDataPath/gameplay-metrics`. Claim the reward before exporting if you want that payment included. Run the command again for a new snapshot.

- `waves.csv` has one row per completed wave attempt, with demand, served units, simulated duration, satisfaction, stars, reward status, Coins and Energy earned and spent, Worker moves, and boost use.
- `services.csv` has one row per service in that attempt, with demand, served units, mean and maximum wait, queue measurements, start and end building levels and Worker assignments, moves, and boost use. Join the files on `playthrough_id`, `wave`, and `attempt`.
- Waits and ratings come from the completed game result. Queue peak and time with a waiting queue and all seats full come from samples. `queue_observed_seconds` counts the covered intervals during the active phase. The exporter skips intervals over two simulated seconds, so fast-forwarded or partially logged runs can have limited queue coverage. Staffed and unstaffed queue totals count need-seconds (one waiting need for one second), so several waiting needs contribute in parallel.
- The files describe local SCRUM-117 logs. `qa=true` identifies a QA playthrough. If `observed_from_start=false`, the file lacks the start event and the starting level and Worker fields can be blank. A Worker value of `0` means vacant. Wallet totals count recorded transactions, including setup spending assigned to that wave.

## Eight-wave baseline

Used the regular `DemoEconomy` campaign in Unity 6000.4.0f1 with fresh local saves and one simulated second per step. Bought Pool before Wave 4 and Bungalows before Wave 7. The baseline uses default staffing, level-one buildings, and no boosts. All three scenarios below served and claimed all eight waves. The baseline served every unit of demand, with `duration_seconds` including the boat arrival.

| Wave | Demand served | Duration (s) | Satisfaction | Stars | Longest mean wait | Mean / max wait (s) | Peak queued | Bottleneck (s) |
| ---: | ---: | ---: | ---: | ---: | --- | ---: | ---: | ---: |
| 1 | 36 / 36 | 169.96 | 85.75% | 4 | Beach Bar | 22.80 / 43.59 | 4 | 102 |
| 2 | 51 / 51 | 274.55 | 75.66% | 3 | Beach Bar | 74.28 / 148.18 | 13 | 213 |
| 3 | 54 / 54 | 235.18 | 80.55% | 4 | Beach Bar | 55.41 / 108.82 | 9 | 177 |
| 4 | 63 / 63 | 235.18 | 83.33% | 4 | Beach Bar | 55.41 / 108.82 | 9 | 177 |
| 5 | 84 / 84 | 269.40 | 84.53% | 4 | Beach Bar | 72.52 / 143.04 | 12 | 214 |
| 6 | 96 / 96 | 304.16 | 83.93% | 4 | Beach Bar | 89.90 / 177.80 | 15 | 251 |
| 7 | 108 / 108 | 304.16 | 87.15% | 4 | Beach Bar | 89.90 / 177.80 | 15 | 251 |
| 8 | 135 / 135 | 339.27 | 82.06% | 4 | Beach Bar | 107.45 / 212.91 | 18 | 287 |

Wave 2 had the lowest baseline rating. Wave 7 had the highest satisfaction even with the same Beach Bar queue as Wave 6. Its newly opened Bungalows had 12 units of demand and a two-second mean wait with a Worker. In Wave 8, demand reached 27 units at every service. The four staffed services each averaged 10 seconds, and the vacant Beach Bar averaged 107.45 seconds. The baseline earned 3,711 Coins and 15 Energy across the eight waves, with 80 Coins spent on the two buildings.

## Waves 7 and 8

Compared the baseline with two fresh runs. The boost run spent 3 Energy at Beach Bar 45 seconds into each active late wave. The staffing run moved the Bungalows Worker to Beach Bar just before Wave 7 and kept the assignment for Wave 8. Neither variant changed how Waves 1–6 were played.

| Scenario | Wave | Duration (s) | Satisfaction | Stars | Longest mean wait | Mean wait (s) | Sampled bottleneck (s) |
| --- | ---: | ---: | ---: | ---: | --- | ---: | ---: |
| Default staffing | 7 | 304.16 | 87.15% | 4 | Beach Bar | 89.90 | 251 |
| Boost Beach Bar | 7 | 289.16 | 87.19% | 4 | Beach Bar | 78.59 | 236 |
| Staff Beach Bar | 7 | 169.96 | 91.45% | 5 | Bungalows | 22.80 | 101 |
| Default staffing | 8 | 339.27 | 82.06% | 4 | Beach Bar | 107.45 | 287 |
| Boost Beach Bar | 8 | 324.27 | 82.07% | 4 | Beach Bar | 95.76 | 272 |
| Staff Beach Bar | 8 | 339.27 | 72.45% | 3 | Bungalows | 107.45 | 287 |

The Wave 7 transfer saved 134.20 simulated seconds, gained a star, and increased the claim from 648 to 810 Coins. Keeping the same transfer in Wave 8 moved the bottleneck to Bungalows and cost a star and 135 Coins. The boost saved 15 seconds per wave at the tested timing and left both ratings at four stars. It cost 3 Energy each time and each claim returned 2 Energy.

### Playtest comparison

The earlier UI playtest moved the Reception Worker to Beach Bar partway through Wave 1. It served the same 36 units as the baseline, with 93.28% satisfaction and five stars in 128.36 seconds. Wave 2 in that playtest left Reception vacant during the Rooms rush and took 402.91 seconds, compared with 274.55 seconds with default staffing in the controlled run. Both Wave 2 runs served 51 units and finished at 75.66% and three stars. The shared ratings and different queue and duration outcomes are consistent with the differing assignments. The controlled runs use the same gameplay runtime, with independent UI comparison data available for Waves 1 and 2. [Earlier UI playtest](PrototypeLoopVerification.md)

### Balance recommendations

1. Show the next wave's demand alongside Worker assignments. Wave 7 favors moving the Worker from the quieter Bungalows to Beach Bar. Wave 8 puts equal demand on all five services, so revisit the assignment before it starts.
2. Compare a capacity upgrade for the vacant service with a mid-wave Worker transfer in Wave 8. Track longest wait, duration, and stars together because shifting an equally loaded vacancy can leave duration unchanged while reducing satisfaction.
3. Keep the 3-Energy boost as a timing option to evaluate. Try it earlier, when the Beach Bar queue starts to build, and check whether it can improve the rating enough to justify the Energy. Keep Wave 2's Rooms rush in the comparison because its staffing trade-off appears before the extra buildings unlock.
