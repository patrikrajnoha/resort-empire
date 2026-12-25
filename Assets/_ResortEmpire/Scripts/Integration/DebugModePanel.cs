#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using TMPro;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#endif
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    [DefaultExecutionOrder(-1000)]
    public sealed partial class DebugModePanel : MonoBehaviour
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public const bool IsAvailable = true;
        internal const string CanvasHostName = "GameUI";
        public GameObject panel;
        public GameObject modalOverlay;
        public TMP_InputField input;
        public TextMeshProUGUI output;
        public Button executeButton, coinsButton, energyButton, statusButton, closeButton;
        public Button tutorialButton;
        private ResortGameplayBootstrap gameplay;
        private TextMeshProUGUI tutorialLabel;
        private DebugCommandManager commands;
        private BuildingId? selectedBuilding = BuildingId.Reception;
        private string resourceAmount;
        private TextMeshProUGUI performanceReadout;
        private float frameSampleSeconds;
        private int frameSampleCount;
        private bool applicationSuspended;
#if UNITY_ANDROID && !UNITY_EDITOR
        private double nextMemorySampleAt;
        private string memoryReadout;
#endif
        public bool IsQaSession => gameplay != null && gameplay.IsDebugSession;
        public int Coins => gameplay != null ? gameplay.Resources.Coins : 0;
        public int Energy => gameplay != null ? gameplay.Resources.Energy : 0;
        public event Action<ResortGameplayCommandResult> CommandFinished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterInstaller()
        {
            SceneManager.sceneLoaded -= Install;
            SceneManager.sceneLoaded += Install;
        }

        private static void Install(Scene scene, LoadSceneMode mode)
        {
            var canvas = GameObject.Find(CanvasHostName);
            if (canvas == null || canvas.scene != scene || canvas.GetComponentInChildren<DebugModePanel>(true) != null) return;
            var prefab = Resources.Load<GameObject>("DebugModePanel");
            if (canvas != null && prefab != null)
            {
                var instance = Instantiate(prefab, canvas.transform, false);
                var root = instance.GetComponent<RectTransform>();
                root.anchorMin = Vector2.zero;
                root.anchorMax = Vector2.one;
                root.offsetMin = Vector2.zero;
                root.offsetMax = Vector2.zero;
                root.localScale = Vector3.one;
                var modalCanvas = instance.GetComponent<Canvas>();
                modalCanvas.overrideSorting = true;
                modalCanvas.sortingOrder = short.MaxValue - 1;
            }
        }
        private void Awake()
        {
            gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();
            commands = new DebugCommandManager(gameplay, togglePerformanceMetrics: TogglePerformanceReadout,
                copyToClipboard: text => GUIUtility.systemCopyBuffer = text);
            output.textWrappingMode = TextWrappingModes.Normal;
            output.richText = false;
            executeButton.onClick.AddListener(() => SubmitConsole(input.text));
            input.onSubmit.AddListener(SubmitConsole);
            coinsButton.onClick.AddListener(() => Act("add_coins 100", "ResourceFeedback"));
            energyButton.onClick.AddListener(() => Act("add_energy 50", "ResourceFeedback"));
            statusButton.onClick.AddListener(() => Run("wave_status"));
            closeButton.onClick.AddListener(() => SetOpen(false));
            if (tutorialButton != null)
            {
                tutorialLabel = tutorialButton.GetComponentInChildren<TextMeshProUGUI>(true);
                tutorialButton.interactable = gameplay != null;
                tutorialButton.onClick.AddListener(ToggleTutorial);
            }
            BindTouchPanel();
            SetOpen(false);
        }
        private void Update()
        {
            RefreshPerformanceReadout();
            if (panel.activeSelf) UpdateTouchPanel();
            if (DebugModalState.SaveSlotsOpen) return;
            if ((Keyboard.current?.f6Key.wasPressedThisFrame == true)) ToggleTutorial();
            else if ((Keyboard.current?.f9Key.wasPressedThisFrame == true)) SetOpen(!panel.activeSelf);
            else if (panel.activeSelf && (Keyboard.current?.escapeKey.wasPressedThisFrame == true)) SetOpen(false);
        }
        public void Close() => SetOpen(false);

        public void OpenFromSettings()
        {
            if (!DebugModalState.SaveSlotsOpen)
                SetOpen(true);
        }

        public void SelectWave(int wave) => Run($"set_wave {wave}");
        public void CompleteWave() => Run("complete_wave on_resume");
        public void ShowWaveReport() => Run("wave_report");
        public void CopyWaveReport() => Run("wave_report copy");
        public void SelectBuilding(int buildingId)
        {
            if (!Enum.IsDefined(typeof(BuildingId), buildingId))
            {
                selectedBuilding = null;
                Publish(ResortGameplayCommandResult.Rejected("Choose a valid building."));
                return;
            }
            selectedBuilding = (BuildingId)buildingId;
        }

        public void SetSelectedBuildingLevel(int level)
        {
            if (selectedBuilding.HasValue) Run($"set_building_level {selectedBuilding} {level}");
            else Publish(ResortGameplayCommandResult.Rejected("Choose a valid building."));
        }
        public void SetAllOwnedBuildingLevels(int level) => Run($"set_buildings_level {level}");
        public void SetSimulationSpeed(int speed) => Run($"game_speed {speed}");
        public void SetResourceAmount(string amount) => resourceAmount = amount;
        public void AddCoins() => Run($"add_coins {resourceAmount}");
        public void AddEnergy() => Run($"add_energy {resourceAmount}");
        public void ShowStatus() => Run("game_status");
        public void TogglePerformanceMetrics() => Run("fps");

        private ResortGameplayCommandResult TogglePerformanceReadout()
        {
            if (performanceReadout == null)
            {
                var readout = new GameObject("PerformanceReadout", typeof(TextMeshProUGUI));
                readout.transform.SetParent(transform, false);
                performanceReadout = readout.GetComponent<TextMeshProUGUI>();
                performanceReadout.font = output.font;
                performanceReadout.fontSize = 24;
                performanceReadout.alignment = TextAlignmentOptions.Right;
                performanceReadout.raycastTarget = false;
                performanceReadout.rectTransform.pivot = Vector2.one;
                performanceReadout.rectTransform.sizeDelta = new Vector2(320f, 64f);
                readout.SetActive(false);
            }

            var enabled = !performanceReadout.gameObject.activeSelf;
            performanceReadout.gameObject.SetActive(enabled);
            ResetFrameSample();
            if (enabled)
            {
                PositionPerformanceReadout();
                performanceReadout.text = "FPS: ...";
#if UNITY_ANDROID && !UNITY_EDITOR
                nextMemorySampleAt = 0d;
                memoryReadout = null;
#endif
            }
            return ResortGameplayCommandResult.Success(enabled ? "Performance readout on." : "Performance readout off.");
        }

        private void RefreshPerformanceReadout()
        {
            if (applicationSuspended || performanceReadout == null || !performanceReadout.gameObject.activeSelf) return;
            frameSampleCount++;
            frameSampleSeconds += Time.unscaledDeltaTime;
            if (frameSampleSeconds < 1f) return;

            var text = $"FPS: {frameSampleCount / frameSampleSeconds:F0}";
#if UNITY_ANDROID && !UNITY_EDITOR
            var now = Time.realtimeSinceStartupAsDouble;
            if (now >= nextMemorySampleAt)
            {
                nextMemorySampleAt = now + 3d;
                memoryReadout = ReadAndroidMemory();
            }
            text += "\n" + memoryReadout;
#endif
            PositionPerformanceReadout();
            performanceReadout.text = text;
            ResetFrameSample();
        }

        private void PositionPerformanceReadout()
        {
            var safeArea = Screen.safeArea;
            var corner = new Vector2(safeArea.xMax / Screen.width, safeArea.yMax / Screen.height);
            var rect = performanceReadout.rectTransform;
            rect.anchorMin = rect.anchorMax = corner;
            rect.anchoredPosition = panel.activeSelf ? new Vector2(-252f, -38f) : new Vector2(-16f, -12f);
        }

        private void OnApplicationPause(bool paused)
        {
            applicationSuspended = paused;
            ResetFrameSample();
        }

        private void ResetFrameSample()
        {
            frameSampleCount = 0;
            frameSampleSeconds = 0f;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static string ReadAndroidMemory()
        {
            try
            {
                using var androidDebug = new AndroidJavaClass("android.os.Debug");
                var pssKilobytes = androidDebug.CallStatic<long>("getPss");
                if (pssKilobytes > 0) return $"RAM (PSS): {pssKilobytes / 1024d:F0} MiB";
            }
            catch (AndroidJavaException)
            {
                // A failed memory sample should not interrupt the FPS display.
            }
            return "RAM (PSS): unavailable";
        }
#endif

        private void SetOpen(bool open)
        {
            DebugModalState.SetOpen(open);
            modalOverlay.SetActive(open);
            panel.SetActive(open);
            if (performanceReadout != null) PositionPerformanceReadout();
            if (open)
            {
                RefreshTutorialLabel();
                OpenTouchPanel();
            }
            else
            {
                input.DeactivateInputField();
                amountInput.DeactivateInputField();
            }
        }

        private void ToggleTutorial()
        {
            if (gameplay == null) return;
            gameplay.DebugTutorialEnabled = !gameplay.DebugTutorialEnabled;
            RefreshTutorialLabel();
        }

        private void RefreshTutorialLabel()
        {
            if (tutorialLabel != null && gameplay != null)
            {
                var state = gameplay.DebugTutorialEnabled ? "TUTORIAL ON" : "TUTORIAL OFF";
                tutorialLabel.text = Application.isMobilePlatform ? state : state + " (F6)";
            }
        }

        private void OnDisable()
        {
            DebugModalState.SetOpen(false);
            if (performanceReadout != null) performanceReadout.gameObject.SetActive(false);
            ResetFrameSample();
        }
        private void Run(string command)
        {
            if (commands != null) Publish(commands.ExecuteResult(command));
        }

        private void Publish(ResortGameplayCommandResult result)
        {
            output.text = result.Message;
            CommandFinished?.Invoke(result);
            if (panel.activeSelf) RefreshTouchPanel();
        }
#else
        public const bool IsAvailable = false;
        private void OnEnable() => gameObject.SetActive(false);
#endif
    }
}
