# SCRUM-45 – Multiple Workers per building

Implementation baseline `origin/develop` at `8c5cc00` on Unity 6000.4.0f1. SCRUM-52 and SCRUM-72 are present through PRs #65 and #66.

## Existing behavior and dependencies

- [SCRUM-42](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-42) and [SCRUM-43](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-43) already have working code on this baseline. The starting resort has two Workers across three buildings. S3 moves one Worker between owned buildings before and during a wave. Pool and Bungalows each come with one Worker.
- [SCRUM-32](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-32) is required for players to buy Levels 4 and 5. The existing upgrade flow ends at Level 3. SCRUM-45 consumes the committed building level and accepts Levels 4 and 5 in checkpoints. It uses the highest configured seat capacity when those levels are supplied, pending the separate capacity and upgrade design.
- [SCRUM-44](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-44) is required to hire additional Workers. The canonical Worker manager and save validator accept a configured cap ratio, and investments that bundle Workers still validate the resulting roster atomically. Live Jira showed all four dependency tickets in **Úlohy** during this pass. The implementation status above comes from the code.

## Staffing and performance

| Building level | Default Worker slots |
|---|---:|
| Unowned | 0 |
| 1–3 | 1 |
| 4 | 2 |
| 5 | 3 |
| Spa | 0 |

Only the five ordinary services have regular building IDs and appear in S3. The Spa art is independent of that model. `WorkerSlotsByLevel` optionally narrows the advanced slot limits. Moving a Worker preserves the set of Worker IDs. When multiple Workers share a source, a move selects the lowest Worker ID consistently. Upgrades leave existing assignments intact. The optional `WorkerRecruitmentCapRatio` limits the total to the floor of the owned regular slots times the ratio. A zero ratio keeps the existing bundled Worker headcount. SCRUM-44 identifies 80% as its initial value. The Worker QA preset uses that ratio on its private configuration.

Utilization for zero Workers is the existing positive unstaffed rate. At one Worker it is the existing staffed rate. Two Workers add `SecondWorkerUtilizationGain`, and three also add `ThirdWorkerUtilizationGain`. Configured gains must be finite and satisfy `0 < third < second < staffed − unstaffed`. The current economy asset is unchanged. For example, QA rates are **0.33, 1.00, 1.30 and 1.45**. They exercise the mechanic and are temporary QA values. Production rollout needs approved advanced-staffing gains.

Service progress advances as `elapsed × utilization × Energy Boost multiplier / base service time`. Assignment changes update the rate on the existing occupied seats. Seat count and progress are independent of staffing. The seat and queue UI retains its existing recovery states and Worker pulse behavior.

## Save V2 and Firebase

Save V2 stores a list of Worker IDs and their building IDs. It supports multiple entries per building with no schema change. Loading validates Worker IDs, per-building occupancy, the roster cap and the same canonical active-wave data used by Firebase snapshot validation. During an active wave, a move involving a multi-slot building saves the new assignments and remaining service work together. The live move and speed change publish only after the save succeeds. Moves between two single-slot buildings keep the Prototype checkpoint cadence and are persisted by the existing autosave or explicit save. Legacy saves keep their original assignments.

## Manual QA

1. Open a resort in the Unity Editor or an Android Development Build. Open **Pause → Settings → Developer Mode → Diagnostics → Console**. Run `worker_preset`. It opens a temporary Wave 7 resort with four Workers, Level 5 Reception and Level 4 Restaurant. It uses the existing isolated QA session.
2. Run `worker_status` and check Reception at `1/3` and Restaurant at `1/2`. Close the panel, resume and tap Reception's Worker marker. In S3 move Pool's Worker to Reception and check `2/3` and `0/1`. Move the Bungalows Worker to Reception and check `3/3`. Reception stops accepting moves. The island badge shows 3 while the occupancy counter continues to track occupied seats.
3. For the Level 3-to-5 staffing transition, start a fresh preset. Run `set_building_level Reception 3`, then use `worker_status` at Levels 3, 4 and 5. One Worker remains assigned throughout. Levels 4 and 5 in this command are available only in the Worker preset. A level reduction that would displace Workers is rejected.
4. Start Wave 7. Wait until guests occupy Reception and a source building, then open S3 through the live tablet and move one Worker. Check the destination speeds up and the source slows down. Observe against an otherwise identical run for one, two and three Workers. Energy Boost multiplies the current staffing rate and does not add seats.
5. In the Worker preset, run `worker_reload` between waves or during an active wave. It round-trips the temporary checkpoint through disk. An active checkpoint resumes through the normal Resume prompt. Check the same staffing and saved progress, then return to the Main Menu and confirm your numbered save still has its original state.

