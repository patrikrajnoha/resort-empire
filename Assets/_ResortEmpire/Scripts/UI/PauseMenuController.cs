using UnityEngine.InputSystem;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.UI;

namespace ResortEmpire.Gameplay.UI
{
    public class PauseMenuController : MonoBehaviour
    {
        [Header("Gameplay")]
        [SerializeField] private ResortGameplayBootstrap gameplay;

        [Header("Pause Menu")]
        [SerializeField] private Button pauseButton;
        [SerializeField] private GameObject pauseOverlay;
        [SerializeField] private GameObject pausePanel;
        [SerializeField] private Button resumeButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button mainMenuButton;

        [Header("Settings")]
        [SerializeField] private GameObject settingsPanel;
        [SerializeField] private Button backButton;
        [SerializeField] private Slider musicSlider;
        [SerializeField] private Slider sfxSlider;
        [SerializeField] private TMP_Dropdown languageDropdown;
        [SerializeField] private Button howToPlayButton;
        [SerializeField] private HowToPlayView howToPlay;
        [SerializeField] private Button developerModeButton;

        [Header("Audio - Optional")]
        [SerializeField] private AudioMixer audioMixer;
        [SerializeField] private string musicParameter = "MusicVolume";
        [SerializeField] private string sfxParameter = "SfxVolume";

        [Header("Text")]
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI warningText;

        private const string MusicKey = "MusicVolume";
        private const string SfxKey = "SfxVolume";
        private const string LanguageKey = "GameLanguage";

        private TextMeshProUGUI resumeLabel;
        private TextMeshProUGUI menuLabel;

        private bool isPaused;
        private bool pausedWaveByMenu;
        private bool confirmingExit;
        private SaveSlotOverlayController saveManager;
        private Button saveGameButton, loadGameButton;
        private Vector2 warningPosition;
        private static bool developerMode;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetDeveloperMode() => developerMode = false;

        private float previousTimeScale = 1f;

        public bool IsPaused => isPaused;

        private void Awake()
        {
            if (gameplay == null)
                gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();

            resumeLabel = resumeButton.GetComponentInChildren<TextMeshProUGUI>(true);
            menuLabel = mainMenuButton.GetComponentInChildren<TextMeshProUGUI>(true);
            saveManager = FindAnyObjectByType<SaveSlotOverlayController>();
            if (warningText != null) warningPosition = warningText.rectTransform.anchoredPosition;

            // Pause menu buttons
            pauseButton.onClick.AddListener(OpenPauseMenu);
            resumeButton.onClick.AddListener(OnResumePressed);
            settingsButton.onClick.AddListener(OpenSettings);
            mainMenuButton.onClick.AddListener(OnMainMenuPressed);

            // Settings buttons
            backButton.onClick.AddListener(CloseSettings);
            if (howToPlayButton != null && howToPlay != null)
                howToPlayButton.onClick.AddListener(OpenHowToPlay);

            // Volume sliders
            musicSlider.onValueChanged.AddListener(SetMusicVolume);
            sfxSlider.onValueChanged.AddListener(SetSfxVolume);

            // Language selection
            languageDropdown.onValueChanged.AddListener(SetLanguage);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (developerModeButton != null)
                developerModeButton.onClick.AddListener(OpenDeveloperMode);
            if (saveManager != null)
            {
                saveGameButton = CreateSaveAction("SaveGameButton", "SAVE GAME", -106f, SaveGame);
                loadGameButton = CreateSaveAction("LoadGameButton", "LOAD GAME", 106f, LoadGame);
            }
#else
            if (developerModeButton != null)
                developerModeButton.gameObject.SetActive(false);
#endif

            LoadSettings();

            settingsPanel.SetActive(false);
            pausePanel.SetActive(true);
            pauseOverlay.SetActive(false);

            ResetMenu();
        }

        // =====================================
        // PAUSE
        // =====================================

        public void OpenPauseMenu()
        {
            if (isPaused || GameSessionNavigator.IsTransitioning)
                return;

            if (gameplay == null)
                gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();

            pausedWaveByMenu = false;

            if (gameplay != null &&
                gameplay.CurrentPhase == GamePhase.WAVE_ACTIVE)
            {
                var result = gameplay.TryPauseWave();

                if (!result.Succeeded)
                {
                    Debug.LogWarning(result.Message);
                    return;
                }

                pausedWaveByMenu = true;
            }

            previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;

            isPaused = true;

            ResetMenu();

            settingsPanel.SetActive(false);
            pausePanel.SetActive(true);
            pauseOverlay.SetActive(true);
            RefreshSaveActions();
        }

        private void OnResumePressed()
        {
            if (confirmingExit)
            {
                ResetMenu();
                return;
            }

            ResumeGame();
        }

