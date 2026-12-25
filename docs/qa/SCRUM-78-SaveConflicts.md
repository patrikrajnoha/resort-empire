# SCRUM-78 Save conflicts and recovery

**Decision status: approved.** The requester confirmed the team decision in this SCRUM-78 conversation by selecting “Tím schválil zdokumentovaný návrh”. The connected [Jira issue](https://kamaratisbenefitmi.atlassian.net/browse/SCRUM-78) required explicit team approval and contained no approval comment at the time of review. The connected Confluence search returned 404.

## Previous implementation analysis

The cloud envelope already stores owner UID, profile, slot, revision, parent revision, checksum and a deletion marker. The persisted outbox tracks the local checkpoint and acknowledged revision. Uploads use Firestore transactions to check the expected parent and recognize a retry of the same revision. A conflict blocks that slot's queue while other slots can continue. Save Manager reports conflicts and blocks cloud restore for a known conflict. Ordinary restore validates the checkpoint, checks local bytes and lineage, and records an intent before writing through Save V2. Firestore rules restrict access to the matching authenticated UID. The rules by themselves do not enforce the three numbered slot IDs or payload/revision semantics. The project still needs an approved resolution policy, structured classification of remote state, a stable pair of checkpoints for review, and a fresh remote revision check when a player confirms a recovery.

## Approved policy

A comparison uses the full checkpoint identity and the last acknowledged common revision. Identity includes authenticated UID, profile ID, numbered slot, revision and payload checksum. Revision IDs provide parentage, and timestamps are display information. Validate V1 or V2 with the existing Save V2 parser and runtime before installing any cloud checkpoint.

| Case | Approved action |
|---|---|
| Identical authorized checkpoints | Reconcile the acknowledged revision when content, ownership and revision evidence agree. Avoid rewriting the checkpoint or replaying operations. A V1/V2 pair counts as equivalent only if both validate and the existing migration produces the same canonical gameplay state. |
| Local changes only | Upload the complete local checkpoint in the existing transaction when the remote head is the known parent. Persist the outbox entry before sending. If the head changes, reclassify the slot and leave the local checkpoint playable. |
| Cloud changes only | Offer a confirmed restore when the unchanged local checkpoint matches its acknowledged revision and the remote checkpoint is a verified descendant. With the current parent-only metadata this means a direct child or another lineage the service can verify. Keep a recoverable local copy, recheck both heads, then replace atomically. |
| Independent changes or unverifiable lineage | Retain both complete snapshots and the references needed to identify them. Block uploads and restores for that slot while it is unresolved. Keep offline play and other slots available. If no single checkpoint demonstrably preserves both sets of confirmed operations, leave the conflict unresolved. Do not treat selecting one fork as proof that the other fork's purchases or rewards were preserved. |
| Invalid, incomplete, unsupported or unauthorized checkpoint | Reject the candidate. Keep the last valid local checkpoint. Reject owner, profile and slot mismatches before making copies available or writing anything. A newer unsupported save requires a compatible game version. |
| Interrupted or stale operation | Retry uploads with the same revision and bytes. Use the existing atomic local writer and persisted restore intent. Re-read the remote head at confirmation and abandon stale work if either head, the identity, the active slot or its unsaved state changed. Never acknowledge an interrupted restore until installed bytes are confirmed. A newer remote head observed after a local installation triggers a fresh comparison. |
| Deleted or missing cloud save | A tombstone records a deletion. A missing document carries no deletion authority. Neither erases a local checkpoint. Keep the local copy. Publish a new checkpoint after a tombstone only through an explicit, confirmed action against that exact tombstone revision. An unexpectedly missing previously acknowledged document remains unresolved. A genuinely new slot with no known history can be uploaded. |
| Active wave or pending gameplay | Keep running or unsaved progress. Offer recovery from the Main Menu or a clean between-wave state. Restore an active-wave checkpoint through the existing runtime and resume flow, with the player in control of resuming. |

### Integrity and limits

A recovery installs a complete validated checkpoint with its own building and Worker state, balances, active wave, tutorial state and reward ledger. It neither adds balances from two saves nor replays purchases or reward claims. Existing claim IDs still prevent replay within a restored checkpoint. A committed reward or purchase known only to a conflicting fork cannot be made safe by overwriting that fork; the conservative fallback is to keep both. The current schema does not record enough per-purchase history to prove preservation for all forks. Firestore revision checks and the local restore intent protect separate cloud and local writes, with revalidation needed if either changes between those operations. This is not a cross-device account recovery or a distributed atomic transaction.


## Implementation on develop

The baseline is `add5a8f`. It includes Save V2, Reputation and SCRUM-45 multiple-Worker assignments. The canonical checkpoint stores schema V1/V2 separately from Firestore envelope version 1 and its revision IDs. The cloud save uses the existing Firebase identity, slot, outbox, tracker and atomic writer.

- Uploads compare the expected parent in a Firestore transaction. A retry of an installed revision must match the submitted bytes. Valid identical checkpoints with verifiable lineage reconcile their acknowledgement. Any queued child of the reconciled operation is linked to the acknowledged revision before its first attempt.
- A divergent slot retains the complete queued local snapshot and the valid, authorized remote snapshot in the persisted outbox. The player's live local file is still usable. The slot's uploads stay blocked, and other slots proceed. An unrelated profile or malformed checkpoint is rejected before retaining remote content.
- Save Manager inspects the chosen slot first. A valid cloud-only change can be applied from an acknowledged revision or its direct cloud child, with explicit confirmation, a second server read and current local state checks. Installation takes the same local file lock as Save V2. It writes an exact backup, persists a restore intent, and only then installs the validated checkpoint. Identical confirmed copies reconcile metadata. Existing context validation keeps an active or unsaved live resort from being replaced.
- An unexpectedly missing known cloud revision does not authorize recreation. A cloud tombstone blocks automatic upload, even when it is the expected parent. A player can explicitly confirm publishing a matching local checkpoint against that exact tombstone. A previously retained incompatible cloud snapshot still blocks publication. The confirmed item uses the existing durable outbox and a revision-checked retry.
- Firestore rules restrict save files to the three numbered records under the authenticated UID and require matching owner and slot metadata. The existing connection diagnostic remains a separately constrained record. Client restore rechecks UID, slot, profile, Save V2 integrity, local bytes, and exact remote head. The approval authorizes no cross-account restore.
- Recovery installs a single checkpoint. The validator preserves ownership, levels, Worker IDs, currencies, active-wave progress, tutorial and the reward ledger. It rejects negative balances and inconsistent assignments. Existing confirmed VIP reward IDs remain protected. The project still has a VIP reward entry point without the complete VIP gameplay flow.

## Manual QA

1. Open the SCRUM-78 worktree as the Unity project. Start Play Mode and enter a temporary resort. In an Android Development Build, load a build made from this worktree. Open **Pause → Settings → Developer Mode → Diagnostics → Show Console**.
2. Enter `cloud_recovery_status` and tap **Execute** or press **Enter** with the field focused. Run `cloud_conflict identical`, `local_ahead`, `cloud_ahead`, `divergent`, `invalid`, `interrupted`, `unauthorized`, `missing`, `deleted` or `stale` using one scenario argument. Check the `SIMULATED` PASS or FAIL, revisions, detected state, decision, local preservation and blocked operations under the input. `cloud_recovery_status` also displays the last result. The commands work while Firebase is unavailable and operate on in-memory fixtures.
3. For transport verification use a separate Unity product and the localhost demo emulators for Auth (9199) and Firestore (8181), with the rules from this branch. Run `FirebaseEmulatorIntegrationTests` with `RESORT_FIREBASE_EMULATOR_TESTS=1` and `RESORT_EMPIRE_LOCAL_PLAYMODE_TESTS=1`. The test product name required by the existing suite is `ResortEmpireSCRUM77IsolatedTests`. The tests use demo accounts and temporary saves.
4. In an isolated game connected to the demo emulator, open **Main Menu → Settings → Save Files** and select a slot. Tap **Restore Cloud** to inspect it. Cancel a cloud-only confirmation and confirm that the local file is unchanged. For a confirmed restore, inspect the backup and reload the slot. For a divergent slot, check the conflict label and load the local copy. For a deleted cloud checkpoint with a matching local profile, **Publish** requires confirmation and queues the existing local checkpoint without changing it.

## Acceptance criteria

| AC | Result | Evidence |
|---:|---|---|
| 1 | PASS | Owner, profile, slot, schema, revision, parent and acknowledged hash are separate fields. |
| 2 | PASS | Two authorized emulator clients with independent progress produced one winner and one retained conflict. |
| 3 | PASS | The outbox retained the offline change and uploaded it after reconnecting. |
| 4 | PASS | Envelope, checksum, profile, Save V1/V2 and canonical progression validation reject invalid candidates. |
| 5 | PASS | Upload and restore use one complete checkpoint. |
| 6 | PASS | Conflicts block the affected slot and reach Save Manager and the persisted outbox diagnostic. |
| 7 | PASS | The explicitly approved policy is implemented and its decisions were exercised in deterministic checks and the emulator. |
| 8 | PASS | Revision ancestry and exact checkpoint identity drive comparisons. |
| 9 | PASS | Cloud-only recovery validates ancestry. Divergent confirmed progress stays in two retained snapshots. |
| 10 | PASS | A stale confirmation preserves local bytes. Divergent and deleted cloud states leave local play available. |
| 11 | PASS | Recovery rejects invalid payloads, local changes, stale heads and unauthorized identity. |
| 12 | PASS | The losing emulator client kept the local slot and both valid snapshots across outbox serialization. |
| 13 | PASS | Save Manager reports recovery status, and the outbox records the slot, revisions and reason. |
| 14 | PASS | Save V2 restores the canonical reward ledger and rejects a repeat claim. |
| 15 | PASS | The existing emulator restore scenario verified that attempting to purchase the restored owned building again fails. |
| 16 | PASS | Each checkpoint carries its own balances. Conflicting checkpoints are never combined. |
| 17 | PASS | Restore preserves building ownership and upgrades from the selected validated checkpoint. |
| 18 | PARTIAL | Wave and persistent VIP reward-ID deduplication pass. The complete VIP gameplay flow remains unavailable. |
| 19 | PASS | Canonical validation rejects negative resource balances before restore. |
| 20 | PASS | The checkpoint preserves the claimed-wave and VIP reward ledger alongside progression. |
| 21 | PASS | Restore intent tests cover installed and unapplied checkpoints after restart. Recoverable local backups precede replacement. |
| 22 | PASS | The two-client emulator test asserts queued work survives disconnection and succeeds on reconnect. Same-revision retry checks exact bytes. |
| 23 | PASS | Malformed, unsupported, missing and deleted candidates cannot replace a valid local checkpoint automatically. |
| 24 | PASS | Offline Save Manager loaded the unchanged numbered save, and the emulator scenario kept local gameplay available during conflict. |
| 25 | PASS | The existing Save V2 writer, Firebase outbox and Save Manager are reused. |
| 26 | PASS | Authenticated emulator calls cannot read another player's slot or write an unrelated slot path. |

## Verification before the Developer Console follow-up

Unity 6000.4.0f1 ran the baseline at `add5a8f` and the feature using the same offline Play Mode flag. The historical analysis recorded 12/12 CloudSaveValidation Edit Mode cases. The new targeted baseline includes those cases plus Save V2, Reputation and SCRUM-45.

| Suite | Passed | Failed | Skipped |
|---|---:|---:|---:|
| Targeted Edit Mode baseline | 54 | 0 | 0 |
| Full Edit Mode baseline | 566 | 3 | 2 |
| Full Edit Mode final | 597 | 3 | 2 |
| Full Play Mode baseline | 51 | 6 | 2 |
| Full Play Mode final | 51 | 7 | 2 |
| Targeted Edit Mode final | 85 | 0 | 0 |
| Targeted Save Manager Play Mode | 1 | 0 | 0 |
| Firebase emulator Play Mode | 2 | 0 | 0 |

### Initial full suite comparison

- Edit Mode repeated 3 baseline failures. Failures present only on the feature in that run: 0.
  - Baseline and final failed the same test. `ResortEmpire.Gameplay.Tests.DebugResetTests.DebugLevelsUpdateCapacityForOwnedBuildingsWithoutSpendingOrSaving`
  - Baseline and final failed the same test. `ResortEmpire.Gameplay.Tests.DebugResetTests.DebugUnlockAndWorkerResetRespectProgressionAndOwnership`
  - Baseline and final failed the same test. `ResortEmpire.Gameplay.Tests.EconomyUnityIntegrationTests.FirstWaveCoinAdvanceIsRepaidOnWaveSevenOnlyWhenAwarded(True,False,35)`
- Play Mode repeated 6 baseline failures. Failures present only on the feature in that run: 1.
  - Baseline and final failed the same test. `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.CharacterMessagesPauseForMenuWindowsAndFitBesideMenuArtwork`
  - Baseline and final failed the same test. `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.DeferredPoolAndBungalowsHaveSeparateMarkersAndRestoreTheirOwnVisuals`
  - Baseline and final failed the same test. `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.LayoutIsReadableAndTappableOnAndroidLandscapeScreens`
  - Baseline and final failed the same test. `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.SaveManagerCardsAndConfirmationFitLandscapeViewports`
  - Baseline and final failed the same test. `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.SaveV2ContinueMigratesAndRestoresAnOfflineActiveWave`
  - Baseline and final failed the same test. `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.WorldBuildingSingleAndDoubleTapOpenTheirOwnWindows`
  - The feature full run timed out waiting for the Reception upgrade window after a double tap in `F8EnablesBuildingDoubleTapDuringAnActiveWave`. The current baseline passed the full run. Earlier SCRUM-45 baseline and final full runs recorded the same timeout. The isolated rerun passed on both current worktrees under equivalent conditions (1/1 each). This is a pre-existing intermittent failure.
  - Four shared Play Mode failures reported `RenderTexture.Create failed` in the headless renderer. The deferred marker test observed an extra null badge. The world-building tap test could not find a visible building point.

### What was verified

- All SCRUM-78 decision and integrity cases in `SaveConflictRecoveryTests` passed. The checks cover stale or conflicting heads, idempotent retry, schema validation, preserved Worker assignments and in-progress service, reward integrity and offline continuation.
- The targeted Play Mode test passed in the actual Save Manager. It verified that cloud unavailability leaves the local checkpoint intact and the Load button usable. Unity MCP inspected the open Save Manager hierarchy and found the cloud and local Load actions.
- Both Firebase SDK integration tests passed against Auth and Firestore on localhost with demo player identities. They exercised concurrent updates, persisted conflict copies, retry after reconnect, stale confirmation, confirmed cloud restore and confirmed publication after a matching tombstone. Separate Firestore rules checks returned permission denied for cross-UID reads, unrelated slot paths and mismatched owner or slot metadata. The existing diagnostic record remained writable by its owner.
- Android release and development script compilation passed with Unity Roslyn and the Android IL2CPP player settings. The command registrations for `cloud_conflict` and `cloud_recovery_status` were absent from the release assembly and present in the development assembly.

## Files and limitations

- Firebase save and recovery operations, revision comparison, isolated diagnostics, and outbox state were updated under `Scripts/Integration` in `FirebaseTrackingService.Cloud.cs`, `FirebaseTrackingService.CloudRecovery.cs`, `FirebaseTrackingService.cs`, `CloudSaveProtocol.cs` and `CloudRecoveryDiagnostics.cs`. The new Unity scripts have their matching metadata.
- Main Menu and Save Manager reuse their existing surfaces. The changes are in `MainMenuController.cs`, `SaveSlotOverlayController.cs` and `DebugCommandManager.cs`. The numbered-slot and owner rules are in `firestore.rules`.
- Tests are in `SaveConflictRecoveryTests.cs` and its metadata, `MainMenuNavigationTests.cs` and `FirebaseEmulatorIntegrationTests.cs`. This report and `DebugMode.md` document the workflow.
- Automatic lineage is limited to the known parent or acknowledged direct child. Unsupported, unrelated and unresolved states remain available for local play. An incomplete or unauthorized remote candidate is left in Firestore without an installable local copy.
- VIP gameplay coverage is limited to the existing persistent visit reward entry point. Production Firebase documents, physical Android devices and live cross-device transport were outside the verification. Emulator fixtures used the demo project exclusively. Android verification covers script compilation.
- The feature branch is `feature/SCRUM-78-save-conflicts`. The original verification above used `add5a8f`. XML, Unity MCP evidence, Android output and the rule checks are stored under the ignored `Library/CodexScrum78QA` directory.

## Developer Console follow-up

The original editor was open on the island-marker checkout, which did not contain these registrations. The feature console also bound only the Execute button. The TMP submit event now uses the same handler, and the output wraps below the command with a visible result and blocked-operation details. Firebase's unavailable previous session warning controls live cloud identity handling and is independent of these commands.

Unity Play Mode exercised the in-game console against an isolated slot. Unity MCP submitted the status command and all ten scenarios through the active console while Firebase was disabled. The status and all valid scenarios reported PASS. Missing and unsupported arguments reported FAIL in Play Mode, and the isolated save stayed byte-for-byte unchanged. The TMP submit event and the Execute button were exercised. Game View captures from MCP show full output for divergent, cloud-ahead and unauthorized scenarios.

## Delivery verification

The user confirmed that manual testing of the Developer Console completed successfully. The final comparison uses Unity 6000.4.0f1 on `feature/SCRUM-78-save-conflicts` and the fetched `origin/develop` at `4dbd4f4`. Six upstream commits were integrated by fast-forward, including VIP Preview, Request Board and Results presentation. SCRUM-45 remains in the ancestry. Both used the same batch flags, with Firebase disabled for the full navigation suites. The earlier Firebase results used only the local demo Auth and Firestore emulators.

| Suite | Passed | Failed | Skipped |
|---|---:|---:|---:|
| Full Edit Mode baseline | 566 | 3 | 2 |
| Full Edit Mode feature | 597 | 3 | 2 |
| Full Play Mode baseline | 51 | 6 | 2 |
| Full Play Mode feature | 52 | 7 | 2 |
| Isolated HUD coin animation baseline | 1 | 0 | 0 |
| Isolated HUD coin animation feature | 1 | 0 | 0 |

- EditMode repeated 3 baseline failures.
  - `ResortEmpire.Gameplay.Tests.DebugResetTests.DebugLevelsUpdateCapacityForOwnedBuildingsWithoutSpendingOrSaving`
  - `ResortEmpire.Gameplay.Tests.DebugResetTests.DebugUnlockAndWorkerResetRespectProgressionAndOwnership`
  - `ResortEmpire.Gameplay.Tests.EconomyUnityIntegrationTests.FirstWaveCoinAdvanceIsRepaidOnWaveSevenOnlyWhenAwarded(True,False,35)`
- PlayMode repeated 6 baseline failures.
  - `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.CharacterMessagesPauseForMenuWindowsAndFitBesideMenuArtwork`
  - `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.DeferredPoolAndBungalowsHaveSeparateMarkersAndRestoreTheirOwnVisuals`
  - `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.LayoutIsReadableAndTappableOnAndroidLandscapeScreens`
  - `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.SaveManagerCardsAndConfirmationFitLandscapeViewports`
  - `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.SaveV2ContinueMigratesAndRestoresAnOfflineActiveWave`
  - `ResortEmpire.Gameplay.Tests.MainMenuNavigationTests.WorldBuildingSingleAndDoubleTapOpenTheirOwnWindows`
  - The feature timed out in `F8EnablesBuildingDoubleTapDuringAnActiveWave`. The timing failure was reproduced on the preceding `develop` full run at `add5a8f`. Earlier isolated replays passed on both worktrees.

The initial delivery Edit Mode run found 9 console assertions that still matched the old diagnostic messages. The assertions now check each scenario's PASS status, revision fields, detected state, decision field and blocked operations. All ten corrected diagnostic cases passed. The full Play Mode run passed the in-game diagnostic regression and offline Save Manager tests with Firebase disabled.

In the earlier full run at dd5a8f, the feature coin effect missed the position threshold by 0.08 pixels after two fixed real-time waits. The upgrade cost, ownership and capacity assertions had passed. An early isolated feature replay spanned 16 hours of wall-clock time and exceeded the runner timeout, so that replay did not establish an animation failure. Both final isolated replays on 4dbd4f4 passed. The animation implementation and the existing test body are identical to the baseline.

Android release and development script compilation passed using Unity Roslyn with the Android IL2CPP settings. The command registrations were absent from the release assembly and present in the development assembly. Android device deployment was outside this verification.

AC18 remains PARTIAL. The incoming VIP views display previews, requests and results, but the complete VIP visit flow still has no caller connecting successful visits to `ResortGameplayBootstrap.TryClaimVipReward(profileId, visitId, succeeded)`. The restored reward ledger, repeated wave claims and the existing persistent VIP visit reward entry point are covered.
