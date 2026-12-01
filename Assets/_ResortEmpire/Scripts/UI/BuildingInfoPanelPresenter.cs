using System;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>Reusable S1 building detail window backed by the canonical gameplay facade.</summary>
    [DisallowMultipleComponent]
    public sealed class BuildingInfoPanelPresenter : MonoBehaviour
    {
        [SerializeField] private ResortGameplayBootstrap gameplay;
        [SerializeField] private TextMeshProUGUI buildingName;
        [SerializeField] private TextMeshProUGUI levelText;
        [SerializeField] private TextMeshProUGUI workersText;
        [SerializeField] private TextMeshProUGUI capacityText;
        [SerializeField] private TextMeshProUGUI nextUpgradeText;
        [SerializeField] private TextMeshProUGUI upgradeCostText;
        [SerializeField] private TextMeshProUGUI messageText;
        [SerializeField] private Button upgradeButton;
        [SerializeField] private Button closeButton;
        [SerializeField] private TextMeshProUGUI headerLevel;
        [SerializeField] private TextMeshProUGUI capacityPreview;
        [SerializeField] private TextMeshProUGUI upgradeButtonLabel;

        private BuildingId? selectedBuilding;
        private bool upgradePending;
        private ResortIslandPresenter island;
        private ResortUiStateCoordinator navigation;
        private Button workerAction;
        private RectTransform spritePreview;
        private Image currentSprite;
        private Image nextSprite;
        private TextMeshProUGUI currentSpriteLevel;
        private TextMeshProUGUI nextSpriteLevel;
        private float basePanelHeight;

        internal BuildingId? SelectedBuilding => selectedBuilding;
        internal RectTransform UpgradeTarget => upgradeButton != null && upgradeButton.isActiveAndEnabled
            && upgradeButton.IsInteractable() ? (RectTransform)upgradeButton.transform : null;
        public event Action UpgradeSucceeded;
        public event Action<BuildingId> Opened;

        public void Configure(
            ResortGameplayBootstrap runtime,
            TextMeshProUGUI nameLabel,
            TextMeshProUGUI levelLabel,
            TextMeshProUGUI workerLabel,
            TextMeshProUGUI nextLabel,
            TextMeshProUGUI costLabel,
            TextMeshProUGUI statusLabel,
            Button upgrade,
            Button close)
        {
            if (isActiveAndEnabled) UnbindEvents();
            gameplay = runtime;
            buildingName = nameLabel;
            levelText = levelLabel;
            workersText = workerLabel;
            nextUpgradeText = nextLabel;
            upgradeCostText = costLabel;
            messageText = statusLabel;
            upgradeButton = upgrade;
            closeButton = close;
            AutoBindUi();
            if (isActiveAndEnabled)
            {
                BindEvents();
                Refresh();
            }
        }

        private void OnEnable()
        {
            if (!selectedBuilding.HasValue)
            {
                gameObject.SetActive(false);
                return;
            }

            AutoBindUi();
            if (gameplay == null) gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (navigation == null) navigation = FindAnyObjectByType<ResortUiStateCoordinator>();
            BindEvents();
            Refresh();
        }

        private void BindEvents()
        {
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (upgradeButton != null) upgradeButton.onClick.AddListener(Upgrade);
            if (gameplay != null)
            {
                gameplay.ResourcesChanged += HandleResourcesChanged;
                gameplay.BuildingsChanged += HandleBuildingsChanged;
                gameplay.StateChanged += HandleStateChanged;
                gameplay.WorkerAssignmentChanged += HandleWorkerAssignmentChanged;
            }
        }

        private void OnDisable()
        {
            upgradePending = false;
            UnbindEvents();
        }

        private void UnbindEvents()
        {
            if (closeButton != null) closeButton.onClick.RemoveListener(Close);
            if (upgradeButton != null) upgradeButton.onClick.RemoveListener(Upgrade);
            if (gameplay == null) return;
            gameplay.ResourcesChanged -= HandleResourcesChanged;
            gameplay.BuildingsChanged -= HandleBuildingsChanged;
            gameplay.StateChanged -= HandleStateChanged;
            gameplay.WorkerAssignmentChanged -= HandleWorkerAssignmentChanged;
        }

        public void Open(BuildingId building)
        {
            selectedBuilding = building;
            if (gameObject.activeInHierarchy) Refresh();
            else gameObject.SetActive(true);
            if (isActiveAndEnabled) Opened?.Invoke(building);
        }

        public void Close()
        {
            selectedBuilding = null;
            gameObject.SetActive(false);
        }

        private void HandleResourcesChanged(ResourceSnapshot _) => Refresh();
        private void HandleBuildingsChanged(System.Collections.Generic.IReadOnlyList<BuildingStateSnapshot> _) => Refresh();
        private void HandleStateChanged(GamePhase _, GamePhase __) => Refresh();
        private void HandleWorkerAssignmentChanged(WorkerAssignmentChange _) => Refresh();

        private void Refresh()
        {
            var building = selectedBuilding.HasValue && gameplay != null ? FindBuilding(selectedBuilding.Value) : null;
            if (!building.HasValue || !building.Value.IsOwned)
            {
                SetText(buildingName, "Building");
                SetText(headerLevel, string.Empty);
                SetText(levelText, "—");
                SetText(workersText, "—");
                SetText(capacityText, "—");
                SetText(nextUpgradeText, "—");
                SetText(upgradeCostText, "—");
                SetCapacityPreview(string.Empty);
                SetWorkerAction(false);
                SetSpritePreview(null);
                SetStatus(selectedBuilding.HasValue ? "Building data unavailable" : string.Empty);
                SetUpgradeAction("UPGRADE", false);
                return;
            }

            var state = building.Value;
            var hasSeparateLabels = headerLevel != null;
            SetText(buildingName, ResortUiText.BuildingName(state.BuildingId));
            SetText(headerLevel, "LEVEL " + state.Level);
            SetText(levelText, (hasSeparateLabels ? "" : "Level: ") + state.Level);
            SetText(workersText, (hasSeparateLabels ? "" : "Workers: ") +
                AssignedWorkers(state.BuildingId) + " / " + state.WorkerSlotCount);

            var hasNextLevel = state.UpgradeCost.HasValue;
            var betweenWaves = gameplay.CurrentPhase == GamePhase.AWAITING_WAVE || gameplay.CurrentPhase == GamePhase.UPGRADE;
            var capacity = ResortUiText.Number(state.Capacity);
            var nextCapacity = state.NextCapacity.HasValue ? ResortUiText.Number(state.NextCapacity.Value) : null;
            var hasCapacityGain = nextCapacity != null && state.NextCapacity != state.Capacity;
            var cost = state.UpgradeCost.GetValueOrDefault();
            var missingCoins = Mathf.Max(0, cost - gameplay.Resources.Coins);

            SetText(nextUpgradeText, hasNextLevel
                ? (hasSeparateLabels ? "Level " : "Next Upgrade: Level ") + (state.Level + 1)
                : hasSeparateLabels ? "Max level" : "Maximum Level Reached");
            SetText(capacityText, hasSeparateLabels ? capacity :
                "Capacity: " + capacity + (hasCapacityGain ? " to " + nextCapacity : string.Empty));
            SetCapacityPreview(hasCapacityGain ? "Seats " + capacity + " → " + nextCapacity : string.Empty);
            SetWorkerAction(gameplay.CurrentPhase == GamePhase.AWAITING_WAVE && navigation != null);
            SetSpritePreview(state);
            SetText(upgradeCostText, hasNextLevel
                ? (hasSeparateLabels ? "" : "Upgrade Cost: ") + ResortUiText.Number(cost) + " coins"
                : hasSeparateLabels ? "—" : "Upgrade is not available");

            var status = string.Empty;
            if (hasNextLevel && !betweenWaves)
                status = "Available between waves";
            else if (hasNextLevel && missingCoins > 0)
                status = "Need " + ResortUiText.Number(missingCoins) + " more coins";
            SetStatus(status);
            SetUpgradeAction(hasNextLevel ? "UPGRADE" : "MAX LEVEL",
                hasNextLevel && betweenWaves && missingCoins == 0 && !upgradePending);
        }

        // Older instances and Configure callers may still rely on the original hierarchy.
        private void AutoBindUi()
        {
            if (buildingName == null) buildingName = FindText("BuildingNameText");
            if (levelText == null) levelText = FindTextUnder("Icon");
            if (workersText == null) workersText = FindTextUnder("Icon (1)");
            if (nextUpgradeText == null) nextUpgradeText = FindTextUnder("Icon (2)");
            if (capacityText == null) capacityText = FindTextUnder("Icon (3)");
            if (upgradeCostText == null) upgradeCostText = FindTextUnder("Icon (4)");

            if (upgradeButton == null)
                upgradeButton = FindComponent<Button>("Buttons/UpgradeButton");

            if (closeButton == null)
            {
                closeButton = FindComponent<Button>("CancelButton");
                if (closeButton == null)
                {
                    var cancelObject = transform.Find("CancelButton");
                    if (cancelObject != null)
                    {
                        closeButton = cancelObject.gameObject.AddComponent<Button>();
                        closeButton.targetGraphic = cancelObject.GetComponent<Graphic>();
                    }
                }
            }
        }

        private TextMeshProUGUI FindText(string childPath)
        {
            var child = transform.Find(childPath);
            return child == null ? null : child.GetComponent<TextMeshProUGUI>();
        }

        private TextMeshProUGUI FindTextUnder(string childPath)
        {
            var child = transform.Find(childPath);
            return child == null ? null : child.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        private T FindComponent<T>(string childPath) where T : Component
        {
            var child = transform.Find(childPath);
            return child == null ? null : child.GetComponent<T>();
        }

        private void Upgrade()
        {
            if (upgradePending || !selectedBuilding.HasValue || gameplay == null ||
                (upgradeButton != null && !upgradeButton.IsInteractable())) return;
            var building = selectedBuilding.Value;
            upgradePending = true;
            if (upgradeButton != null) upgradeButton.interactable = false;
            var result = gameplay.TryUpgradeBuilding(building);
            upgradePending = false;
            Refresh();
            if (!result.Succeeded)
            {
                SetStatus(result.Message);
                if (messageText == null)
                    Debug.LogWarning("BuildingInfoPanel: upgrade failed - " + result.Message, this);
                return;
            }
            var upgraded = FindBuilding(building);
            if (upgraded.HasValue)
                SetStatus("Upgraded to Level " + upgraded.Value.Level + " · " + upgraded.Value.Capacity + " seats");
            UpgradeSucceeded?.Invoke();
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

        private void SetCapacityPreview(string value)
        {
            if (capacityPreview == null) return;
            capacityPreview.text = value;
            capacityPreview.gameObject.SetActive(value.Length > 0);
        }

        private void SetSpritePreview(BuildingStateSnapshot? building)
        {
            Sprite before = null;
            Sprite after = null;
            if (building.HasValue && building.Value.UpgradeCost.HasValue)
            {
                if (island == null) island = FindAnyObjectByType<ResortIslandPresenter>();
                before = island?.SpriteFor(building.Value.BuildingId, building.Value.Level);
                after = island?.SpriteFor(building.Value.BuildingId, building.Value.Level + 1);
            }

            if (before != null && after != null && spritePreview == null) BuildSpritePreview();
            var show = before != null && after != null;
            if (spritePreview != null) spritePreview.gameObject.SetActive(show);
            UpdatePanelHeight();
            if (spritePreview == null || !show) return;
            currentSprite.sprite = before;
            nextSprite.sprite = after;
            currentSpriteLevel.text = "LEVEL " + building.Value.Level;
            nextSpriteLevel.text = "LEVEL " + (building.Value.Level + 1);
        }

        private void BuildSpritePreview()
        {
            var content = transform.Find("Content");
            if (content == null || buildingName == null) return;
            RememberPanelHeight();
            spritePreview = LearningUi.Rect(content, "Building Level Preview");
            spritePreview.SetSiblingIndex(1);
            spritePreview.gameObject.AddComponent<LayoutElement>().preferredHeight = 120f;
            var ui = FindAnyObjectByType<LearningUi>();
            if (ui != null)
                LearningUi.Fill(ui.Surface(spritePreview, "Preview Background", LearningUi.Mint).rectTransform);

            currentSprite = AddPreviewSprite("Current Level Sprite", .25f);
            nextSprite = AddPreviewSprite("Next Level Sprite", .75f);
            currentSpriteLevel = AddPreviewLabel("Current Level", "", .25f, 13f, 18f);
            nextSpriteLevel = AddPreviewLabel("Next Level", "", .75f, 13f, 18f);
            AddPreviewLabel("Level Transition", "→", .5f, 64f, 32f);
        }

        private void SetWorkerAction(bool show)
        {
            if (show && workerAction == null)
            {
                var content = transform.Find("Content");
                var ui = FindAnyObjectByType<LearningUi>();
                if (content == null || ui == null) return;
                RememberPanelHeight();
                workerAction = ui.Action(content, "Move Worker Button", "Move Worker", MoveWorker, primary: false);
                workerAction.gameObject.AddComponent<LayoutElement>().preferredHeight = 68f;
                workerAction.image.raycastPadding = Vector4.zero;
            }
            if (workerAction != null) workerAction.gameObject.SetActive(show);
        }

        private void MoveWorker()
        {
            if (selectedBuilding.HasValue && navigation != null
                && navigation.OpenWorkerAllocationForService(selectedBuilding.Value)) Close();
        }

        private void RememberPanelHeight()
        {
            if (basePanelHeight <= 0f) basePanelHeight = ((RectTransform)transform).rect.height;
        }

        private void UpdatePanelHeight()
        {
            if (basePanelHeight <= 0f) return;
            var height = basePanelHeight;
            if (spritePreview != null && spritePreview.gameObject.activeSelf) height += 130f;
            if (workerAction != null && workerAction.gameObject.activeSelf) height += 78f;
            ((RectTransform)transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        }

        private Image AddPreviewSprite(string objectName, float horizontalAnchor)
        {
            var rect = LearningUi.Rect(spritePreview, objectName);
            LearningUi.Place(rect, new Vector2(horizontalAnchor, 0f), Vector2.one * .5f, 0f, 66f, 136f, 88f);
            var image = rect.gameObject.AddComponent<Image>();
            image.preserveAspect = true;
            image.raycastTarget = false;
            return image;
        }

        private TextMeshProUGUI AddPreviewLabel(string objectName, string text, float horizontalAnchor, float y, float fontSize)
        {
            var rect = LearningUi.Rect(spritePreview, objectName);
            LearningUi.Place(rect, new Vector2(horizontalAnchor, 0f), Vector2.one * .5f, 0f, y, 120f, 30f);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = buildingName.font;
            label.fontSize = fontSize;
            label.alignment = TextAlignmentOptions.Midline;
            label.color = LearningUi.Ink;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        private void SetStatus(string value)
        {
            if (messageText == null) return;
            messageText.text = value;
            if (headerLevel != null)
                messageText.gameObject.SetActive(!string.IsNullOrEmpty(value));
        }

        private void SetUpgradeAction(string label, bool available)
        {
            if (upgradeButton != null) upgradeButton.interactable = available;
            if (upgradeButtonLabel == null) return;
            upgradeButtonLabel.text = label;
            upgradeButtonLabel.color = available ? Color.white : new Color32(64, 52, 36, 255);
        }

        private static void SetText(TextMeshProUGUI label, string value) { if (label != null) label.text = value; }
    }
}
