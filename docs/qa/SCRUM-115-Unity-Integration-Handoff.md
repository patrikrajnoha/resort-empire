# SCRUM-115 Unity integration handoff

## QA session behavior

In the Resort scene, tap **Pause → Settings → Developer Mode**. Close and reopen the panel from the same Settings button before or after selecting a preset. Select a wave from 1 to 8 while the resort is awaiting a wave. Each new selection starts a temporary QA resort at the selected wave, with the configured starting balances, three level-1 buildings, two Workers and the tutorial skipped. Selecting the current preset again before playing it keeps its current state. Selecting a preset after playing it starts a fresh attempt and clears the previous wave's tablet progress and warnings.

The preset records earlier waves as accounted for without paying their rewards. Pool becomes purchase-eligible at Wave 4 and Bungalows at Wave 7. Purchase them through the island to test the normal Coins transaction, bundled Worker and first appearance of the new need. The existing `unlock_all` command constructs currently eligible buildings for free in the QA session.

Close Developer Mode, return from Settings and tap **Resume** to play. Start the selected wave with the normal **Start Wave** button. Wave arrivals, queues, Energy Boost and satisfaction use the existing simulation at 1×, 2× or 3×. UI and visual timing can differ from accelerated gameplay time. Loading a preset or normal save resets speed to 1×. Returning to the Main Menu discards the temporary resort. **Continue** opens the most recent valid save. Use **Save Files** to choose a specific slot.

## Scene and prefab

1. Open `Assets/_ResortEmpire/Scenes/Resort.unity`. The existing `DeveloperModeButton` in `SettingsPanel` is wired by `PauseMenuController.Awake`. Keep that binding.
2. Open `Assets/Resources/DebugModePanel.prefab` in Prefab Mode. Select its root, `DebugModePanel`. The existing component is `DebugModePanel` in `Assets/_ResortEmpire/Scripts/Integration/DebugModePanel.cs`. The scene installer instantiates this prefab under `GameUI`.
3. Keep the existing component references for `panel` → `Panel`, `modalOverlay` → `ModalOverlay`, `input` → `CommandInput`, `output` → `Output` and the existing buttons, including **Close**. The component wires those buttons in `Awake`.
4. Add the controls below under `Panel`. Choose their layout in the prefab. Use TextMeshPro for text and Unity UI Image for Canvas graphics. For each new Button, add a **Button → On Click ()** listener targeting the prefab root and select the listed method. Enter integer arguments in the Inspector for fixed-value buttons.
5. Apply and save the prefab. Enter Play Mode, open the panel from the Resort Settings and follow the checklist below. The runtime installer loads the prefab from Resources.

| UI control | Binding on `DebugModePanel` | Input or feedback |
|---|---|---|
| Wave | `SelectWave(int wave)` | Use buttons with values 1–8. Alternatively, bind a dropdown to a UI adapter that converts its zero-based index to the wave number. Label the action to show that selecting a new preset starts a temporary resort. |
| Building | `SelectBuilding(int buildingId)` | Use a TMP dropdown with options in this order and bind **On Value Changed (Int)** to the dynamic method. 0 Reception, 1 Restaurant, 2 Beach Bar, 3 Pool, 4 Bungalows. Default to Reception. |
| Building level | `SetSelectedBuildingLevel(int level)` | Use buttons with values 1, 2 and 3. Ownership is checked when applying the level. `SetAllOwnedBuildingLevels(int level)` is available for an optional bulk action. |
| Speed | `SetSimulationSpeed(int speed)` | Bind 1, 2 and 3. The 1× button restores regular speed. Changing the setting while paused keeps the game paused. |
| Coins and Energy | `SetResourceAmount(string amount)`, `AddCoins()`, `AddEnergy()` | Add one TMP Input Field with **Content Type → Integer Number** and **Line Type → Single Line**. Bind **On Value Changed (String)** to the dynamic setter. Start with an empty value. Bind each add button to its own method. Balances are available through `Coins`, `Energy` and `ShowStatus()`. Credits that would leave too little balance capacity for remaining rewards are rejected with the maximum amount that can be added. |
| Status and feedback | `ShowStatus()` | The existing `Output` TMP field displays command feedback. C# subscribers can use `CommandFinished` and inspect the `ResortGameplayCommandResult` status and message. Keep the full message readable on a landscape phone. |
| Open / Close | Existing `PauseMenuController.OpenDeveloperMode()` and `DebugModePanel.Close()` | Reuse the current Settings and Close buttons. Bind `Close()` directly if adding another close button. |

## Known limitations

- Replaying Wave 3 in the same scene may omit the automatic Pool unlock announcement because `announcedAreas` is tracked for the lifetime of the scene. The Pool still becomes eligible for purchase after Wave 3, and its purchase remains available from the island.
- The maximum Energy balance has no dedicated regression test.

## Manual Unity and Android verification

- In **File → Build Profiles**, select Android and enable **Development Build** for QA. The same controls work in the Editor. C# can use `DebugModePanel.IsAvailable` to decide whether to offer a Developer Mode entry point.
- After wiring the prefab, open Developer Mode in Play Mode. Close and reopen it before selecting a preset, then select Wave 7 and repeat the selection. Check that Pool and Bungalows are eligible and still unowned. Add Coins, buy one building and verify its Worker and need. Set its level to 3 and check the capacity and art. Try an unowned building and an invalid resource amount and check the feedback.
- Replay Wave 3 in the same scene and verify the Pool can be purchased from the island after claiming the wave reward. The automatic announcement may be absent on the replay.
- Set 3×, resume, start a wave and verify arrivals, service and drain. Pause while Energy Boost is active, wait and resume. Set 1× and verify that the next simulation step uses normal speed. Confirm that the wave reward can be claimed once.
- Return to the Main Menu and use Continue. Check that the ordinary save and the other slots retain their previous progress. Install the Android Development APK on a physical device and repeat the flow using touch in landscape.
- Build and install the Android APK with **Development Build** cleared. Verify the Settings entry is hidden and the panel cannot open through the old input paths. The command registry and privileged runtime methods compile only for the Editor and development players. The production prefab component deactivates its root if instantiated.

## Automated verification reference

- With Android active, run the EditMode fixture `MobileDeveloperModeBuildTests` to compile the release player scripts and check their Developer Mode entry points. Run `MobileDeveloperModeTests` for preset, save, speed and resource behavior. The PlayMode test `DeveloperPanelReopensByTouchAndQaExitPreservesTheSave` exercises the existing Settings and Close buttons through the scene EventSystem. Set `RESORT_EMPIRE_LOCAL_PLAYMODE_TESTS=1` for the batch PlayMode invocation to keep this local navigation run offline.
