# SCRUM-72 Local persistence

## Schema and migration

The loader supports explicit integer versions **1** and **2**. The first tracked Prototype serializer, introduced in `0e1e438`, wrote `Version = 1` with a profile ID, wallet, buildings, Workers, wave count, result and claim history. Later V1 checkpoints added active-wave, tutorial, Economy and Reputation fields. Some installations store their V1 checkpoint as `resort-progress-v1.json` outside the three numbered slots. Both locations use the same schema. The inspected history has no versionless production serializer. Missing, invalid and unsupported versions are reported without creating a new profile.

V2 retains the same checkpoint shape and adds integer `Materials` and `Gems`. New profiles write V2. During migration, Materials and Gems start at zero, missing Reputation and missing result Reputation default to zero, and existing Reputation is retained. The migration retains the profile ID, Coins, Energy, Resort Value, building ownership and levels, assigned Workers, tutorial state, supported active-wave state and reward claim ledger. Eligibility still derives from the existing rules, completed waves and Reputation. Future staff, advanced building and VIP data can extend the versioned checkpoint without a new persistence backend.

Save Manager inspects legacy data without writing it. Gameplay validates the checkpoint and restores any active-wave state before publishing V2. An in-place conversion retains the original bytes as `<checkpoint>.v1-backup`. For the original pre-slot file, only slot 1 can import it and the source file remains as its recovery copy. A changed input or a destination acquired between reading and publishing aborts the import. Reopening unchanged V2 data does not rewrite it. Recovering tutorial state or dismissing a stale offer on startup still writes the repair if it changes the checkpoint. Deleting a migrated slot uses the existing retirement marker so the pre-slot copy does not reappear. The numbered file names still have their historical `-v1.json` suffix. The JSON `Version` determines the schema.

## Write reliability and recovery

During the baseline and SCRUM-52, Windows intermittently reported `Unable to remove the file to be replaced`. Holding a checkpoint open without delete sharing reproduces a blocked replacement. The old application readers used default sharing, including the local checkpoint and Firebase snapshot paths. The baseline also reproduced the failure with Firebase disabled by the test harness. The actual handle owner during the observed Unity failures remains unknown.

The local checkpoint, active-slot marker and Firebase outbox writers now use the same atomic file helper. Readers open immutable checkpoint snapshots with read and delete sharing, dispose the stream immediately after reading, and coordinate with writers in-process. Each writer flushes a unique temporary file beside the destination before publishing it. Windows uses a same-volume `MoveFileExW` rename without copy fallback. A blocked rename retries after 5, 10 and 20 ms, then reports its Windows error. The other player platforms retain the existing `File.Replace` and `File.Move` operations. The writer never deletes the destination before publication. A failed operation cleans up its own temporary file where possible. Any temporary files left by a killed process are ignored on load.

The gameplay runtime publishes between-wave transactions only after durable save success. A rejected purchase or claim keeps the source balance and claim history, and the caller can retry. A completed wave whose checkpoint fails keeps a pending result that can be saved or claimed again. Persistent contention reports failure rather than retrying indefinitely. The in-process coordination protects these file operations. It does not merge progress from multiple running game installations or assign a cloud winner.

## Persistence triggers and compatibility

- Start Wave saves the safe pre-wave checkpoint before the arrival transition. The existing active-wave scheduler saves when the active phase starts and periodically while it advances. A suspended incoming wave resumes from its pre-wave checkpoint.
- Between-wave Worker moves, purchases, upgrades, tutorial flags, wave completion and reward claims use the runtime's existing checkpoints. Active-wave Worker moves are included in active-wave autosave or suspension. Replay protection uses the saved claim IDs, including VIP Reputation claims.
- Pause saves an eligible active wave or between-wave checkpoint, and a failed suspension save produces a diagnostic. The timed recovery path uses the same slot binding and persistence interface.
- Firebase uses the same schema parser, validates the advertised checksum before touching the payload and checks the profile before restoring it. A supported V1 download is validated before conversion to V2. Scans recognize an unimported pre-slot checkpoint as slot 1. Load that checkpoint locally before attempting a cloud restore into that slot. Firebase envelope schema, revision IDs, parent revisions and ownership stay separate from the checkpoint version. Local play and migration require no connection.
- SCRUM-78 remains responsible for conflict policy and cross-device behavior. Neither the local helper nor migration chooses a winner between diverged cloud snapshots.

## Manual QA

In the Editor or a Development Build, load a disposable profile and open **Pause → Settings → Developer Mode → Diagnostics → Console**. Run `save_schema` to see the schema. Run `save_migration legacy` to create a disposable V1 checkpoint, migrate it and reload the resulting V2. Inspect the displayed balances, profile preservation, original backup, wave count and Workers. Run `save_migration unsupported` and `save_migration blocked` to check version rejection and a controlled failed migration. Both should report that the original bytes were preserved. These commands create and remove their own temporary directory and never use a numbered slot.

For a full offline flow, use a test-only save root. Put an authentic V1 checkpoint into an empty numbered slot or the historical pre-slot path. Open Save Manager and check the metadata before loading. Continue into the slot and confirm V2 and the recovery copy are present, then reload it again. Upgrade a building, move a Worker, start a wave and suspend during active service. Restore and check the same profile, elapsed wave time, buildings, Worker assignments and Reputation. Claim a reward, reload and verify that the same claim cannot award resources again. Compare the other numbered slots' bytes before and after.