## Acceptance criteria

| # | Criterion | Result |
|---|---|---|
| 1 | Levels 1–3 provide one slot | PASS · Parameterized committed-level test. |
| 2 | Level 4 provides two slots | PASS · Level 4 fixture and S3 1/2 label. |
| 3 | Level 5 provides three slots | PASS · Level 5 fixture and S3 1/3 through 3/3. |
| 4 | Slots open on completion of advanced upgrades | PARTIAL · Committed level changes covered by the QA path. SCRUM-32 is needed for player purchase. |
| 5 | Slot limit is enforced | PASS · Full destination, invalid save and disabled S3 actions. |
| 6 | Extra slots create no Workers | PASS · Level changes preserve all Worker IDs. |
| 7 | Spa is outside regular allocation | PASS · Regular model and S3 exclude Spa. The repository has Spa art only. |
| 8 | Move into a staffed building with space | PASS · Two successive moves into an already staffed Reception. |
| 9 | Free moves | PASS · Resource equality before and after the moves. |
| 10 | Moves before and during waves | PASS · Between-wave and active-wave tests. |
| 11 | No unassigned reserve | PASS · All assignments retain owned Building IDs. |
| 12 | Source and destination counts update | PASS · Immediate count assertions in runtime and S3. |
| 13 | S3 shows assigned and available slots | PASS · S3 counters and live button interactions in Play Mode. |
| 14 | Invalid moves rejected | PASS · Full, empty-source, same-building, invalid and repeated input coverage. |
| 15 | Configurable service improvement | PASS · Configurable rate changes measured with the QA tuning. |
| 16 | Second increment is smaller than the first | PASS · Config validation and measured rates. |
| 17 | Third increment is smaller than the second | PASS · Config validation and measured rates. |
| 18 | Service changes immediately after a move | PASS · Both destination speedup and source slowdown measured after a live move. |
| 19 | Active services retain their progress | PASS · Existing units keep their IDs and progress, including on active restore. |
| 20 | Staffing leaves service capacity unchanged | PASS · Runtime and recovery tests preserve seat capacity. |
| 21 | Unstaffed service continues more slowly | PASS · Unstaffed progress continues at 0.33× in the QA test. |
| 22 | Assignments remain valid after upgrades | PARTIAL · QA level transitions can be verified. SCRUM-32 is needed for advanced purchase integration. |
| 23 | Opening slots does not duplicate Workers | PASS · Worker count and stable IDs preserved after level changes. |
| 24 | Recruitment cap enforced | PARTIAL · Save/roster cap validation is implemented. No live hiring flow until SCRUM-44. |
| 25 | Assignments persist between waves and on restore | PASS · Between-wave, legacy, Save V2, active-wave, independent-slot and Firebase payload tests. |

## Final verification

Both full suites were rerun after correcting the S3 test's Close button lookup. The baseline is the detached `8c5cc00` checkout. Both used Unity 6000.4.0f1 on Windows with `-batchmode -nographics`. The first final Play Mode process exited with Windows exception `0xc0000409` before writing XML. The retry used the same settings and completed.

| Suite | Baseline passed / failed / skipped | Final passed / failed / skipped |
|---|---:|---:|
| Edit Mode | 553 / 4 / 2 | 566 / 3 / 2 |
| Play Mode | 49 / 7 / 2 | 51 / 6 / 2 |

### Baseline failure comparison

