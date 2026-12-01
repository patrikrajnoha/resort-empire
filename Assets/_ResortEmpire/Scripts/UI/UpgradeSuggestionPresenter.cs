using System;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>
    /// S5 binding after a claimed wave with a capacity issue. Both buttons finish the
    /// results step and return to AWAITING_WAVE.
    /// </summary>
    public sealed class UpgradeSuggestionPresenter : MonoBehaviour
    {
        [Serializable]
        private sealed class NeedIcon
        {
            public NeedType Need;
            public Sprite Icon;
            [Tooltip("Glyph icons keep the card's tint; full-color building art is shown untinted.")]
            public bool Tint = true;
        }

        [SerializeField] private ResortGameplayBootstrap gameplay;
        [SerializeField] private Image buildingIcon;
        [SerializeField] private NeedIcon[] needIcons;
        [SerializeField] private TextMeshProUGUI buildingName;
        [SerializeField] private TextMeshProUGUI description;
        [SerializeField] private TextMeshProUGUI capacityLabel;
        [SerializeField] private TextMeshProUGUI capacityValue;
        [SerializeField] private TextMeshProUGUI costValue;
        [Tooltip("Quality and Resort Value rows describe MVP upgrades; Prototype upgrades add capacity only.")]
        [SerializeField] private GameObject[] mvpOnlyRows;
        [SerializeField] private Button upgradeButton;
        [SerializeField] private Button laterButton;
        [SerializeField] private Color unaffordableCost = new Color(0.86f, 0.24f, 0.2f);
        public UnityEvent<string> CommandFailed = new UnityEvent<string>();

        private Color affordableCost = Color.white;
        private Color iconTint = Color.white;

        private void Awake()
        {
            if (costValue != null) affordableCost = costValue.color;
            if (buildingIcon != null) iconTint = buildingIcon.color;
            foreach (var row in mvpOnlyRows)
                if (row != null) row.SetActive(false);
        }

        private void OnEnable()
        {
            if (gameplay == null) gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (gameplay == null) return;
            gameplay.ResourcesChanged += HandleResourcesChanged;
            if (upgradeButton != null) upgradeButton.onClick.AddListener(Upgrade);
            if (laterButton != null) laterButton.onClick.AddListener(Continue);
            Render();
        }

        private void OnDisable()
        {
            if (gameplay == null) return;
            gameplay.ResourcesChanged -= HandleResourcesChanged;
            if (upgradeButton != null) upgradeButton.onClick.RemoveListener(Upgrade);
            if (laterButton != null) laterButton.onClick.RemoveListener(Continue);
        }

        private void HandleResourcesChanged(ResourceSnapshot resources) => Render();

        private void Render()
        {
            // Outside UPGRADE (for example an F1 preview) the static layout stays untouched.
            if (gameplay.CurrentPhase != GamePhase.UPGRADE) return;
            var offer = gameplay.PendingUpgradeOffer;
            if (!offer.HasValue) return;

            var building = offer.Value;
            var cost = building.UpgradeCost.Value;
            var affordable = gameplay.Resources.Coins >= cost;
            SetText(buildingName, ResortUiText.BuildingName(building.BuildingId));
            var artwork = GetComponent<UpgradeSuggestionArt>();
            var serviceIcon = artwork != null ? artwork.IconFor(building.NeedType) : null;
            foreach (var icon in needIcons)
            {
                if (icon.Need != building.NeedType || buildingIcon == null) continue;
                buildingIcon.sprite = icon.Icon;
                buildingIcon.preserveAspect = true;
                buildingIcon.color = icon.Tint ? iconTint : Color.white;
            }
            if (serviceIcon != null && buildingIcon != null)
            {
                buildingIcon.sprite = serviceIcon;
                buildingIcon.preserveAspect = true;
                buildingIcon.color = Color.white;
            }
            SetText(description, affordable ? "More seats shorten the queue!" :
                "Need " + ResortUiText.Number(cost - gameplay.Resources.Coins) + " more Coins to upgrade.");
            SetText(capacityLabel, ResortUiText.NeedName(building.NeedType) + " Capacity");
            SetText(capacityValue, building.Capacity + " -> <color=#087E68>" + building.NextCapacity.Value + "</color>");
            SetText(costValue, ResortUiText.Number(cost));
            if (costValue != null) costValue.color = affordable ? affordableCost : unaffordableCost;
            if (upgradeButton != null) upgradeButton.interactable = affordable;
        }

        private void Upgrade()
        {
            if (gameplay.CurrentPhase != GamePhase.UPGRADE) return;
            var command = gameplay.TryAcceptUpgradeOffer();
            if (!command.Succeeded) Fail(command.Message);
        }

        private void Continue()
        {
            if (gameplay.CurrentPhase != GamePhase.UPGRADE) return;
            var command = gameplay.TryContinueAfterResults();
            if (!command.Succeeded) Fail(command.Message);
        }

        private void Fail(string message)
        {
            Debug.LogWarning(message);
            SetText(description, message);
            CommandFailed.Invoke(message);
        }

        private static void SetText(TextMeshProUGUI label, string value)
        {
            if (label != null) label.text = value;
        }
    }
}
