# SCRUM-115 Unity integration handoff

The Editor and Android Development Builds open Developer Mode through **Pause → Settings → Developer Mode**. The existing `PauseMenuController` binding opens `Assets/Resources/DebugModePanel.prefab` under `GameUI` in `Resort.unity`. The top strip shows session, phase, wave, speed and balances. The tabs share a scrollable viewport with the status strip and Close above it.

## Touch workflow

1. On **Wave**, select **7** and tap **Load Preset**. Loading another preset prompts for confirmation if it replaces the temporary resort. Loading the same unplayed preset preserves its setup. Earlier waves are accounted for without any reward.
2. On **Resort**, select an owned building and set **Lv3**. Add Coins or Energy using a quick amount or the custom field. **Build Eligible Buildings** respects Pool eligibility at Wave 4 and Bungalows eligibility at Wave 7. **Reset Workers** preserves the headcount and restores assignments.
3. Return to **Wave** and select **3×**. Tap **Close**, **Back**, **Resume** and then **Start Wave** on the island. While the wave is incoming or active, open the panel from Pause and tap **Finish on Resume**. Close and reopen the panel to verify the queued indicator. Then close it, go back and resume the game. Claim the result and continue.
4. Open **Results**. Check wave number, satisfaction, stars, rewards and the building table. Average and maximum waits use seconds. Total wait uses need-seconds. **Copy JSON** uses the canonical report export. Copy before resetting if you want two runs available for comparison.
5. On **Diagnostics**, toggle **FPS / RAM**, then close the panel and verify the indicator remains visible and does not intercept touches. Expand **Console** to enter a command or open help. The prefab ships without a named preset adapter. Desktop F6, F9, Escape and the existing gameplay hotkeys are still available.
6. Return to the Main Menu and use **Continue** or **Save Files** to load an ordinary slot. A temporary QA resort does not write to normal saves.

## Verification

- Run `MobileDeveloperModeTests` and `MobileDeveloperModeBuildTests` in Edit Mode with the Android target. The build fixture compiles Android release player scripts and checks the Developer Mode entry points.
- Run the Developer Mode fixtures in `MainMenuNavigationTests` in Play Mode. They route clicks through the scene EventSystem and use temporary save slots. Set `RESORT_EMPIRE_LOCAL_PLAYMODE_TESTS=1` for offline batch PlayMode runs.
- Compare the prefab in two Android landscape proportions. On a device, repeat the touch flow in an Android Development Build. Test screen cutouts, scrolling and the on-screen keyboard with both the custom amount and Console. Check the FPS and RAM overlay and the clipboard. Install a release Android APK to verify the Developer Mode entry is unavailable.
- The Pool unlock announcement on repeat Wave 3 attempts can be suppressed by the scene's announcement history. Purchase eligibility still updates.

See [Debug Mode](DebugMode.md) for command syntax and report fields.
