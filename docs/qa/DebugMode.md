# Debug Mode

In the Unity Editor or an Android Development Build, open **Pause → Settings → Developer Mode**. **Close** returns to Settings with gameplay paused. Desktop users can also use F9 to toggle the panel, Escape to close it and F6 to toggle the tutorial. See the [integration handoff](SCRUM-115-Unity-Integration-Handoff.md) for the Play Mode and Android checks.

- **Wave** opens first. Tap a wave tile and then **Load Preset**. Confirm replacement when the loaded QA resort would be reset. Set simulation speed with **1×**, **2×** or **3×**. Start the wave from the island. During a paused QA wave, **Finish on Resume** queues the finish and keeps the simulation frozen until Resume.
- **Resort** shows owned and eligible buildings, levels and staffing. Select a building for individual level changes, or use the controls under **All owned buildings**. **Build Eligible Buildings** respects the usual Pool and Bungalows gates. Use the quick resource buttons or enter a custom positive amount. **View staffing limit** reports the current composition.
- **Results** shows the latest completed wave and its per-building waits. Claim and Continue preserve it. Use **Copy JSON** before replacing the QA session if you want to compare runs.
- **Diagnostics** includes session details, the **FPS / RAM** switch, the tutorial switch and the collapsed **Console**. The FPS readout stays visible after closing the panel. RAM is Android process PSS and is sampled on the device.

While awaiting a wave in a QA session, R resets the temporary resort to the Wave 1 preset. The shortcut is ignored while the debug panel or Save Manager is open. Return to the Main Menu to resume an ordinary save.

In a QA session, F1, F2 and F3 set every owned building to level 1, 2 or 3 between waves. The Building Info panel can stay open and updates immediately. Leave text fields and close other gameplay dialogs before using the shortcuts. Level changes are free and update capacity, building art and building details.

| Command | Behavior |
| --- | --- |
| `help [page]` | List commands and descriptions, three per page. |
| `add_coins 100`, `add_energy 50` | Add a positive integer amount within the resource limit. |
| `set_buildings_level <1-3>` | Set the level of every owned building for free. |
| `set_building_level <building_id> <1-3>` | Set one owned building. IDs are Reception, Restaurant, BeachBar, Pool and Bungalows. |
| `unlock_all` | Construct eligible buildings for free while awaiting a wave. Pool and Bungalows still require their normal wave milestones. Each receives its usual worker. |
| `wave_status`, `game_status` | Inspect the wave and checkpoint. Game status also shows resources, buildings, workers and the verified active slot when available. |
| `next_wave` | Start the next QA wave after resuming gameplay. Claim any outstanding reward first. |
| `complete_wave [on_resume]` | Simulate the current QA wave through arrivals, service and resolution. Use `complete_wave on_resume` from the pause menu, then close the panel and tap **Resume**. Claim the reward on the results screen. |
| `wave_report [copy]` | Show the last finished wave in the current QA session. Use `wave_report copy` to copy its formatted JSON to the system clipboard. |
| `set_wave <1-8>` | Open an isolated QA preset in `AWAITING_WAVE`. Skipped waves award no resources. |
| `load_preset <name>` | Requires a custom preset adapter and an existing QA session between waves. The built-in wave presets use `set_wave`. |
| `set_workers_max` | Report the prototype staffing limit. All existing workers are already assigned, with one owned building vacant. |
| `reset_workers` | Restore default assignments between waves, preserving worker IDs and headcount. |
| `game_speed <1-3>` | Set the current wave simulation speed. Use 1 for normal speed. Pause and application suspension still stop simulation. |
| `fps` | Toggle live FPS and Android process memory. The readout stays visible after closing the panel. |

For balance comparisons, replay the same wave with the same owned buildings. Change one variable, such as a Worker assignment, building level, or Energy Boost. Compare served counts, average and maximum waiting time, and total waiting attributed to capacity versus unstaffed service. Copy each report before resetting the preset.

The JSON includes `schemaVersion`, `waveId`, starting building levels and capacities, starting Worker assignments, the outcome, rewards, and per-building waits. Building IDs use the stable `BuildingId` names. Average and maximum waits use seconds. Wait totals use need-seconds, so two needs waiting for three seconds contribute six need-seconds. `staffedWaitNeedSeconds` tracks waits while a building had a Worker. Claiming rewards, continuing, and starting the next wave preserve the last completed report until a new wave completes. A fresh QA preset clears it. If no report is available, the command leaves the clipboard unchanged.

Resource, building, Worker and simulation controls require an isolated QA session. Wave commands use the same gameplay lifecycle and store QA checkpoints in memory. Selecting a different preset replaces the temporary state. Production slots remain available through the Main Menu.

To extend the registry, call `Register` in `DebugCommandManager` with the command name, parameter syntax, description and handler. Help entries come from the registry.

In a QA session, verify F1–F3 change owned building art and capacity and refresh an open Building Info panel. Check locked buildings and try the shortcuts while typing and while either overlay is open. Verify F9 blocks background clicks, R resets the QA preset and F9 still opens after R. Try invalid values, complete a wave twice, verify rewards can be claimed once, test speed while paused and check the shortcuts in a production build.