        public void ResumeGame()
        {
            if (!isPaused || saveManager?.IsOpen == true)
                return;

            if (pausedWaveByMenu)
            {
                var result = gameplay.TryResumeWave();

                if (!result.Succeeded)
                {
                    ShowWarning(result.Message);
                    return;
                }
            }

            pausedWaveByMenu = false;
            isPaused = false;

            Time.timeScale = previousTimeScale;

            howToPlay?.Close();
            settingsPanel.SetActive(false);
            pausePanel.SetActive(true);
            pauseOverlay.SetActive(false);
        }

        // =====================================
        // SETTINGS
        // =====================================

        public void OpenSettings()
        {
            if (!isPaused || saveManager?.IsOpen == true)
                return;

            pausePanel.SetActive(false);
            settingsPanel.SetActive(true);
        }

        public void CloseSettings()
        {
            howToPlay?.Close();
            settingsPanel.SetActive(false);
            pausePanel.SetActive(true);
            RefreshSaveActions();
        }

        private void Update()
        {
            RefreshSaveActions();
            if (CanUseSaveTools() && saveManager != null && !DebugModalState.BlocksInput && (Keyboard.current?.f5Key.wasPressedThisFrame == true))
                LoadGame();
            if (howToPlay != null && howToPlay.IsOpen && !DebugModalState.BlocksInput && (Keyboard.current?.escapeKey.wasPressedThisFrame == true))
                CloseHowToPlay();
        }

        private void OpenHowToPlay()
        {
            if (!isPaused || !settingsPanel.activeInHierarchy) return;
            settingsPanel.SetActive(false);
            var canTurnOffHints = gameplay != null && gameplay.ProfileId != null
                && gameplay.Tutorial < TutorialMilestone.Completed;
            howToPlay.Open(CloseHowToPlay, canTurnOffHints ? TurnOffHints : null);
        }

        private bool TurnOffHints()
        {
            var result = gameplay.TryAdvanceTutorial(TutorialMilestone.Skipped);
            return result.Succeeded || gameplay.Tutorial == TutorialMilestone.Skipped;
        }

        private void CloseHowToPlay()
        {
            howToPlay.Close();
            if (isPaused) settingsPanel.SetActive(true);
        }

        private void LoadSettings()
        {
            float music = PlayerPrefs.GetFloat(MusicKey, 1f);
            float sfx = PlayerPrefs.GetFloat(SfxKey, 1f);

            musicSlider.SetValueWithoutNotify(music);
            sfxSlider.SetValueWithoutNotify(sfx);

            ApplyVolume(musicParameter, music);
            ApplyVolume(sfxParameter, sfx);

            // Language selection is prepared for future localization.
            languageDropdown.ClearOptions();

            languageDropdown.AddOptions(new List<string>
            {
                "English",
                "Slovenčina"
            });

            int language = PlayerPrefs.GetInt(LanguageKey, 0);

            languageDropdown.SetValueWithoutNotify(
                Mathf.Clamp(language, 0, 1)
            );

            languageDropdown.RefreshShownValue();
        }

        public void SetMusicVolume(float value)
        {
            PlayerPrefs.SetFloat(MusicKey, value);
            PlayerPrefs.Save();

            ApplyVolume(musicParameter, value);
        }

        public void SetSfxVolume(float value)
        {
            PlayerPrefs.SetFloat(SfxKey, value);
            PlayerPrefs.Save();

            ApplyVolume(sfxParameter, value);
        }

        private void ApplyVolume(string parameter, float value)
        {
            // Audio Mixer can be assigned when audio is implemented.
            if (audioMixer == null)
                return;

            float decibels = value <= 0.0001f
                ? -80f
                : Mathf.Log10(value) * 20f;

            audioMixer.SetFloat(parameter, decibels);
        }

        public void SetLanguage(int index)
        {
            PlayerPrefs.SetInt(LanguageKey, index);
            PlayerPrefs.Save();

            // Actual translations will be connected later.
        }

        // =====================================
        // DEVELOPER MODE
        // =====================================

        public void OpenDeveloperMode()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!isPaused || !settingsPanel.activeInHierarchy || saveManager?.IsOpen == true) return;
            if (developerMode)
            {
                developerMode = false;
                RefreshSaveActions();
                return;
            }
            var debugPanel = FindAnyObjectByType<DebugModePanel>();

            if (debugPanel == null)
            {
                Debug.LogWarning(
                    "Developer Mode panel was not found."
                );
                return;
            }

            developerMode = true;
            RefreshSaveActions();
            debugPanel.OpenFromSettings();
#endif
        }

        private bool CanUseSaveTools()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return developerMode && isPaused && pausePanel.activeInHierarchy && !confirmingExit
                && !GameSessionNavigator.IsTransitioning && gameplay != null && gameplay.IsConfigured;
#else
            return false;
