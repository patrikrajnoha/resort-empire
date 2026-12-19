using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    [DisallowMultipleComponent]
    public sealed class BuildingInfoPanelPresenter : MonoBehaviour
    {
        private const float UpgradeCooldown = 2.2f;
        private const float CelebrationDuration = .65f;
        private static readonly Color GainColor = new Color32(40, 107, 77, 255);
        private static readonly Color EnabledLabel = new Color32(80, 46, 26, 255);
        private static readonly Color DisabledLabel = new Color32(117, 91, 62, 255);
        private static readonly Color MissingCoinsLabel = new Color32(151, 70, 47, 255);

        [SerializeField] private ResortGameplayBootstrap gameplay;
        [SerializeField] private ResortIslandPresenter island;
        [SerializeField] private ResortUiStateCoordinator navigation;
        [SerializeField] private ResponsiveEdgePanel motionSettings;
        [SerializeField] private BuildingInfoPanelPlacement placement;
        [SerializeField] private TextMeshProUGUI buildingName;
        [SerializeField] private TextMeshProUGUI levelText;
        [SerializeField] private GameObject nextLevelGroup;
        [SerializeField] private TextMeshProUGUI nextLevelText;
        [SerializeField] private TextMeshProUGUI workersText;
        [SerializeField] private TextMeshProUGUI capacityText;
        [SerializeField] private GameObject capacityArrow;
        [SerializeField] private TextMeshProUGUI nextCapacityText;
        [SerializeField] private TextMeshProUGUI capacityGainText;
        [SerializeField] private TextMeshProUGUI previewMessage;
        [SerializeField] private TextMeshProUGUI upgradeCostText;
        [SerializeField] private TextMeshProUGUI messageText;
        [SerializeField] private TextMeshProUGUI upgradeButtonLabel;
        [SerializeField] private Image preview;
        [SerializeField] private Image coinIcon;
        [SerializeField] private GameObject previewShadow;
        [SerializeField] private Image crest;
        [SerializeField] private GameObject capacityGainBadge;
        [SerializeField] private GameObject upgradePrice;
        [SerializeField] private Image celebration;
        [SerializeField] private BuildingUpgradeButton upgradeButton;
        [SerializeField] private Button workerButton;
        [SerializeField] private Button closeButton;

        private BuildingId? selectedBuilding;
        private int displayedLevel;
        private int? displayedCost;
        private bool upgradePending;
        private float unlockAt;
        private float feedbackUntil;
        private float celebratedAt = float.NegativeInfinity;
        private string feedback;
        private Vector2 upgradeLabelPosition;

        internal BuildingId? SelectedBuilding => selectedBuilding;
        internal bool IsInspectingLiveWave { get; private set; }
        internal RectTransform UpgradeTarget => upgradeButton.IsActive() && upgradeButton.IsInteractable()
            ? (RectTransform)upgradeButton.transform : null;
        internal bool CanOpen => gameplay != null && !gameplay.IsAwaitingWaveResume
            && AllowsUpgrades(gameplay.CurrentPhase);
        private bool CanInspectLiveWave => gameplay != null && !gameplay.IsAwaitingWaveResume
            && IsLiveWave(gameplay.CurrentPhase);
        public event Action UpgradeSucceeded;
        public event Action<BuildingId> Opened;
        public event Action Closed;

        internal static bool AllowsUpgrades(GamePhase phase) =>
            phase == GamePhase.AWAITING_WAVE || phase == GamePhase.UPGRADE;

        internal static bool IsLiveWave(GamePhase phase) =>
            phase == GamePhase.WAVE_INCOMING || phase == GamePhase.WAVE_ACTIVE;

        private void Awake() => upgradeLabelPosition = upgradeButtonLabel.rectTransform.anchoredPosition;

        private void OnEnable()
        {
            if (!selectedBuilding.HasValue || gameplay == null)
            {
                gameObject.SetActive(false);
                return;
            }

            closeButton.onClick.AddListener(Close);
            workerButton.onClick.AddListener(MoveWorker);
            upgradeButton.onClick.AddListener(Upgrade);
            gameplay.ResourcesChanged += HandleResourcesChanged;
            gameplay.BuildingsChanged += HandleBuildingsChanged;
            gameplay.StateChanged += HandleStateChanged;
            gameplay.WorkerAssignmentChanged += HandleWorkerAssignmentChanged;
            Refresh();
        }

        private void OnDisable()
        {
            closeButton.onClick.RemoveListener(Close);
            workerButton.onClick.RemoveListener(MoveWorker);
            upgradeButton.onClick.RemoveListener(Upgrade);
            if (gameplay != null)
            {
                gameplay.ResourcesChanged -= HandleResourcesChanged;
                gameplay.BuildingsChanged -= HandleBuildingsChanged;
                gameplay.StateChanged -= HandleStateChanged;
                gameplay.WorkerAssignmentChanged -= HandleWorkerAssignmentChanged;
            }
            selectedBuilding = null;
            IsInspectingLiveWave = false;
            ResetFeedback();
            Closed?.Invoke();
        }

        public void Open(BuildingId building) => Open(building, inspectLiveWave: false);

        internal void OpenForWaveInspection(BuildingId building) => Open(building, inspectLiveWave: true);

        private void Open(BuildingId building, bool inspectLiveWave)
        {
            var canInspect = inspectLiveWave && CanInspectLiveWave;
            if ((!CanOpen && !canInspect) || FindBuilding(building)?.IsOwned != true || selectedBuilding == building)
                return;

            var switching = gameObject.activeInHierarchy;
            IsInspectingLiveWave = canInspect;
            selectedBuilding = building;
            ResetFeedback();
            if (switching) Refresh();
            else gameObject.SetActive(true);

            placement.Follow(building, switching, motionSettings != null && motionSettings.ReducedMotion);
            if (isActiveAndEnabled && !IsInspectingLiveWave) Opened?.Invoke(building);
        }

        public void Close()
        {
            selectedBuilding = null;
            gameObject.SetActive(false);
        }

        internal void CancelUpgradePress() => upgradeButton.CancelPress();

        private void ResetFeedback()
        {
            feedback = null;
            displayedLevel = 0;
            displayedCost = null;
            unlockAt = 0f;
            feedbackUntil = 0f;
            celebratedAt = float.NegativeInfinity;
            celebration.gameObject.SetActive(false);
            CancelUpgradePress();
        }

        private void HandleResourcesChanged(ResourceSnapshot _) => Refresh();
        private void HandleBuildingsChanged(IReadOnlyList<BuildingStateSnapshot> _) => Refresh();
        private void HandleWorkerAssignmentChanged(WorkerAssignmentChange _) => Refresh();

        private void HandleStateChanged(GamePhase _, GamePhase next)
        {
            if (IsInspectingLiveWave && !IsLiveWave(next)) Close();
            else Refresh();
        }

        private void Update()
        {
            var now = Time.unscaledTime;
            var unlock = unlockAt > 0f && now >= unlockAt;
            var clearFeedback = feedbackUntil > 0f && now >= feedbackUntil;
            if (unlock) unlockAt = 0f;
            if (clearFeedback)
            {
                feedback = null;
                feedbackUntil = 0f;
            }
            if (unlock || clearFeedback) Refresh();

            if (!celebration.gameObject.activeSelf) return;
            var progress = Mathf.Clamp01((now - celebratedAt) / CelebrationDuration);
            celebration.rectTransform.localScale = Vector3.one * Mathf.Lerp(.65f, 1.45f, progress);
            celebration.color = new Color(1f, 1f, 1f, Mathf.Sin(Mathf.PI * progress));
            if (progress >= 1f) celebration.gameObject.SetActive(false);
        }

        private void Refresh()
        {
            if (!selectedBuilding.HasValue) return;
            var building = FindBuilding(selectedBuilding.Value);
            if ((!CanOpen && !(IsInspectingLiveWave && CanInspectLiveWave)) || building?.IsOwned != true)
            {
                Close();
                return;
            }

            var state = building.Value;
            var price = IsInspectingLiveWave ? state.RegularUpgradeCost : state.UpgradeCost;
            var isFree = !IsInspectingLiveWave && state.IsTutorialUpgradeFree;
            if (state.Level != displayedLevel || price != displayedCost)
                CancelUpgradePress();
            displayedLevel = state.Level;
            displayedCost = price;

            var hasNext = price.HasValue;
            var cost = price.GetValueOrDefault();
            var missingCoins = Mathf.Max(0, cost - gameplay.Resources.Coins);
            var nextCapacity = state.NextCapacity.GetValueOrDefault(state.Capacity);
            var capacityChange = nextCapacity - state.Capacity;
            var showCapacityChange = capacityChange != 0;
            buildingName.text = ResortUiText.BuildingName(state.BuildingId);
            levelText.text = "Lv " + state.Level;
            nextLevelGroup.SetActive(hasNext);
            if (hasNext) nextLevelText.text = "Lv " + (state.Level + 1);
            workersText.text = AssignedWorkers(state.BuildingId) + " / " + state.WorkerSlotCount;
            capacityText.text = ResortUiText.Number(state.Capacity);
            capacityArrow.SetActive(showCapacityChange);
            nextCapacityText.gameObject.SetActive(showCapacityChange);
            if (showCapacityChange)
            {
                nextCapacityText.text = ResortUiText.Number(nextCapacity);
                nextCapacityText.color = capacityChange > 0 ? GainColor : capacityText.color;
            }

            var previewLevel = hasNext ? state.Level + 1 : state.Level;
            var artwork = island != null ? island.SpriteFor(state.BuildingId, previewLevel) : null;
            preview.sprite = artwork;
            preview.gameObject.SetActive(artwork != null);
            previewShadow.SetActive(artwork != null);
            crest.gameObject.SetActive(artwork == null);
            capacityGainBadge.SetActive(capacityChange > 0);
            if (capacityChange > 0) capacityGainText.text = "+" + ResortUiText.Number(capacityChange);
            previewMessage.text = "Preview unavailable";
            previewMessage.gameObject.SetActive(hasNext && artwork == null);

            upgradeCostText.text = isFree ? "FREE" : hasNext ? ResortUiText.Number(cost) : string.Empty;
            coinIcon.enabled = !isFree;
            upgradePrice.SetActive(hasNext);
            var available = !IsInspectingLiveWave && state.IsUpgradeEligible && missingCoins == 0 && !upgradePending && unlockAt <= 0f;
            if (!hasNext) upgradeButtonLabel.text = "Fully upgraded";
            else if (!state.IsUpgradeEligible) upgradeButtonLabel.text = "Reputation locked";
            else if (missingCoins > 0 && !IsInspectingLiveWave) upgradeButtonLabel.text = "Not enough coins";
            else upgradeButtonLabel.text = "Upgrade to Lv " + (state.Level + 1);
            upgradeButtonLabel.rectTransform.anchoredPosition = hasNext ? upgradeLabelPosition : new Vector2(0f, upgradeLabelPosition.y);
            upgradeButtonLabel.color = available ? EnabledLabel : DisabledLabel;
            upgradeCostText.color = missingCoins > 0 && !IsInspectingLiveWave
                ? MissingCoinsLabel : available ? EnabledLabel : DisabledLabel;
            upgradeButton.interactable = available;
            workerButton.interactable = IsInspectingLiveWave || gameplay.CurrentPhase == GamePhase.AWAITING_WAVE;
            if (IsInspectingLiveWave && hasNext) messageText.text = "Upgrades available between waves";
            else if (hasNext && !state.IsUpgradeEligible)
                messageText.text = "Requires " + ResortUiText.Number(state.UpgradeReputationRequired) + " Reputation";
            else messageText.text = feedback ?? (missingCoins > 0 ? "Need " + ResortUiText.Number(missingCoins) + " more coins" : string.Empty);
        }

        private void Upgrade()
        {
            if (upgradePending || !CanOpen || !selectedBuilding.HasValue || !upgradeButton.IsInteractable()) return;
            var building = selectedBuilding.Value;
            upgradePending = true;
            upgradeButton.interactable = false;
            var result = gameplay.TryUpgradeBuilding(building);
            upgradePending = false;
            if (selectedBuilding != building) return;

            feedbackUntil = Time.unscaledTime + 2.4f;
            if (result.Succeeded)
            {
                feedback = "Upgraded to level " + FindBuilding(building)?.Level;
                unlockAt = Time.unscaledTime + UpgradeCooldown;
                if (motionSettings == null || !motionSettings.ReducedMotion)
                {
                    celebratedAt = Time.unscaledTime;
                    celebration.color = Color.clear;
                    celebration.gameObject.SetActive(true);
                }
            }
            else feedback = result.Message;

            Refresh();
            if (result.Succeeded) UpgradeSucceeded?.Invoke();
        }

        private void MoveWorker()
        {
            if (selectedBuilding.HasValue && navigation != null
                && navigation.OpenWorkerAllocationForService(selectedBuilding.Value)) Close();
        }

        private BuildingStateSnapshot? FindBuilding(BuildingId id)
        {
            foreach (var building in gameplay.Buildings)
                if (building.BuildingId == id) return building;
            return null;
        }

        private int AssignedWorkers(BuildingId id)
        {
            var count = 0;
            foreach (var assignment in gameplay.CurrentWorkerAssignments)
                if (assignment.BuildingId == id) count++;
            return count;
        }
    }
}