## Verification

The original branch passed 65/65 targeted Edit Mode cases. Its targeted Play Mode run passed 9/11. The compact forecast and Rio plot cases failed while preparing progress, and the Rio case reported the exact Windows checkpoint replacement error.

The first post-change run passed 84/84 targeted Edit Mode cases. The final focused Play Mode run passed 14/14, including the four previously affected navigation cases, Save Manager Continue, and V1 active-wave migration. The separate Reputation run passed 12/12 and includes the Energy Boost regression.

Three runs of the Windows storage stress group passed 9/9 cases total. They cover concurrent reads and whole-file writes, a reader released during contention, and a persistently blocked replacement that retains the preceding checkpoint and allows retry. Across the three runs, the concurrent test issued 225 writes and paired reads. The Unity MCP diagnostic also completed all 60 three-wave setup profiles without a checkpoint error. The earlier diagnostic of the same Pool and tutorial-tip workload completed 32/60. MCP separately reopened a V1 active wave as V2 with the same profile, elapsed time and Reputation, and confirmed the recovery copy.

The final Android-targeted Edit Mode suite passed 520/520. TC02 is covered by the explicit V1, V2, unsupported and malformed schema tests. TC11 is covered by the economy checkpoint tests and the application-suspension test on a numbered Save V2 slot, which verifies that the other slot stays byte-identical. Android release and development script compilation checks passed. There was no connected Android device for on-device storage testing.

## Starting state

The project already satisfied AC1–12, AC16–18 and AC20–23 through its checkpoint model, offline JSON storage, numbered slots, reward ledger and gameplay integration. Save triggers for AC19 already existed, with the explicit numbered-slot suspension and economy checkpoint scenario still to verify. AC13–15 had an atomic writer and validation, with recurring Windows replacement failures and incomplete format detection. AC24–31 still needed an explicit V2 load and migration path and dedicated regression coverage.

Two intermediate full Play Mode runs each passed 51 cases, failed 2 and skipped 2. Both failures also appeared in the pre-change full baseline. The character message overlapped the boat at 1280 × 720, and the world-building hit-point lookup could not find a visible point. Both runs completed without the earlier checkpoint replacement failure. The two skipped tests require a local Firebase emulator.

The final full Play Mode rerun passed 50 of 55 cases, failed 3 and skipped the 2 Firebase emulator cases. It reproduced both layout and hit-point failures and also reported a timeout waiting for the F8 double-tap upgrade window. The F8 test passed in the isolated rerun. All four previously failing persistence navigation cases and the active-wave migration case passed. The full run reported no checkpoint replacement error.

## Acceptance criteria

| AC | Result | Evidence |
|---:|---|---|
| 1 | PASS | The existing progression checkpoint remains the shared persistent model. |
| 2 | PASS | Prototype state, including active waves, buildings, Workers and rewards, survives restoration. |
| 3 | PASS | Unity JSON serializes the checkpoint through the existing local adapter. |
| 4 | PASS | Local and cloud payloads rehydrate through the canonical gameplay runtime. |
| 5 | PASS | The persisted root has an explicit integer `Version`. |
| 6 | PASS | V2 adds Materials and Gems in the same versioned model. |
| 7 | PASS | The saved payload contains progression and fields used for gameplay restoration. |
| 8 | PASS | New profiles create local V2 files. |
| 9 | PASS | Valid numbered and pre-slot files load. |
| 10 | PASS | The offline Play Mode harness created, migrated and restored checkpoints. |
| 11 | PASS | An absent file starts a new profile and an existing invalid file reports an error. |
| 12 | PASS | Gameplay continues to use `IProgressionPersistence`. |
| 13 | PASS | Publication follows a completed flush. Blocked writes retain the committed bytes. |
| 14 | PASS | The interrupted-staging test preserved and reopened the previous checkpoint. |
| 15 | PASS | Missing, malformed, duplicate and unsupported version fields are detected. |
| 16 | PASS | Failed writes return a diagnostic to the caller. |
| 17 | PASS | Invalid saves remain on disk and cannot become fresh profiles through loading. |
| 18 | PASS | Repeated writes and reloads leave the reward ledger intact. |
| 19 | PASS | Checkpoint tests cover confirmed economy changes, Worker moves, waves, rewards and tutorial saves. |
| 20 | PASS | The application-suspension callback saved the active wave in the loaded numbered slot. |
| 21 | PASS | Confirmed economy changes are durable, and failed writes retain prior balances and levels. |
| 22 | PASS | Bootstrap and Save Manager receive restored gameplay state or a load diagnostic. |
| 23 | PASS | Writes preserve gameplay values, including Reputation after an Energy Boost. |
| 24 | PASS | The loader distinguishes V1, V2 and unsupported schemas. |
| 25 | PASS | Supported V1 checkpoints migrate through the existing local adapter. |
| 26 | PASS | Migration retains identity, balances, buildings, Workers, wave state and claim IDs. |
| 27 | PASS | New balances default to zero in V1 migrations. Missing legacy Reputation defaults to zero. |
| 28 | PASS | Reopening an unchanged V2 leaves its bytes and timestamp unchanged. Claim replay remains rejected. |
| 29 | PASS | A failed migration or unsupported version leaves the original bytes intact. |
| 30 | PASS | Automated tests cover version detection, migration, reopening and rejected writes. |
| 31 | PASS | The offline Play Mode test continued an upgraded V1 checkpoint from its saved active wave. |
