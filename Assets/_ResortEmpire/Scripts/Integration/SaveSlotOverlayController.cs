using UnityEngine.InputSystem;
using System;
using System.IO;
using ResortEmpire.Gameplay.Progression;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>Isolated uGUI overlay for selecting, creating, loading and deleting local save slots.</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-1100)]
    public sealed class SaveSlotOverlayController : MonoBehaviour
    {
        [SerializeField] private Sprite panelSprite;
        [SerializeField] private Sprite buttonSprite;
        [SerializeField] private TMP_FontAsset textFont;

        private GameObject overlay;
        private GameObject backdrop;
        private GameObject previousSelection;
        private bool isOpen;
        private TextMeshProUGUI heading;
        private TextMeshProUGUI message;
        private GameObject confirmButton;
        private GameObject cancelConfirmationButton;
        private readonly TextMeshProUGUI[] slotLabels = new TextMeshProUGUI[SaveSlotStorage.SlotCount];
        private readonly Image[] slotFaces = new Image[SaveSlotStorage.SlotCount];
        private readonly TextMeshProUGUI[] slotStates = new TextMeshProUGUI[SaveSlotStorage.SlotCount];
        private readonly TextMeshProUGUI[] slotMetrics = new TextMeshProUGUI[SaveSlotStorage.SlotCount];
        private readonly TextMeshProUGUI[] slotValues = new TextMeshProUGUI[SaveSlotStorage.SlotCount];
        private readonly TextMeshProUGUI[] slotDates = new TextMeshProUGUI[SaveSlotStorage.SlotCount];
        private readonly GameObject[] slotCoinIcons = new GameObject[SaveSlotStorage.SlotCount];
        private readonly GameObject[] slotValueIcons = new GameObject[SaveSlotStorage.SlotCount];
        private Transform confirmationCard;
        private TextMeshProUGUI confirmationTitle, confirmationMessage, confirmCaption;
        private GameObject confirmationShade;
        private RectTransform backAction;
        private Vector2 mainBackPosition, mainLoadPosition;
        private ResortGameplayBootstrap bootstrap;
        private ProgressionConfig configuration;
        private Action onClosed;
        private Func<bool> canLoadFromPause;
        private bool pauseLoad;
        private bool hasSafeAreaParent;
        private Button newGameAction, loadAction, deleteAction, restoreCloudAction;
        private bool cloudRestorePending;
        private FirebaseTrackingService.CloudRecoveryTicket cloudTicket;
        private int selectedSlot = 1;
        private PendingAction pendingAction;

        private enum PendingAction { None, Overwrite, Delete, Load, RestoreCloud }
        public bool IsOpen => isOpen;

        public void Configure(Sprite panel, Sprite button, TMP_FontAsset font)
        {
            panelSprite = panel;
            buttonSprite = button;
            textFont = font;
        }

        private void Awake()
        {
            PrepareOverlay();
            BindOverlay();
            Close();
        }

        /// <summary>Editor-only prefab authoring hook. Runtime callers should use Open and Close.</summary>
        public void BuildPrefabContents()
        {
            PrepareOverlay();
            overlay.SetActive(false);
            backdrop.SetActive(false);
        }

        private void Update()
        {
            if (!isOpen) return;
            if (pauseLoad && !canLoadFromPause()) { Close(); return; }
            if ((Keyboard.current?.escapeKey.wasPressedThisFrame == true) || (Keyboard.current?.f5Key.wasPressedThisFrame == true))
            {
                if (pendingAction != PendingAction.None) CancelPendingAction();
                else Close();
            }
            FitPanel();
        }

        private void OnDisable() => Close();

        public void OpenFromMainMenu(ProgressionConfig config, Action closed)
        {
            if (isOpen || cloudRestorePending || GameSessionNavigator.IsTransitioning) return;
            configuration = config;
            pauseLoad = false;
            onClosed = closed;
            Open("Choose a slot to manage.");
        }

        public void OpenFromPause(ResortGameplayBootstrap game, Func<bool> allowed)
        {
            if (isOpen || GameSessionNavigator.IsTransitioning || game == null || !allowed()) return;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (game.IsDebugSession) return;
#endif
            bootstrap = game;
            configuration = game.ProgressionConfiguration;
            canLoadFromPause = allowed;
            pauseLoad = true;
            Open("Choose a saved game to load.");
        }

        public string SaveActiveSlot(ResortGameplayBootstrap game)
        {
            var root = ResortSaveLocation.Root;
            var slot = SaveSlotStorage.GetActiveSlot(root);
            if (game == null || !game.IsUsingLocalSaveSlot(root, slot))
                return "Save failed. The running game does not match the active slot.";
            var result = game.TrySaveProgress();
            if (isOpen) Refresh();
            return result.Succeeded ? "Saved Slot " + slot + "." : "Save failed. " + result.Message;
        }

        /// <summary>Refreshes visible slot metadata after a save or an external slot operation.</summary>
        public void RefreshSlots()
        {
            if (overlay != null)
                Refresh();
        }

        public void Close()
        {
            cloudTicket = null;
            pendingAction = PendingAction.None;
            var wasOpen = isOpen;
            isOpen = false;
            RefreshConfirmationButtons();
            if (overlay != null) overlay.SetActive(false);
            if (backdrop != null) backdrop.SetActive(false);
            if (!wasOpen) return;
            DebugModalState.SetSaveSlotsOpen(false);
            var events = EventSystem.current;
            if (events != null)
                events.SetSelectedGameObject(previousSelection != null && previousSelection.activeInHierarchy
                    ? previousSelection : null);
            previousSelection = null;
            var closed = onClosed;
            onClosed = null;
            if (!GameSessionNavigator.IsTransitioning) closed?.Invoke();
        }

        private void Open(string title)
        {
            if (overlay == null || !isActiveAndEnabled || configuration == null) return;
            if (!isOpen)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                FindAnyObjectByType<DebugModePanel>()?.Close();
#endif
                var events = EventSystem.current;
                previousSelection = events != null ? events.currentSelectedGameObject : null;
                isOpen = true;
                selectedSlot = SaveSlotStorage.GetActiveSlot(ResortSaveLocation.Root);
                DebugModalState.SetSaveSlotsOpen(true);
                backdrop.SetActive(true);
                overlay.SetActive(true);
                if (events != null)
                    events.SetSelectedGameObject(overlay.transform.Find("Slot" + selectedSlot).gameObject);
            }
            heading.text = "SAVE MANAGER";
            message.text = title;
            pendingAction = PendingAction.None;
            Refresh();
            FitPanel();
            Canvas.ForceUpdateCanvases();
        }

        private void PrepareOverlay()
        {
            var canvas = GetComponent<Canvas>();
            if (canvas == null) canvas = gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = short.MaxValue;
            if (!TryGetComponent<GraphicRaycaster>(out _)) gameObject.AddComponent<GraphicRaycaster>();
            hasSafeAreaParent = GetComponentInParent<ScreenSafeAreaFitter>() != null;

            var existingPanel = transform.Find("SaveSlotsPanel");
            if (existingPanel == null) BuildOverlay();
            else overlay = existingPanel.gameObject;

            var existingBackdrop = transform.Find("SaveSlotsBackdrop");
            backdrop = existingBackdrop == null
                ? CreateElement("SaveSlotsBackdrop", transform, Vector2.zero, Vector2.one, Vector2.one * 0.5f, Vector2.zero)
                : existingBackdrop.gameObject;
            if (!backdrop.TryGetComponent<Image>(out var blocker)) blocker = backdrop.AddComponent<Image>();
            if (existingBackdrop == null) blocker.color = Color.clear;
            blocker.raycastTarget = true;
            blocker.canvasRenderer.cullTransparentMesh = false;
            backdrop.transform.SetAsFirstSibling();
        }

        private void FitPanel()
        {
            var area = ((RectTransform)transform).rect.size;
            var panel = (RectTransform)overlay.transform;
            if (!hasSafeAreaParent && Screen.width > 0 && Screen.height > 0)
            {
                var safe = Screen.safeArea;
                var screen = new Vector2(Screen.width, Screen.height);
                panel.anchoredPosition = Vector2.Scale(area, safe.center / screen - Vector2.one * .5f);
                area = Vector2.Scale(area, safe.size / screen);
            }
            var scale = Mathf.Min(1f, (area.x - 20f) / panel.rect.width, (area.y - 20f) / panel.rect.height);
            if (scale > 0) panel.localScale = Vector3.one * scale;
        }

        private void BindOverlay()
        {
            heading = overlay.transform.Find("Title").GetComponent<TextMeshProUGUI>();
            message = overlay.transform.Find("Message").GetComponent<TextMeshProUGUI>();
            for (var index = 0; index < slotLabels.Length; index++)
            {
                var slot = index + 1;
                var button = BindButton("Slot" + slot, () => SelectSlot(slot));
                var labels = button.GetComponentsInChildren<TextMeshProUGUI>(true);
                var face = button.transform.Find("Face");
                if (face != null)
                {
                    slotFaces[index] = face.GetComponent<Image>();
                    slotLabels[index] = face.Find("SlotTitle").GetComponent<TextMeshProUGUI>();
                    slotStates[index] = face.Find("State").GetComponent<TextMeshProUGUI>();
                    slotMetrics[index] = face.Find("WaveAndCoins").GetComponent<TextMeshProUGUI>();
                    slotValues[index] = face.Find("Value").GetComponent<TextMeshProUGUI>();
                    slotDates[index] = face.Find("SavedAt").GetComponent<TextMeshProUGUI>();
                    slotCoinIcons[index] = face.Find("CoinsIcon").gameObject;
                    slotValueIcons[index] = face.Find("ValueIcon").gameObject;
                }
                else
                {
                    slotLabels[index] = labels[labels.Length - 1];
                    for (var label = 0; label < labels.Length - 1; label++)
                        labels[label].gameObject.SetActive(false);
                }
            }

            BindButton("CloseX", Close);
            newGameAction = BindButton("NewGame", CreateNewGame);
            loadAction = BindButton("Load", LoadSelected);
            overlay.transform.Find("SaveActive").gameObject.SetActive(false);
            deleteAction = BindButton("Delete", RequestDelete);
            backAction = (RectTransform)BindButton("Back", Close).transform;
            restoreCloudAction = BindButton("RestoreCloud", RequestCloudRestore);
            mainBackPosition = backAction.anchoredPosition;
            mainLoadPosition = ((RectTransform)loadAction.transform).anchoredPosition;
            confirmButton = BindButton("Confirm", ConfirmPendingAction).gameObject;
            cancelConfirmationButton = BindButton("Cancel", CancelPendingAction).gameObject;
            confirmationCard = overlay.transform.Find("ConfirmationCard");
            if (confirmationCard != null)
            {
                confirmationShade = overlay.transform.Find("ConfirmationShade").gameObject;
                confirmationTitle = confirmationCard.Find("DialogTitle").GetComponent<TextMeshProUGUI>();
                confirmationMessage = confirmationCard.Find("DialogMessage").GetComponent<TextMeshProUGUI>();
                confirmCaption = confirmButton.GetComponentInChildren<TextMeshProUGUI>(true);
            }
        }

        private Button BindButton(string name, UnityAction action)
        {
            var button = overlay.transform.Find(name).GetComponent<Button>();
            // Automatic navigation can select buttons on a canvas behind this modal.
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(action);
            return button;
        }

        private void BuildOverlay()
        {
            overlay = CreateElement("SaveSlotsPanel", transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(960f, 700f));
            var image = overlay.AddComponent<UnityEngine.UI.Image>();
            image.sprite = panelSprite;
            image.type = panelSprite == null ? UnityEngine.UI.Image.Type.Simple : UnityEngine.UI.Image.Type.Sliced;
            image.color = new Color(0.12f, 0.24f, 0.25f, 0.98f);

            heading = CreateText("Title", overlay.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(860f, 54f), new Vector2(0f, -46f), 30, FontStyles.Bold);
            heading.text = "SAVE MANAGER";
            CreateButton("CloseX", overlay.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f), new Vector2(52f, 52f), new Vector2(-42f, -42f));
            for (var index = 0; index < SaveSlotStorage.SlotCount; index++)
            {
                var slot = index + 1;
                var button = CreateButton("Slot" + slot, overlay.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(840f, 112f), new Vector2(0f, -140f - index * 126));
                slotLabels[index] = CreateText("Label", button.transform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), new Vector2(-28f, 0f), Vector2.zero, 20, FontStyles.Normal);
                slotLabels[index].alignment = TextAlignmentOptions.Left;
            }

            var center = Vector2.one * .5f;
            var actionSize = new Vector2(166f, 58f);
            CreateButton("Back", overlay.transform, center, center, center, actionSize, new Vector2(-352f, -244f));
            CreateButton("Delete", overlay.transform, center, center, center, actionSize, new Vector2(-176f, -244f));
            CreateButton("Load", overlay.transform, center, center, center, actionSize, new Vector2(0f, -244f));
            CreateButton("NewGame", overlay.transform, center, center, center, actionSize, new Vector2(176f, -244f));
            var restore = CreateButton("RestoreCloud", overlay.transform, center, center, center, actionSize, new Vector2(352f, -244f));
            restore.GetComponentInChildren<TextMeshProUGUI>().text = "Restore Cloud";
            CreateButton("SaveActive", overlay.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0.5f), new Vector2(190f, 58f), new Vector2(-350f, 106f));
            confirmButton = CreateButton("Confirm", overlay.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(160f, 50f), new Vector2(-90f, 182f)).gameObject;
            cancelConfirmationButton = CreateButton("Cancel", overlay.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(160f, 50f), new Vector2(90f, 182f)).gameObject;
            message = CreateText("Message", overlay.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(820f, 58f), new Vector2(0f, 242f), 17, FontStyles.Normal);
            message.alignment = TextAlignmentOptions.Center;
            RefreshConfirmationButtons();
        }

        private void SelectSlot(int slot)
        {
            if (!CanAct() || pendingAction != PendingAction.None) return;
            selectedSlot = slot;
            pendingAction = PendingAction.None;
            message.text = "Selected Slot " + slot + ".";
            Refresh();
        }

        private void CreateNewGame()
        {
            if (!CanAct() || pauseLoad || pendingAction != PendingAction.None) return;
            var metadata = GetMetadata(selectedSlot);
            if (metadata.Status != SaveSlotStatus.Empty)
            {
                pendingAction = PendingAction.Overwrite;
                message.text = "Overwrite Slot " + selectedSlot + "? This cannot be undone.";
                RefreshConfirmationButtons();
                return;
            }
            ActivateNewSlot();
        }

        private void LoadSelected()
        {
            if (!CanAct() || pendingAction != PendingAction.None) return;
            var metadata = GetMetadata(selectedSlot);
            if (metadata.Status != SaveSlotStatus.Occupied)
            {
                message.text = metadata.Status == SaveSlotStatus.Corrupted ? "This slot is corrupted and cannot be loaded." : "Choose a saved game to load.";
                return;
            }
            if (pauseLoad && (bootstrap.CurrentPhase == GamePhase.WAVE_INCOMING
                || bootstrap.CurrentPhase == GamePhase.WAVE_RESOLVING))
            {
                message.text = "This wave has not reached a safe checkpoint. Go back and resume before loading.";
                return;
            }
            if (pauseLoad && bootstrap.HasUnsavedProgressForCloudRestore())
            {
                pendingAction = PendingAction.Load;
                message.text = "You have unsaved progress. Save it before loading Slot " + selectedSlot + "?";
                RefreshConfirmationButtons();
                return;
            }
            EnterSelectedSlot();
        }

        private void EnterSelectedSlot()
        {
            if (GetMetadata(selectedSlot).Status != SaveSlotStatus.Occupied)
            {
                message.text = "This save is unavailable or invalid.";
                Refresh();
                return;
            }
            try
            {
                if (GameSessionNavigator.TryContinue(ResortSaveLocation.Root, selectedSlot)) Close();
                else message.text = "Could not open this save. Please try again.";
            }
            catch (Exception exception) when (IsFileOperationError(exception))
            {
                message.text = "Could not load this save. " + exception.Message;
            }
        }

        private void RequestDelete()
        {
            if (!CanAct() || pauseLoad || pendingAction != PendingAction.None) return;
            var metadata = GetMetadata(selectedSlot);
            if (metadata.Status == SaveSlotStatus.Empty) { message.text = "That slot is already empty."; return; }
            if (metadata.IsActive) { message.text = "Load another slot before deleting the active save."; return; }
            pendingAction = PendingAction.Delete;
            message.text = "Are you sure you want to delete this save?";
            RefreshConfirmationButtons();
        }

        private async void RequestCloudRestore()
        {
            if (!CanAct() || pauseLoad || pendingAction != PendingAction.None) return;
            var tracker = FindAnyObjectByType<FirebaseTrackingService>();
            if (tracker == null)
            {
                message.text = "Cloud saves are unavailable. You can load the local save.";
                return;
            }

            var slot = selectedSlot;
            cloudRestorePending = true;
            message.text = "Checking cloud save for Slot " + slot + "…";
            RefreshConfirmationButtons();
            FirebaseTrackingService.CloudRecoveryTicket ticket = null;
            try
            {
                ticket = await tracker.PrepareCloudRecoveryAsync(slot, configuration,
                    () => this != null && isOpen && !pauseLoad && selectedSlot == slot);
            }
            catch (Exception exception) { Debug.LogWarning("[Cloud Save] " + exception.Message, this); }
            finally { cloudRestorePending = false; }

            if (this == null || !isOpen) return;
            cloudTicket = ticket;
            if (ticket == null)
            {
                message.text = tracker.LastCloudError ?? "Cloud recovery is unavailable. You can load the local save.";
                Refresh();
                return;
            }

            pendingAction = PendingAction.RestoreCloud;
            message.text = ticket.NeedsPublication
                ? "The cloud save was deleted. Publish this local copy of Slot " + slot + " to the cloud?"
                : ticket.IsIdentical ? "The saves match. Sync Slot " + slot + " without replacing it?"
                : "Restore Slot " + slot + " from the cloud? Your local save will be backed up first.";
            RefreshConfirmationButtons();
        }

        private async void RestoreCloudSlot()
        {
            var tracker = FindAnyObjectByType<FirebaseTrackingService>();
            var ticket = cloudTicket;
            cloudTicket = null;
            if (tracker == null || ticket == null) { message.text = "Review the cloud save again."; Refresh(); return; }
            var slot = ticket.Slot;
            cloudRestorePending = true;
            message.text = "Checking cloud save for Slot " + slot + "…";
            RefreshConfirmationButtons();
            var restored = false;
            try
            {
                restored = await tracker.ApplyPreparedCloudRecoveryAsync(ticket, configuration,
                    () => this != null && isOpen && !pauseLoad && selectedSlot == slot);
            }
            catch (Exception exception) { Debug.LogWarning("[Cloud Save] " + exception.Message, this); }
            finally { cloudRestorePending = false; }
            if (this == null || !isOpen) return;
            message.text = restored
                ? ticket.NeedsPublication ? "Slot " + slot + " queued for cloud upload."
                    : ticket.IsIdentical ? "Matching Slot " + slot + " synchronized." : "Slot " + slot + " restored from the cloud."
                : (tracker.LastCloudError ?? "Cloud recovery failed.") + " You can load the local save.";
            Refresh();
        }

        private static bool HasCloudConflict(FirebaseTrackingService tracker, int slot) =>
            tracker != null && tracker.TryGetCloudConflict(slot, out _, out _);

        private void ConfirmPendingAction()
        {
            if (!CanAct()) return;
            var action = pendingAction;
            pendingAction = PendingAction.None;
            if (action == PendingAction.RestoreCloud)
            {
                RestoreCloudSlot();
                return;
            }
            if (action == PendingAction.Overwrite) ActivateNewSlot();
            if (action == PendingAction.Load)
            {
                var root = ResortSaveLocation.Root;
                if (!bootstrap.IsUsingLocalSaveSlot(root, SaveSlotStorage.GetActiveSlot(root)))
                    message.text = "The running game does not match the active slot.";
                else
                {
                    var saved = bootstrap.TrySaveProgress();
                    if (saved.Succeeded) EnterSelectedSlot();
                    else message.text = "Could not save your current progress. " + saved.Message;
                }
            }
            if (action == PendingAction.Delete)
            {
                try
                {
                    message.text = SaveSlotStorage.TryDeleteInactiveSlot(ResortSaveLocation.Root, selectedSlot)
                        ? "Slot " + selectedSlot + " deleted." : "Load another slot before deleting the active save.";
                }
                catch (Exception exception) when (IsFileOperationError(exception))
                {
                    message.text = "Could not delete the save. " + exception.Message;
                }
            }
            Refresh();
        }

        private void CancelPendingAction()
        {
            cloudTicket = null;
            pendingAction = PendingAction.None;
            message.text = "Cancelled.";
            RefreshConfirmationButtons();
        }

        private void ActivateNewSlot()
        {
            if (!CanAct() || pauseLoad) return;
            try
            {
                if (GameSessionNavigator.TryStartNewGame(ResortSaveLocation.Root, selectedSlot, configuration, out var error))
                    Close();
                else message.text = error;
            }
            catch (Exception exception) when (IsFileOperationError(exception))
            {
                message.text = exception.Message;
            }
        }

        private SaveSlotMetadata GetMetadata(int slot)
        {
            try { return SaveSlotStorage.GetMetadata(ResortSaveLocation.Root, slot, configuration); }
            catch (Exception exception) when (IsFileOperationError(exception))
            {
                return new SaveSlotMetadata(slot, SaveSlotStatus.Corrupted, 0, default,
                    slot == SaveSlotStorage.GetActiveSlot(ResortSaveLocation.Root));
            }
        }

        private bool CanAct() => isOpen && !cloudRestorePending && !GameSessionNavigator.IsTransitioning && (!pauseLoad || canLoadFromPause());
        private static bool IsFileOperationError(Exception exception) => exception is IOException
            || exception is UnauthorizedAccessException || exception is ArgumentException || exception is InvalidOperationException;

        private void Refresh()
        {
            if (!isOpen) return;
            var tracker = pauseLoad ? null : FindAnyObjectByType<FirebaseTrackingService>();
            for (var index = 0; index < slotLabels.Length; index++)
            {
                var metadata = GetMetadata(index + 1);
                var status = metadata.Status == SaveSlotStatus.Empty ? "Empty Slot" : metadata.Status == SaveSlotStatus.Corrupted ? "Corrupted Save" : "Saved Game";
                if (HasCloudConflict(tracker, index + 1)) status += "  ·  Cloud conflict";
                if (slotFaces[index] != null)
                {
                    RefreshSlotCard(index, metadata, status);
                    continue;
                }
                var saved = metadata.Status == SaveSlotStatus.Occupied
                    ? $"\nWave {metadata.CurrentWave}   ·   {metadata.Coins} Coins   ·   Resort Value {metadata.ResortValue}\n"
                        + metadata.LastSavedUtc.ToLocalTime().ToString("g") : string.Empty;
                slotLabels[index].text = $"Slot {metadata.SlotNumber}"
                    + (metadata.IsActive ? "  ·  ACTIVE" : "") + (selectedSlot == index + 1 ? "  ·  SELECTED" : "")
                    + "  ·  " + status + saved;
            }
            newGameAction.gameObject.SetActive(!pauseLoad);
            deleteAction.gameObject.SetActive(!pauseLoad);
            restoreCloudAction.gameObject.SetActive(!pauseLoad);
            var loadRect = (RectTransform)loadAction.transform;
            var pauseOffset = (backAction.rect.width + loadRect.rect.width) * .25f + 12f;
            backAction.anchoredPosition = pauseLoad ? new Vector2(-pauseOffset, mainBackPosition.y) : mainBackPosition;
            loadRect.anchoredPosition = pauseLoad ? new Vector2(pauseOffset, mainLoadPosition.y) : mainLoadPosition;
            RefreshConfirmationButtons();
        }

        public static readonly Color UnselectedSlotColor = new Color32(226, 238, 248, 255);
        private static readonly Color SelectedSlotColor = new Color32(175, 220, 252, 255);
        private static readonly Color SlotInk = new Color32(20, 45, 70, 255);

        private void RefreshSlotCard(int index, SaveSlotMetadata metadata, string status)
        {
            var selected = selectedSlot == index + 1;
            var occupied = metadata.Status == SaveSlotStatus.Occupied;
            slotFaces[index].color = selected ? SelectedSlotColor : UnselectedSlotColor;
            slotLabels[index].text = occupied ? $"SLOT {metadata.SlotNumber}  ·  WAVE {metadata.CurrentWave}" : $"SLOT {metadata.SlotNumber}";
            slotStates[index].text = (metadata.IsActive ? "ACTIVE  ·  " : "")
                + (selected ? "SELECTED  ·  " : "") + status;
            slotStates[index].color = metadata.Status == SaveSlotStatus.Corrupted
                ? new Color32(159, 46, 28, 255) : SlotInk;
            slotMetrics[index].text = occupied ? $"Coins\n{metadata.Coins:N0}" : "";
            slotValues[index].text = occupied ? $"Resort Value\n{metadata.ResortValue:N0}" : "";
            slotDates[index].text = occupied ? metadata.LastSavedUtc.ToLocalTime().ToString("d MMM yyyy") + "\n" + metadata.LastSavedUtc.ToLocalTime().ToString("t") : "";
            slotCoinIcons[index].SetActive(occupied);
            slotValueIcons[index].SetActive(occupied);
        }

        private void RefreshConfirmationButtons()
        {
            var visible = pendingAction != PendingAction.None;
            if (confirmButton != null) confirmButton.SetActive(visible);
            if (cancelConfirmationButton != null) cancelConfirmationButton.SetActive(visible);
            if (confirmationCard != null)
            {
                confirmationCard.gameObject.SetActive(visible);
                confirmationShade.SetActive(visible);
                message.gameObject.SetActive(!visible);
                if (visible)
                {
                    confirmationMessage.text = message.text;
                    confirmationTitle.text = pendingAction == PendingAction.RestoreCloud
                        ? cloudTicket?.NeedsPublication == true ? "PUBLISH LOCAL SAVE?" : "SYNC CLOUD SAVE?"
                        : pendingAction == PendingAction.Load ? "UNSAVED PROGRESS"
                        : pendingAction == PendingAction.Delete ? "DELETE SAVE?" : "NEW GAME";
                    confirmCaption.text = pendingAction == PendingAction.RestoreCloud
                        ? cloudTicket?.NeedsPublication == true ? "PUBLISH" : cloudTicket?.IsIdentical == true ? "SYNC" : "RESTORE"
                        : pendingAction == PendingAction.Load ? "SAVE & LOAD"
                        : pendingAction == PendingAction.Delete ? "DELETE" : "START NEW";
                }
            }
            if (!isOpen) return;
            var selected = GetMetadata(selectedSlot);
            var idle = !visible && !cloudRestorePending;
            newGameAction.interactable = idle;
            deleteAction.interactable = idle && !selected.IsActive && selected.Status != SaveSlotStatus.Empty;
            loadAction.interactable = idle && selected.Status == SaveSlotStatus.Occupied;
            restoreCloudAction.interactable = idle;
            for (var slot = 1; slot <= slotLabels.Length; slot++)
                overlay.transform.Find("Slot" + slot).GetComponent<Button>().interactable = idle;
        }

        private UnityEngine.UI.Button CreateButton(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 size, Vector2 position)
        {
            var element = CreateElement(name, parent, anchorMin, anchorMax, pivot, size, position);
            var image = element.AddComponent<UnityEngine.UI.Image>();
            image.sprite = buttonSprite;
            image.type = buttonSprite == null ? UnityEngine.UI.Image.Type.Simple : UnityEngine.UI.Image.Type.Sliced;
            image.color = new Color(0.18f, 0.56f, 0.49f, 1f);
            var button = element.AddComponent<UnityEngine.UI.Button>();
            var label = CreateText("Label", element.transform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, 18, FontStyles.Bold);
            label.text = name == "NewGame" ? "New Game" : name == "SaveActive" ? "Save Active" : name == "CloseX" ? "X" : name;
            label.alignment = TextAlignmentOptions.Center;
            return button;
        }

        private TextMeshProUGUI CreateText(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 size, Vector2 position, float fontSize, FontStyles style)
        {
            var element = CreateElement(name, parent, anchorMin, anchorMax, pivot, size, position);
            var text = element.AddComponent<TextMeshProUGUI>();
            text.font = textFont == null ? TMP_Settings.defaultFontAsset : textFont;
            text.fontSize = fontSize;
            text.fontStyle = style;
            text.color = Color.white;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.raycastTarget = false;
            return text;
        }

        private static GameObject CreateElement(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 size, Vector2 position = default)
        {
            var element = new GameObject(name, typeof(RectTransform));
            var rect = element.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
            return element;
        }
    }
}