#endif
        }

        private Button CreateSaveAction(string name, string label, float x, UnityEngine.Events.UnityAction action)
        {
            var button = Instantiate(settingsButton, pausePanel.transform, false);
            button.name = name;
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(action);
            var rect = (RectTransform)button.transform;
            rect.anchoredPosition = new Vector2(x, -218f);
            rect.sizeDelta = new Vector2(198f, 60f);
            var caption = button.GetComponentInChildren<TextMeshProUGUI>();
            caption.text = label;
            caption.enableAutoSizing = true;
            caption.fontSizeMin = 18f;
            caption.fontSizeMax = 32f;
            button.gameObject.SetActive(false);
            return button;
        }

        private void RefreshSaveActions()
        {
            var visible = CanUseSaveTools();
            if (saveGameButton != null && saveGameButton.gameObject.activeSelf != visible)
            {
                saveGameButton.gameObject.SetActive(visible);
                loadGameButton.gameObject.SetActive(visible);
                if (warningText != null)
                    warningText.rectTransform.anchoredPosition = warningPosition + (visible ? Vector2.down * 18f : Vector2.zero);
            }
            if (developerModeButton != null && developerModeButton.gameObject.activeInHierarchy)
            {
                var label = developerModeButton.GetComponentInChildren<TextMeshProUGUI>();
                if (label != null) label.text = developerMode ? "DEVELOPER MODE: ON" : "DEVELOPER MODE: OFF";
            }
        }

        private void SaveGame()
        {
            if (!CanUseSaveTools() || saveManager == null || saveManager.IsOpen) return;
            ShowWarning(saveManager.SaveActiveSlot(gameplay));
        }

        private void LoadGame()
        {
            if (!CanUseSaveTools() || saveManager == null || saveManager.IsOpen) return;
            saveManager.OpenFromPause(gameplay, CanUseSaveTools);
        }

        // =====================================
        // MAIN MENU
        // =====================================

        private void OnMainMenuPressed()
        {
            if (!isPaused || GameSessionNavigator.IsTransitioning || saveManager?.IsOpen == true)
                return;

            if (confirmingExit)
            {
                ReturnToMainMenu();
                return;
            }

            if (gameplay != null && gameplay.IsConfigured)
            {
                var result = gameplay.TrySaveProgress();

                if (!result.Succeeded)
                {
                    ShowExitConfirmation(result.Message);
                    return;
                }
            }

            ReturnToMainMenu();
        }

        private void ShowExitConfirmation(string reason)
        {
            confirmingExit = true;

            titleText.text = "UNSAVED PROGRESS";

            warningText.text =
                "Leaving may discard unsaved progress.\n" +
                reason;

            warningText.gameObject.SetActive(true);

            if (resumeLabel != null)
                resumeLabel.text = "CANCEL";

            if (menuLabel != null)
                menuLabel.text = "LEAVE";
        }

        private void ReturnToMainMenu()
        {
            if (!GameSessionNavigator.TryReturnToMainMenu())
            {
                // Keep the simulation frozen if navigation fails.
                Time.timeScale = 0f;

                titleText.text = "NAVIGATION FAILED";

                ShowWarning("Could not open the Main Menu.");
            }
        }

        private void ShowWarning(string message)
        {
            if (warningText == null)
                return;

            warningText.text = message;
            warningText.gameObject.SetActive(true);
        }

        private void ResetMenu()
        {
            confirmingExit = false;

            if (titleText != null)
                titleText.text = "GAME PAUSED";

            if (warningText != null)
                warningText.gameObject.SetActive(false);

            if (resumeLabel != null)
                resumeLabel.text = "RESUME";

            if (menuLabel != null)
                menuLabel.text = "MAIN MENU";
            RefreshSaveActions();
        }

        private void OnDestroy()
        {
            if (pauseButton != null)
                pauseButton.onClick.RemoveListener(OpenPauseMenu);

            if (resumeButton != null)
                resumeButton.onClick.RemoveListener(OnResumePressed);

            if (settingsButton != null)
                settingsButton.onClick.RemoveListener(OpenSettings);

            if (mainMenuButton != null)
                mainMenuButton.onClick.RemoveListener(OnMainMenuPressed);

            if (backButton != null)
                backButton.onClick.RemoveListener(CloseSettings);

            if (howToPlayButton != null)
                howToPlayButton.onClick.RemoveListener(OpenHowToPlay);

            if (musicSlider != null)
                musicSlider.onValueChanged.RemoveListener(SetMusicVolume);

            if (sfxSlider != null)
                sfxSlider.onValueChanged.RemoveListener(SetSfxVolume);

            if (languageDropdown != null)
                languageDropdown.onValueChanged.RemoveListener(SetLanguage);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (developerModeButton != null)
                developerModeButton.onClick.RemoveListener(OpenDeveloperMode);
#endif

            if (isPaused && !GameSessionNavigator.IsTransitioning)
                Time.timeScale = previousTimeScale;
        }
    }
}
