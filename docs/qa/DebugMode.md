# Debug Mode

In the Unity Editor or an Android Development Build, open **Pause → Settings → Developer Mode**. **Close** returns to Settings with gameplay paused. Desktop users can also use F9 to toggle the panel, Escape to close it and F6 to toggle the tutorial. See the [integration handoff](SCRUM-115-Unity-Integration-Handoff.md) for the Play Mode and Android checks.

- **Wave** opens first. Set simulation speed with **1×**, **2×** or **3×** in Normal Save or a QA session. Reopening the resort or loading a preset resets speed to **1×**. Tap a wave tile and then **Load Preset** to switch to a temporary QA resort. Confirm replacement when the loaded QA resort would be reset. Start the wave from the island. During a paused wave, **Finish on Resume** queues the finish and keeps the simulation frozen until Resume.
- **Resort** shows owned and eligible buildings, levels and staffing. Select a building for individual level changes, or use the controls under **All owned buildings**. **Build Eligible Buildings** respects the usual Pool and Bungalows gates. Use the quick resource buttons or enter a custom positive amount, including during a paused wave. **View staffing limit** reports the current composition.
- **Results** shows the latest completed wave and its per-building waits in Normal Save and QA sessions. Claim and Continue preserve it while the session stays open. Use **Copy JSON** to keep a report after leaving the session.
- **Diagnostics** includes session details, the **FPS / RAM** switch, the tutorial switch and the collapsed **Console**. The FPS readout stays visible after closing the panel. RAM is Android process PSS and is sampled on the device.

While awaiting a wave, R opens a fresh Wave 1 QA preset. The shortcut is ignored while the debug panel or Save Manager is open. Return to the Main Menu to resume the ordinary save.

F1, F2 and F3 set every owned building to level 1, 2 or 3 between waves. The Building Info panel can stay open and updates immediately. Leave text fields and close other gameplay dialogs before using the shortcuts. Level changes are free and update capacity, building art and building details.

| Command | Behavior |
| --- | --- |
| `help [page]` | List commands and descriptions, three per page. |
| `add_coins 100`, `add_energy 50` | Add a positive integer amount within the resource limit. |
| `set_buildings_level <1-3>` | Set the level of every owned building for free. |
| `set_building_level <building_id> <1-3>` | Set one owned building. IDs are Reception, Restaurant, BeachBar, Pool and Bungalows. |
| `unlock_all` | Construct eligible buildings for free while awaiting a wave. Pool and Bungalows still require their normal wave milestones. Each receives its usual worker. |
| `wave_status`, `game_status` | Inspect the wave and checkpoint. Game status also shows resources, buildings, workers and the verified active slot when available. |
| `reputation_preset <pool_threshold>` | Replace the temporary resort with a QA preset after Pool's required wave. Start at zero Reputation with a test Pool milestone using the supplied positive threshold. |
| `reputation_status` | Show Reputation, progress to the next milestone, and Pool and Bungalows eligibility. |
| `add_reputation <amount>` | Grant a positive integer in an isolated QA resort between waves and save the resulting QA checkpoint. |
| `reputation_reload` | Write the saved QA checkpoint to a temporary local JSON file, reload it through the game's local persistence, and rebind the resort. |
| `save_schema` | Show the current and supported legacy save schema versions. |
| `save_migration <legacy\|unsupported\|blocked>` | Create a disposable checkpoint and verify migration, version rejection, or preservation after a blocked write. |
| `next_wave` | Start the next wave after resuming gameplay. Claim any outstanding reward first. |
| `complete_wave [on_resume]` | Simulate the current wave through arrivals, service and resolution. Use `complete_wave on_resume` from the pause menu, then close the panel and tap **Resume**. Claim the reward on the results screen. |
| `wave_report [copy]` | Show the last finished wave in the current session. Use `wave_report copy` to copy its formatted JSON to the system clipboard. |
| `set_wave <1-8>` | Open an isolated QA preset in `AWAITING_WAVE`. Skipped waves award no resources. |
| `load_preset <wave_or_name>` | Load a built-in wave preset by number or use a name if a custom preset adapter is configured. |
| `set_workers_max` | Report the prototype staffing limit. All existing workers are already assigned, with one owned building vacant. |
| `reset_workers` | Restore default assignments between waves, preserving worker IDs and headcount. |
| `game_speed <1-3>` | Set the current wave simulation speed. Use 1 for normal speed. Pause and application suspension still stop simulation. |
| `fps` | Toggle live FPS and Android process memory. The readout stays visible after closing the panel. |

For balance comparisons, replay the same wave with the same owned buildings. Change one variable, such as a Worker assignment, building level, or Energy Boost. Compare served counts, average and maximum waiting time, and total waiting attributed to capacity versus unstaffed service. Copy each report before resetting the preset.

The JSON includes `schemaVersion`, `waveId`, starting building levels and capacities, starting Worker assignments, the outcome, rewards, and per-building waits. The starting arrays are empty when the wave or its result was restored from a save. Building IDs use the stable `BuildingId` names. Average and maximum waits use seconds. Wait totals use need-seconds, so two needs waiting for three seconds contribute six need-seconds. `staffedWaitNeedSeconds` tracks waits while a building had a Worker. Claiming rewards, continuing, and starting the next wave preserve the last completed report until a new wave completes. A fresh QA preset clears it. If no report is available, the command leaves the clipboard unchanged.

In Normal Save, resource, building and Worker changes are written to the current slot. QA presets keep their own checkpoints in memory, and selecting a different preset replaces that temporary state. Normal saves remain available through the Main Menu.

For Reputation, open the **Diagnostics → Console** section while awaiting a wave and enter `reputation_preset 10`. Run `add_reputation 9` and check for `9 / 10` in the island HUD and a locked Pool. Run `reputation_reload` and check the same value and eligibility. Run `add_reputation 1` and confirm Pool is eligible and unowned. Use `reputation_status` to confirm Bungalows still requires Wave 6. An explicit Pool purchase still requires Coins. The QA checkpoint is in memory between commands, so returning to the Main Menu ends this QA session. The reload command uses an isolated disk round trip and leaves numbered save slots available for normal play.

For Save V2, use `save_schema`, then run `save_migration legacy`, `save_migration unsupported` and `save_migration blocked` in the same console. The probes operate on disposable files even if a numbered slot is loaded. See the [persistence QA procedure](SCRUM-72-Persistence.md).

To extend the registry, call `Register` in `DebugCommandManager` with the command name, parameter syntax, description and handler. Help entries come from the registry.

Verify F1–F3 change owned building art and capacity and refresh an open Building Info panel. Check locked buildings and try the shortcuts while typing and while either overlay is open. Verify F9 blocks background clicks, R loads the QA preset and F9 still opens after R. Try invalid values, complete a wave twice, verify rewards can be claimed once, test speed while paused and check the shortcuts in a production build.

## Cloud save QA

Open the SCRUM-78 worktree in Unity and enter a resort in Play Mode. Open **Pause → Settings → Developer Mode → Diagnostics → Show Console**. Tap **Execute** after typing a command, or press **Enter** while the command field is focused.

Use `cloud_recovery_status` to list the scenarios and display the most recent simulation result. Run `cloud_conflict <scenario>`, for example `cloud_conflict divergent`. The output shows the simulated local and cloud revisions, detected state, policy decision, whether the local fixture was preserved, which operations were blocked, and PASS or FAIL. A Firebase session warning does not affect the simulation. The commands use in-memory fixtures and the loaded resort's economy configuration. They never call Firebase or read player save slots. See the [SCRUM-78 QA report](SCRUM-78-SaveConflicts.md) for the emulator procedure.