| Suite | Test | Baseline | Final | Observed result |
|---|---|---|---|---|
| Edit | `DebugLevelsUpdateCapacityForOwnedBuildingsWithoutSpendingOrSaving` | Failed | Failed | Expected level `1`, got `3`. |
| Edit | `DebugUnlockAndWorkerResetRespectProgressionAndOwnership` | Failed | Failed | Expected `0`, got `1`. |
| Edit | `FirstWaveCoinAdvanceIsRepaidOnWaveSevenOnlyWhenAwarded` | Failed | Failed | For `(True, False, 35)`, expected `0`, got `200`. |
| Edit | `ConcurrentReadersAndWritersSeeOnlyWholeCheckpointsAcrossRepeatedSaves` | Failed | Passed | The baseline hit an existing checkpoint file lock. It also failed in a prior feature run and passed this time. |
| Play | `CharacterMessagesPauseForMenuWindowsAndFitBesideMenuArtwork` | Failed | Failed | Headless run logged `RenderTexture.Create failed`. |
| Play | `DeferredPoolAndBungalowsHaveSeparateMarkersAndRestoreTheirOwnVisuals` | Failed | Failed | The marker text collection includes an extra null element. |
| Play | `F8EnablesBuildingDoubleTapDuringAnActiveWave` | Failed | Passed | Timed out waiting for the Reception upgrade window. |
| Play | `LayoutIsReadableAndTappableOnAndroidLandscapeScreens` | Failed | Failed | Headless run logged `RenderTexture.Create failed`. |
| Play | `SaveManagerCardsAndConfirmationFitLandscapeViewports` | Failed | Failed | Headless run logged `RenderTexture.Create failed`. |
| Play | `SaveV2ContinueMigratesAndRestoresAnOfflineActiveWave` | Failed | Failed | Headless run logged `RenderTexture.Create failed` during teardown. |
| Play | `WorldBuildingSingleAndDoubleTapOpenTheirOwnWindows` | Failed | Failed | The test could not find a visible point to tap on the building. |

### SCRUM-45 coverage

- All 12 `MultipleWorkerTests` cases passed. They cover slot counts and limits, invalid and duplicate assignments, Worker conservation, configurable diminishing returns, unchanged seat capacity, active-wave speed changes, exact service-progress preservation, rollback when a save fails, independent slots, legacy migration and offline Firebase payload validation.
- All 11 Reputation and all 19 Save V2 Edit Mode tests passed in this run.
- The full Play Mode rerun passed the corrected S3 scenario. It exercises raycast-based taps, occupied and free slots, moving a Worker before and during the wave, and restoring an active checkpoint to the resume prompt.
- Android release and development script compilation passed using Unity Roslyn with the Android IL2CPP player settings. The compiled release assembly excluded `worker_preset`, `worker_status` and `worker_reload`. The development assembly included all three. No APK installation, physical Android test or live Firebase transport validation was performed.
- AC4, AC22 and AC24 remain PARTIAL. The checked branch still lacks SCRUM-32 level 4/5 purchases and SCRUM-44 hiring. Both dependency issues were still in Jira’s **Úlohy** status during this verification.

No new test regressions were detected in the completed full suites. The working tree contains only the 19 intended SCRUM-45 files, including this report. Source and test hashes matched preflight, the index was empty, and `git diff --check` passed. The previous Unity MCP screenshots are in the worktree’s ignored `Library/CodexScrum45QA` directory. Final XML reports, the editor logs and the Android script verification log are in `Library/CodexScrum45QA/FinalVerification`.

## Files

- Model, transactions and checkpoint validation in `Scripts/Progression/BuildingManager.cs`, `ProgressionConfig.cs`, `ResortProgressionRuntime.cs` and `Scripts/Staff/WorkerManager.cs`.
- Service rate and worker-count feedback in `Scripts/Waves/WaveDefinition.cs`, `WaveManager.cs`, `WaveManager.Checkpoint.cs` and `Scripts/Integration/WaveNeedStatusTracker.cs`.
- Existing UI flow in `Scripts/Integration/WorkerAllocationContext.cs`, `ResortUiStateCoordinator.cs`, `Scripts/UI/WorkerAllocationPresenter.cs` and `WaveNeedsPresenter.cs`. The island worker badge already renders the actual assignment count and reuses the same assignment event.
- Development-only setup and reload in `Scripts/Integration/DebugCommandManager.cs` and `ResortGameplayBootstrap.cs`.
- Tests in `Tests/Gameplay/EditMode/MultipleWorkerTests.cs` and its Unity meta file, `PhaseTwoHardeningTests.cs`, and `Tests/Gameplay/PlayMode/MainMenuNavigationTests.cs`.

The feature uses the existing economy asset, scenes, prefabs, Save V2 schema and Firebase snapshot envelope. All source and QA documentation changes are local and uncommitted.
