using UnityEngine.InputSystem;
using System;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>
    /// The Main Menu: Continue opens the most recent valid save, New Game starts a fresh resort in the active
    /// slot (after confirmation when that replaces a save). Every button locks while a scene is loading.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MainMenuController : MonoBehaviour
    {
        [SerializeField] private ResortEconomyConfig economy;
        [SerializeField] private Button continueButton;
        [SerializeField] private TextMeshProUGUI continueDetail;
        [SerializeField] private Button newGameButton;
        [SerializeField] private Button saveFilesButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private GameObject settingsOverlay;
        [SerializeField] private Button settingsCloseButton;
        [SerializeField] private Image primaryPlayFace;
        [SerializeField] private Image secondaryPlayFace;
        [SerializeField] private GameObject messageRow;
        [SerializeField] private TextMeshProUGUI messageText;
        [SerializeField] private GameObject loadingIndicator;
        [SerializeField] private GameObject confirmationDialog;
        [SerializeField] private TextMeshProUGUI confirmationText;
        [SerializeField] private Button confirmButton;
        [SerializeField] private Button cancelButton;
        [SerializeField] private SaveSlotOverlayController saveManagerPrefab;
        [SerializeField] private RectTransform saveManagerHost;
        [SerializeField] private CharacterMessageNotification characterMessages;
        [SerializeField] private RectTransform characterMessageArtwork;

        private SaveSlotOverlayController saveManager;
        private MainMenuSaveSummary summary;
        private string sessionMessage;
        private string actionMessage;
        private bool wasBusy;

        public Button ContinueButton => continueButton;
        public Button NewGameButton => newGameButton;
        public Button SaveFilesButton => saveFilesButton;
        public Button SettingsButton => settingsButton;
        public Button SettingsCloseButton => settingsCloseButton;
        public Button ConfirmButton => confirmButton;
        public Button CancelButton => cancelButton;
        public bool IsConfirmationOpen => confirmationDialog != null && confirmationDialog.activeSelf;
        public bool IsSettingsOpen => settingsOverlay != null && settingsOverlay.activeSelf;
        public bool IsBusy => GameSessionNavigator.IsTransitioning;
        public string ContinueDetail => continueDetail == null ? null : continueDetail.text;
        public string Message => messageRow != null && messageRow.activeSelf && messageText != null ? messageText.text : null;
        public MainMenuSaveSummary Summary => summary;
        internal Progression.ProgressionConfig CloudSaveConfiguration => economy?.CreateRuntimeConfig();

        private void Awake()
        {
            if (saveManagerPrefab != null && saveManagerHost != null)
            {
                saveManager = Instantiate(saveManagerPrefab, saveManagerHost, false);
                var popup = (RectTransform)saveManager.transform;
                popup.anchorMin = Vector2.zero;
                popup.anchorMax = Vector2.one;
                popup.offsetMin = popup.offsetMax = Vector2.zero;
            }
            if (continueButton != null) continueButton.onClick.AddListener(Continue);
            if (newGameButton != null) newGameButton.onClick.AddListener(RequestNewGame);
            if (saveFilesButton != null) saveFilesButton.onClick.AddListener(OpenSaveFiles);
            if (settingsButton != null) settingsButton.onClick.AddListener(OpenSettings);
            if (settingsCloseButton != null) settingsCloseButton.onClick.AddListener(CloseSettings);
            if (confirmButton != null) confirmButton.onClick.AddListener(ConfirmNewGame);
            if (cancelButton != null) cancelButton.onClick.AddListener(CancelNewGame);
        }

        private void OnDestroy()
        {
            if (continueButton != null) continueButton.onClick.RemoveListener(Continue);
            if (newGameButton != null) newGameButton.onClick.RemoveListener(RequestNewGame);
            if (saveFilesButton != null) saveFilesButton.onClick.RemoveListener(OpenSaveFiles);
            if (settingsButton != null) settingsButton.onClick.RemoveListener(OpenSettings);
            if (settingsCloseButton != null) settingsCloseButton.onClick.RemoveListener(CloseSettings);
            if (confirmButton != null) confirmButton.onClick.RemoveListener(ConfirmNewGame);
            if (cancelButton != null) cancelButton.onClick.RemoveListener(CancelNewGame);
        }

        private void OnEnable()
        {
            Time.timeScale = 1f;
            sessionMessage = GameSessionNavigator.ConsumeMenuMessage();
            SetConfirmationOpen(false);
            SetSettingsOpen(false);
            wasBusy = IsBusy;
            Refresh();
        }

        private void Update()
        {
            // Android back closes the topmost menu window.
            if (!IsBusy && Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            {
                if (IsConfirmationOpen) CancelNewGame();
                else if (IsSettingsOpen) CloseSettings();
            }
            // The menu can appear while the transition that brought it here is still finishing
            // (a failed gameplay load); show its message once that transition ends.
            if (wasBusy != IsBusy)
            {
                wasBusy = IsBusy;
                UpdateMessage();
            }
            ApplyInteractivity();
        }

        private void LateUpdate()
        {
            if (characterMessages != null)
                characterMessages.Advance(Time.unscaledDeltaTime,
                    IsBusy || IsConfirmationOpen || IsSettingsOpen || saveManager?.IsOpen == true,
                    summary, characterMessageArtwork);
        }

        private void OnDisable()
        {
            if (characterMessages != null) characterMessages.ResetSession();
        }

        /// <summary>Re-reads the saves on disk and updates both buttons and the message.</summary>
        public void Refresh()
        {
            actionMessage = null;
            if (economy == null)
            {
                summary = null;
                ShowContinue("Game data is missing");
                ShowMessage("The game configuration is missing. Reinstall the game.", true);
                ApplyInteractivity();
                return;
            }

            try { summary = MainMenuSaves.Read(ResortSaveLocation.Root, economy.CreateRuntimeConfig()); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is ArgumentException || exception is InvalidOperationException)
            {
                summary = null;
                ShowContinue("Saves could not be read");
                ShowMessage("Your saves could not be read: " + exception.Message, true);
                ApplyInteractivity();
                return;
            }

            switch (summary.ContinueState)
            {
                case MainMenuContinueState.Available:
                    ShowContinue(DescribeSave(summary));
                    break;
                case MainMenuContinueState.Unreadable:
                    ShowContinue("Save could not be loaded");
                    break;
                default:
                    ShowContinue("No saved resort yet");
                    break;
            }
            UpdateMessage();
            ApplyInteractivity();
        }

        private void Continue()
        {
            if (IsBusy || IsConfirmationOpen || IsSettingsOpen || saveManager?.IsOpen == true || summary == null || !summary.CanContinue) return;
            try
            {
                if (!GameSessionNavigator.TryContinue(ResortSaveLocation.Root, summary.ContinueSlot.SlotNumber))
                    Fail("The resort could not be opened. Please try again.");
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Fail("Your save could not be selected: " + exception.Message);
            }
            ApplyInteractivity();
        }

        private void RequestNewGame()
        {
            if (IsBusy || IsConfirmationOpen || IsSettingsOpen || saveManager?.IsOpen == true || summary == null) return;
            if (!summary.NewGameReplacesSave) { StartNewGame(); return; }

            confirmationText.text = summary.NewGameSlot.Status == SaveSlotStatus.Corrupted
                ? "Your unreadable save will be replaced.\nThis cannot be undone."
                : "Your resort (" + WaveLabel(summary.NewGameSlot.CurrentWave, summary.TotalWaves)
                  + ") will be replaced.\nThis cannot be undone.";
            SetConfirmationOpen(true);
            ApplyInteractivity();
        }

        private void ConfirmNewGame()
        {
            if (IsBusy || !IsConfirmationOpen) return;
            SetConfirmationOpen(false);
            StartNewGame();
        }

        private void CancelNewGame()
        {
            if (IsBusy) return;
            SetConfirmationOpen(false);
            ApplyInteractivity();
        }

        private void StartNewGame()
        {
            if (!GameSessionNavigator.TryStartNewGame(ResortSaveLocation.Root, summary.NewGameSlot.SlotNumber,
                economy.CreateRuntimeConfig(), out var error))
            {
                Refresh();
                Fail(error);
                return;
            }
            UpdateMessage();
            ApplyInteractivity();
        }

        private void Fail(string message)
        {
            actionMessage = message;
            UpdateMessage();
            ApplyInteractivity();
        }

        private void ApplyInteractivity()
        {
            var idle = !IsBusy && !IsConfirmationOpen && saveManager?.IsOpen != true;
            var mainMenuIdle = idle && !IsSettingsOpen;
            if (continueButton != null) continueButton.interactable = mainMenuIdle && summary != null && summary.CanContinue;
            if (newGameButton != null) newGameButton.interactable = mainMenuIdle && summary != null;
            if (settingsButton != null) settingsButton.interactable = mainMenuIdle;
            if (saveFilesButton != null) saveFilesButton.interactable = idle && IsSettingsOpen && economy != null && saveManager != null;
            if (settingsCloseButton != null) settingsCloseButton.interactable = idle && IsSettingsOpen;
            if (confirmButton != null) confirmButton.interactable = !IsBusy;
            if (cancelButton != null) cancelButton.interactable = !IsBusy;
            SetSlotOpacity(primaryPlayFace);
            SetSlotOpacity(secondaryPlayFace);
            if (loadingIndicator != null && loadingIndicator.activeSelf != IsBusy) loadingIndicator.SetActive(IsBusy);
        }

        private static void SetSlotOpacity(Image face)
        {
            if (face == null) return;
            var slot = face.transform.parent;
            var group = slot.GetComponent<CanvasGroup>();
            var button = slot.GetComponentInChildren<Button>();
            if (group != null && button != null) group.alpha = button.interactable ? 1f : .72f;
        }

        private void OpenSettings()
        {
            if (IsBusy || IsConfirmationOpen || IsSettingsOpen || saveManager?.IsOpen == true) return;
            SetSettingsOpen(true);
            ApplyInteractivity();
        }

        private void CloseSettings()
        {
            if (IsBusy || !IsSettingsOpen) return;
            SetSettingsOpen(false);
            ApplyInteractivity();
        }

        private void OpenSaveFiles()
        {
            if (IsBusy || IsConfirmationOpen || !IsSettingsOpen || economy == null || saveManager == null || saveManager.IsOpen) return;
            SetSettingsOpen(false);
            saveManager.OpenFromMainMenu(economy.CreateRuntimeConfig(), Refresh);
            ApplyInteractivity();
        }

        private void UpdateMessage()
        {
            if (IsBusy) { ShowMessage(null, false); return; }
            if (actionMessage != null) { ShowMessage(actionMessage, true); return; }
            if (sessionMessage != null) { ShowMessage(sessionMessage, true); return; }
            ShowMessage(summary?.Notice, true);
        }

        private void ShowMessage(string text, bool visible)
        {
            var show = visible && !string.IsNullOrEmpty(text);
            if (messageRow != null) messageRow.SetActive(show);
            if (messageText != null) messageText.text = show ? text : string.Empty;
        }

        private void ShowContinue(string detail)
        {
            if (continueDetail != null) continueDetail.text = detail;

            if (primaryPlayFace == null || secondaryPlayFace == null || continueButton == null || newGameButton == null)
                return;

            var canContinue = summary?.CanContinue == true;
            var primary = canContinue ? continueButton : newGameButton;
            if (primary.transform.parent == primaryPlayFace.transform.parent) return;

            var secondary = canContinue ? newGameButton : continueButton;
            PlacePlayButton(primary, primaryPlayFace);
            PlacePlayButton(secondary, secondaryPlayFace);
        }

        private static void PlacePlayButton(Button button, Image face)
        {
            button.transform.SetParent(face.transform.parent, false);
            face.canvasRenderer.SetColor(Color.white);
            button.targetGraphic = face;
        }

        private void SetSettingsOpen(bool open)
        {
            if (settingsOverlay != null) settingsOverlay.SetActive(open);
        }

        private void SetConfirmationOpen(bool open)
        {
            if (confirmationDialog != null) confirmationDialog.SetActive(open);
        }

        private static string DescribeSave(MainMenuSaveSummary save)
        {
            var saved = save.ContinueSlot.LastSavedUtc.ToLocalTime().ToString("d MMM, HH:mm", CultureInfo.InvariantCulture);
            return WaveLabel(save.ContinueSlot.CurrentWave, save.TotalWaves) + "  ·  saved " + saved;
        }

        private static string WaveLabel(int wave, int totalWaves) =>
            wave > totalWaves ? "All " + totalWaves + " waves" : "Wave " + wave;
    }
}
