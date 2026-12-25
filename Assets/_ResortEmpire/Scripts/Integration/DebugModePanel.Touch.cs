#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Integration
{
    public sealed partial class DebugModePanel
    {
        private static readonly string[] Tabs = { "Wave", "Resort", "Results", "Diagnostics" };
        private static readonly BuildingId[] ResortBuildings =
        {
            BuildingId.Reception, BuildingId.Restaurant, BuildingId.BeachBar, BuildingId.Pool, BuildingId.Bungalows
        };
        private static readonly Color32 SelectedColor = new Color32(33, 111, 98, 255);
        private static readonly Color32 IdleColor = new Color32(247, 230, 193, 255);
        private static readonly Color32 DarkText = new Color32(63, 48, 30, 255);
        private readonly Dictionary<string, RectTransform> controls = new Dictionary<string, RectTransform>();
        private TMP_InputField amountInput;
        private ScrollRect scroll;
        private string currentTab;
        private int pendingWave = 1;
        private bool confirmingPreset;
        private float refreshAt;
        private Rect panelArea;
        private TMP_InputField keyboardField;

        private void BindTouchPanel()
        {
            foreach (var rect in panel.GetComponentsInChildren<RectTransform>(true))
                controls.TryAdd(rect.name, rect);
            amountInput = Control<TMP_InputField>("ResourceAmount");
            scroll = Control<ScrollRect>("Pages");
            foreach (var tab in Tabs) Bind("Tab" + tab, () => SwitchTab(tab));
            for (var wave = 1; wave <= 8; wave++)
            {
                var choice = wave;
                Bind("Wave" + choice, () =>
                {
                    pendingWave = choice;
                    confirmingPreset = false;
                    Label("PresetFeedback", "");
                    RefreshTouchPanel();
                });
            }
            Bind("LoadPreset", RequestPreset);
            Bind("ConfirmPreset", ApplyPreset);
            Bind("CancelPreset", () =>
            {
                confirmingPreset = false;
                RefreshTouchPanel();
            });
            Bind("FinishOnResume", () => Act("complete_wave on_resume", "WaveFeedback"));
            foreach (var id in ResortBuildings)
                Bind("Building" + id, () => { selectedBuilding = id; RefreshTouchPanel(); });
            for (var level = 1; level <= 3; level++)
            {
                var choice = level;
                Bind("Speed" + choice, () => Act($"game_speed {choice}", "SpeedFeedback"));
                Bind("Level" + choice, () => Act($"set_building_level {selectedBuilding} {choice}", "ResortFeedback"));
                Bind("AllLevel" + choice, () => Act($"set_buildings_level {choice}", "ResortFeedback"));
            }
            Bind("BuildEligible", () => Act("unlock_all", "ResortFeedback"));
            Bind("ResetWorkers", () => Act("reset_workers", "ResortFeedback"));
            Bind("WorkerInfo", () => Act("set_workers_max", "WorkerFeedback"));
            Bind("CustomCoins", () => Act($"add_coins {amountInput.text}", "ResourceFeedback"));
            Bind("CustomEnergy", () => Act($"add_energy {amountInput.text}", "ResourceFeedback"));
            Bind("CopyJson", () => Act("wave_report copy", "ResultsFeedback"));
            Bind("FpsRam", () => Act("fps", "DiagnosticsFeedback"));
            Bind("ConsoleToggle", () =>
            {
                var expand = !controls["ConsoleBody"].gameObject.activeSelf;
                SetVisible("ConsoleBody", expand);
                Caption("ConsoleToggle", expand ? "Hide Console" : "Show Console");
                if (!expand) input.DeactivateInputField();
            });
            Bind("ConsoleHelp", () => SubmitConsole("help"));
        }

        private void SubmitConsole(string command)
        {
            input.DeactivateInputField();
            var result = commands.ExecuteResult(command);
            output.color = result.Succeeded ? DarkText : new Color32(143, 49, 39, 255);
            Publish(result);
            scroll.StopMovement();
            Canvas.ForceUpdateCanvases();
            var range = scroll.content.rect.height - scroll.viewport.rect.height;
            if (range <= 0f) return;
            var outputTop = scroll.content.InverseTransformPoint(
                output.rectTransform.TransformPoint(new Vector3(0f, output.rectTransform.rect.yMax))).y;
            var offset = scroll.content.rect.yMax - outputTop;
            var visibleOffset = (1f - scroll.verticalNormalizedPosition) * range;
            if (offset >= visibleOffset + scroll.viewport.rect.height - output.fontSize)
                scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01((offset - output.fontSize) / range);
        }

        private void OpenTouchPanel()
        {
            var wave = DisplayWave();
            pendingWave = Mathf.Clamp(wave > 0 ? wave : 1, 1, 8);
            confirmingPreset = false;
            SetVisible("ConsoleBody", false);
            Caption("ConsoleToggle", "Show Console");
            SwitchTab("Wave");
            UpdateTouchPanel();
        }

        private void SwitchTab(string tab)
        {
            input.DeactivateInputField();
            amountInput.DeactivateInputField();
            confirmingPreset = false;
            currentTab = tab;
            foreach (var item in Tabs) SetVisible("Page" + item, item == tab);
            scroll.StopMovement();
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition = 1f;
            RefreshTouchPanel();
        }

        private void RequestPreset()
        {
            if (gameplay != null && gameplay.DebugPresetWouldReplace(pendingWave))
            {
                confirmingPreset = true;
                RefreshTouchPanel();
                return;
            }
            ApplyPreset();
        }

        private void ApplyPreset()
        {
            confirmingPreset = false;
            var replaces = gameplay != null && (!gameplay.IsDebugSession || gameplay.DebugPresetWouldReplace(pendingWave));
            if (Act($"set_wave {pendingWave}", "PresetFeedback") && replaces)
            {
                foreach (var feedback in new[] { "SpeedFeedback", "WaveFeedback", "ResortFeedback", "ResourceFeedback", "WorkerFeedback", "ResultsFeedback" })
                    Label(feedback, "");
                amountInput.SetTextWithoutNotify("");
            }
        }

        private bool Act(string command, string feedback)
        {
            var result = commands.ExecuteResult(command);
            Label(feedback, result.Message);
            Control<TMP_Text>(feedback).color = result.Succeeded ? SelectedColor : new Color32(143, 49, 39, 255);
            Publish(result);
            return result.Succeeded;
        }

        private int DisplayWave() => gameplay == null ? 0
            : gameplay.CurrentPhase == GamePhase.AWAITING_WAVE ? gameplay.NextWaveForecast.WaveId
            : gameplay.CurrentWaveResult?.WaveId ?? gameplay.CurrentWaveSnapshot?.WaveId ?? 0;

        private void RefreshTouchPanel()
        {
            if (currentTab == null) return;
            var qa = IsQaSession;
            var configured = gameplay != null && gameplay.IsConfigured && gameplay.TotalWaves > 0;
            var phase = configured ? gameplay.CurrentPhase : GamePhase.AWAITING_WAVE;
            var awaiting = configured && phase == GamePhase.AWAITING_WAVE;
            var wave = DisplayWave();
            var phaseName = phase switch
            {
                GamePhase.WAVE_INCOMING => "Incoming",
                GamePhase.WAVE_ACTIVE => "Serving",
                GamePhase.WAVE_PAUSED => "Wave paused",
                GamePhase.WAVE_RESOLVING => "Scoring",
                GamePhase.WAVE_COMPLETE => "Claim rewards",
                GamePhase.UPGRADE => "Between waves",
                _ => "Awaiting wave"
            };
            Label("WaveStatus", configured ? $"Wave {(wave > 0 ? wave.ToString() : "—")}  ·  {phaseName}" : "Session unavailable");
            Label("SessionStatus", qa ? "Temporary QA Session" : "Normal Save");
            Label("CoinStatus", $"Coins  {Coins:N0}");
            Label("EnergyStatus", $"Energy  {Energy:N0}");
            Label("SpeedStatus", $"{gameplay?.DebugSimulationSpeed ?? 1}×");
            foreach (var tab in Tabs) Highlight("Tab" + tab, currentTab == tab);

            var queued = configured && gameplay.DebugWaveFinishQueued;
            var pausedWave = phase == GamePhase.WAVE_PAUSED ||
                (phase == GamePhase.WAVE_INCOMING || phase == GamePhase.WAVE_ACTIVE) && Time.timeScale <= 0f;
            Label("FinishState", queued ? "Wave finish queued" : pausedWave
                ? "Finishes when gameplay resumes." : "Pause an incoming or active wave to finish it.");
            Enable("FinishOnResume", configured && pausedWave && !queued);
            Label("PresetHint", awaiting ? $"Selected wave {pendingWave}. Start the wave from the island."
                : "Load a preset while awaiting the next wave.");
            SetVisible("PresetConfirmation", confirmingPreset);
            Label("ConfirmText", $"Replace this temporary resort with Wave {pendingWave}? Its setup and report will be cleared.");
            Enable("LoadPreset", awaiting && pendingWave <= gameplay.TotalWaves && !confirmingPreset);
            Enable("ConfirmPreset", awaiting);
            for (var choice = 1; choice <= 8; choice++)
            {
                Highlight("Wave" + choice, choice == pendingWave);
                Enable("Wave" + choice, configured && choice <= gameplay.TotalWaves);
            }
            for (var speed = 1; speed <= 3; speed++)
            {
                Caption("Speed" + speed, $"{speed}×");
                Highlight("Speed" + speed, speed == (gameplay?.DebugSimulationSpeed ?? 1));
                Enable("Speed" + speed, configured);
            }
            Label("SpeedHint", configured ? "Applies to wave simulation in this session." : "Open a resort to change speed.");

            if (currentTab == "Resort") RefreshResort(configured, phase);
            if (currentTab == "Results") RefreshResults();
            if (currentTab == "Diagnostics")
            {
                Label("SessionDetails", commands.ExecuteResult("game_status").Message);
                Caption("FpsRam", performanceReadout != null && performanceReadout.gameObject.activeSelf
                    ? "FPS / RAM: On" : "FPS / RAM: Off");
            }
        }

        private void RefreshResort(bool configured, GamePhase phase)
        {
            var selected = gameplay?.Buildings.FirstOrDefault(b => b.BuildingId == selectedBuilding) ?? default;
            var awaiting = configured && phase == GamePhase.AWAITING_WAVE;
            var canEdit = awaiting || configured && phase == GamePhase.UPGRADE;
            Label("ResortHint", !configured ? "Open a resort to use these controls."
                : !canEdit ? "Building and worker changes are available between waves."
                : !selected.IsOwned ? "Select an owned building to set its level."
                : IsQaSession ? "Changes apply to this temporary resort." : "Changes are saved to this resort.");
            foreach (var id in ResortBuildings)
            {
                var state = gameplay?.Buildings.FirstOrDefault(b => b.BuildingId == id) ?? default;
                var worker = gameplay != null && gameplay.CurrentWorkerAssignments.Any(w => w.BuildingId == id);
                var detail = state.IsOwned ? $"Lv{state.Level} · {(worker ? "Worker assigned" : "Vacant")}"
                    : state.IsEligible ? "Eligible to buy" : id == BuildingId.Pool ? "Unlocks at Wave 4"
                    : id == BuildingId.Bungalows ? "Unlocks at Wave 7" : "Unavailable";
                Caption("Building" + id, $"{BuildingName(id.ToString())}  ·  {detail}");
                Highlight("Building" + id, id == selectedBuilding);
            }
            Label("SelectedBuilding", BuildingName(selectedBuilding.ToString()));
            for (var level = 1; level <= 3; level++)
            {
                Enable("Level" + level, canEdit && selected.IsOwned);
                Highlight("Level" + level, selected.Level == level);
                Enable("AllLevel" + level, canEdit);
            }
            Enable("BuildEligible", awaiting);
            Enable("ResetWorkers", canEdit);
            var canAddResources = configured && phase != GamePhase.WAVE_RESOLVING;
            foreach (var key in new[] { "QuickCoins", "QuickEnergy", "CustomCoins", "CustomEnergy" }) Enable(key, canAddResources);
            Enable("WorkerInfo", configured);
            amountInput.interactable = canAddResources;
            Label("ResourceBalance", $"{Coins:N0} Coins  ·  {Energy:N0} Energy");
        }

        private void RefreshResults()
        {
            var report = gameplay?.DebugLastWaveReport;
            SetVisible("ReportData", report != null);
            SetVisible("EmptyReport", report == null);
            if (report == null) return;
            Label("ReportSummary", $"Wave {report.waveId}  ·  {report.outcome.satisfactionPercent:F1}% satisfaction  ·  {report.outcome.stars}/5 stars");
            Label("ReportRewards", $"{report.rewards.coins} Coins  ·  {report.rewards.energy} Energy  ·  {report.rewards.resortValue} Resort Value");
            for (var i = 0; i < ResortBuildings.Length; i++)
            {
                SetVisible("ReportRow" + i, i < report.buildingWaits.Length);
                if (i >= report.buildingWaits.Length) continue;
                var wait = report.buildingWaits[i];
                Label($"Report{i}Name", BuildingName(wait.buildingId));
                Label($"Report{i}Served", wait.servedNeeds.ToString());
                Label($"Report{i}Average", $"{wait.averageWaitSeconds:F1} s");
                Label($"Report{i}Max", $"{wait.maxWaitSeconds:F1} s");
                Label($"Report{i}Total", $"{wait.totalWaitNeedSeconds:F1} need-s");
            }
        }

        private void UpdateTouchPanel()
        {
            var area = Screen.safeArea;
            var field = Application.isMobilePlatform
                ? input.isFocused ? input : amountInput.isFocused ? amountInput : null : null;
            if (field != null)
            {
                var keyboard = TouchScreenKeyboard.area;
                var bottom = keyboard.height > 0 ? keyboard.yMax : Screen.height * 0.46f;
                area.yMin = Mathf.Min(Mathf.Max(area.yMin, bottom), area.yMax - Screen.height * 0.28f);
            }
            if (area != panelArea || field != keyboardField)
            {
                panelArea = area;
                keyboardField = field;
                var rect = (RectTransform)panel.transform;
                rect.anchorMin = new Vector2(area.xMin / Screen.width, area.yMin / Screen.height);
                rect.anchorMax = new Vector2(area.xMax / Screen.width, area.yMax / Screen.height);
                rect.offsetMin = new Vector2(26f, 18f);
                rect.offsetMax = new Vector2(-26f, -18f);
                if (field != null)
                {
                    Canvas.ForceUpdateCanvases();
                    var target = scroll.content.InverseTransformPoint(field.transform.position).y;
                    var range = scroll.content.rect.height - scroll.viewport.rect.height;
                    if (range > 0)
                        scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01((-target - scroll.viewport.rect.height / 2f) / range);
                }
            }
            if (Time.unscaledTime < refreshAt) return;
            refreshAt = Time.unscaledTime + 0.3f;
            RefreshTouchPanel();
        }

        private static string BuildingName(string id) => id == "BeachBar" ? "Beach Bar" : id;
        private T Control<T>(string key) where T : Component => controls[key].GetComponent<T>();
        private void Bind(string key, UnityEngine.Events.UnityAction action) => Control<Button>(key).onClick.AddListener(action);
        private void Label(string key, string value) => Control<TMP_Text>(key).text = value;
        private void Caption(string key, string value) => controls[key].GetComponentInChildren<TMP_Text>(true).text = value;
        private void SetVisible(string key, bool visible) => controls[key].gameObject.SetActive(visible);
        private void Enable(string key, bool enabled) => Control<Button>(key).interactable = enabled;
        private void Highlight(string key, bool selected)
        {
            Control<Image>(key).color = selected ? SelectedColor : IdleColor;
            controls[key].GetComponentInChildren<TMP_Text>(true).color = selected ? Color.white : DarkText;
        }
    }
}
#endif
