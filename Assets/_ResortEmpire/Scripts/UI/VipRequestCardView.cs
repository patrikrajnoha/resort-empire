using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    public enum VipRequestDisplayState { Missing, Ready, InProgress, Completed }

    public sealed class VipRequestCardData
    {
        public string Id;
        public bool IsBonus;
        public string Title;
        public Sprite Icon;
        public VipRequestDisplayState State;
        public string Requirements;
        public string ConsumableShortage;
        public int? MaterialsCost;
        public string QualityRestriction;
        public string ProgressLabel;
        public float? Progress;
        public int? EnergyCost;
        public bool CanFix;
        public bool CanSpeedUp;

        public bool FixOffered => State == VipRequestDisplayState.Missing &&
            !string.IsNullOrWhiteSpace(ConsumableShortage) && MaterialsCost.HasValue;

        public bool SpeedUpOffered => State == VipRequestDisplayState.InProgress && EnergyCost.HasValue;
    }

    public sealed class VipRequestCardView : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI title;
        [SerializeField] private Image icon;
        [SerializeField] private TextMeshProUGUI state;
        [SerializeField] private TextMeshProUGUI requirements;
        [SerializeField] private TextMeshProUGUI shortage;
        [SerializeField] private TextMeshProUGUI quality;
        [SerializeField] private TextMeshProUGUI progress;
        [SerializeField] private Image progressFill;
        [SerializeField] private Button actionButton;
        [SerializeField] private TextMeshProUGUI actionLabel;

        private VipRequestCardData request;
        private Action<VipRequestCardData> onAction;

        public void Present(VipRequestCardData data, bool bonus, bool canAct, Action<VipRequestCardData> action)
        {
            request = data;
            onAction = action;
            var kind = bonus ? "Bonus" : "Main";
            title.text = data == null ? kind + " request unavailable" : $"{kind} • {data.Title}";
            icon.sprite = data?.Icon;
            icon.enabled = icon.sprite != null;

            var (label, color) = data?.State switch
            {
                VipRequestDisplayState.Missing => ("MISSING", new Color32(255, 193, 139, 255)),
                VipRequestDisplayState.Ready => ("READY", new Color32(169, 239, 177, 255)),
                VipRequestDisplayState.InProgress => ("IN PROGRESS", new Color32(161, 228, 255, 255)),
                VipRequestDisplayState.Completed => ("COMPLETED", new Color32(255, 228, 151, 255)),
                _ => ("", new Color32(255, 255, 255, 255))
            };
            state.text = label;
            state.color = color;
            requirements.text = data?.Requirements ?? string.Empty;
            shortage.text = string.IsNullOrWhiteSpace(data?.ConsumableShortage)
                ? string.Empty : $"Consumables missing: {data.ConsumableShortage}";
            quality.text = string.IsNullOrWhiteSpace(data?.QualityRestriction)
                ? string.Empty : $"Quality limit: {data.QualityRestriction}";
            progress.text = data?.ProgressLabel ?? string.Empty;
            progressFill.transform.parent.gameObject.SetActive(data?.Progress != null);
            progressFill.fillAmount = Mathf.Clamp01(data?.Progress ?? 0);

            var showFix = data?.FixOffered == true;
            var showSpeedUp = data?.SpeedUpOffered == true;
            actionButton.gameObject.SetActive(showFix || showSpeedUp);
            actionLabel.text = showFix ? $"FIX · {data.MaterialsCost} Materials" :
                showSpeedUp ? $"SPEED UP · {data.EnergyCost} Energy" : string.Empty;
            actionButton.interactable = canAct;
        }

        public void RequestAction()
        {
            if (actionButton.isActiveAndEnabled && actionButton.interactable && request != null)
                onAction?.Invoke(request);
        }
    }
}
