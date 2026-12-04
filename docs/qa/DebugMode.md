# Debug Mode

In the Unity Editor or a Development Build, open the panel from **Pause → Settings → Developer Mode**. Desktop users can also use F9 and Escape. The panel is instantiated under the existing GameUI canvas. See the [SCRUM-115 integration handoff](SCRUM-115-Unity-Integration-Handoff.md) for touch controls and the build checklist.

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
| `complete_wave` | Simulate the current unpaused wave through arrivals, service and resolution. The reward remains unclaimed. |
| `set_wave <1-8>` | Open an isolated QA preset in `AWAITING_WAVE`. Skipped waves award no resources. |
| `load_preset <name>` | Requires a custom preset adapter and an existing QA session between waves. The built-in wave presets use `set_wave`. |
| `set_workers_max` | Report the prototype staffing limit. All existing workers are already assigned, with one owned building vacant. |
| `reset_workers` | Restore default assignments between waves, preserving worker IDs and headcount. |
| `game_speed <1-3>` | Set the current wave simulation speed. Use 1 for normal speed. Pause and application suspension still stop simulation. |

Resource, building, Worker and simulation controls require an isolated QA session. Wave commands use the same gameplay lifecycle and store QA checkpoints in memory. Selecting a different preset replaces the temporary state. Production slots remain available through the Main Menu.

To extend the registry, call `Register` in `DebugCommandManager` with the command name, parameter syntax, description and handler. Help entries come from the registry.

In a QA session, verify F1–F3 change owned building art and capacity and refresh an open Building Info panel. Check locked buildings and try the shortcuts while typing and while either overlay is open. Verify F9 blocks background clicks, R resets the QA preset and F9 still opens after R. Try invalid values, complete a wave twice, verify rewards can be claimed once, test speed while paused and check the shortcuts in a production build.
