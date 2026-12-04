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
    public sealed class DebugModePanel : MonoBehaviour
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public const bool IsAvailable = true;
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
            var canvas = GameObject.Find("GameUI");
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
            commands = new DebugCommandManager(gameplay);
            output.enableAutoSizing = true;
            output.fontSizeMin = 12;
            output.fontSizeMax = output.fontSize;
            executeButton.onClick.AddListener(() => Run(input.text));
            coinsButton.onClick.AddListener(() => Run("add_coins 100"));
            energyButton.onClick.AddListener(() => Run("add_energy 50"));
            statusButton.onClick.AddListener(() => Run("wave_status"));
            closeButton.onClick.AddListener(() => SetOpen(false));
            if (tutorialButton != null)
            {
                tutorialLabel = tutorialButton.GetComponentInChildren<TextMeshProUGUI>(true);
                tutorialButton.interactable = gameplay != null;
                tutorialButton.onClick.AddListener(ToggleTutorial);
            }
            SetOpen(false);
        }
        private void Update()
        {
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

        private void SetOpen(bool open)
        {
            DebugModalState.SetOpen(open);
            modalOverlay.SetActive(open);
            panel.SetActive(open);
            if (open)
            {
                RefreshTutorialLabel();
                ShowStatus();
            }
            if (!open && input != null) input.DeactivateInputField();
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

        private void OnDisable() { DebugModalState.SetOpen(false); }
        private void Run(string command)
        {
            if (commands != null) Publish(commands.ExecuteResult(command));
        }

        private void Publish(ResortGameplayCommandResult result)
        {
            output.text = result.Message;
            CommandFinished?.Invoke(result);
        }
#else
        public const bool IsAvailable = false;
        private void OnEnable() => gameObject.SetActive(false);
#endif
    }
}
