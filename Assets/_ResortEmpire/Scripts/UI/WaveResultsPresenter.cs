using System.Globalization;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

namespace ResortEmpire.UI
{
    /// <summary>Optional thin S4 binding. Assign references in the Inspector; no layout or wallet logic lives here.</summary>
    public sealed class WaveResultsPresenter : MonoBehaviour
    {
        [SerializeField] private ResortGameplayBootstrap gameplay;
        [SerializeField] private ResultsView view;
        [SerializeField] private RewardItemView coinsReward;
        [SerializeField] private RewardItemView energyReward;
        [SerializeField] private RewardItemView resortValueReward;
        [SerializeField] private TextMeshProUGUI warning;
        [SerializeField] private GameObject warningIcon;
        [Tooltip("Decorative composition for static previews; the live island shows through at runtime.")]
        [SerializeField] private GameObject staticBackdrop;
        [Tooltip("Used only when the economy configuration is unavailable.")]
        [SerializeField, Min(0f)] private float fallbackPatienceGrace = 10f;

        private static readonly Color GreatChip = new Color32(203, 236, 212, 255);
        private static readonly Color GreatText = new Color32(29, 82, 72, 255);
        private static readonly Color BusyChip = new Color32(253, 232, 186, 255);
        private static readonly Color BusyText = new Color32(116, 72, 18, 255);
        private static readonly Color ProblemChip = new Color32(255, 196, 180, 255);
        private static readonly Color ProblemText = new Color32(138, 36, 24, 255);
        public UnityEvent<string> CommandFailed = new UnityEvent<string>();

        public RectTransform ClaimTarget => view?.ClaimButton == null ? null : (RectTransform)view.ClaimButton.transform;

        private void OnEnable()
        {
            if (gameplay == null) gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (gameplay == null || view == null) return;
            if (staticBackdrop != null) staticBackdrop.SetActive(false);
            gameplay.WaveResultReady += Render;
            view.ClaimRequested.AddListener(Claim);
            Render(gameplay.CurrentWaveResult);
        }

        private void OnDisable()
        {
            if (gameplay != null) gameplay.WaveResultReady -= Render;
            if (view != null) view.ClaimRequested.RemoveListener(Claim);
        }

        private void Render(WaveResult result)
        {
            if (result == null || view == null) return;
            BuildingWaitSnapshot? bottleneck = null;
            foreach (var wait in result.Waiting)
            {
                if (wait.TotalWait > 0 && (!bottleneck.HasValue || wait.TotalWait > bottleneck.Value.TotalWait)) bottleneck = wait;
            }
            // Every regular wave completes only after all of its guests were served.
            var report = WaveResultFeedback.FromResult(result, ReadPatienceGrace(), ResortUiText.BuildingName);
            view.SetResults(result.ServedUnits.ToString(CultureInfo.InvariantCulture) + "/" + result.ServedUnits.ToString(CultureInfo.InvariantCulture),
                result.Satisfaction.ToString("0.#", CultureInfo.InvariantCulture) + "%", report.Review, result.Stars, result.Perfect);
            ShowServices(report);
            if (view.Tip != null) view.Tip.text = "<b>Tip:</b> " + report.Tip;
            if (view.Heading != null) view.Heading.text = "WAVE " + result.WaveId + " COMPLETE!";
            // The recommendation names the longest total queue wait, the wave's clearest bottleneck.
            if (warning != null)
            {
                warning.gameObject.SetActive(bottleneck.HasValue);
                var queue = result.MainQueue;
                if (queue.HasValue)
                {
                    var name = ResortUiText.BuildingName(queue.Value.BuildingId);
                    warning.text = queue.Value.UnstaffedWait >= queue.Value.CapacityWait
                        ? name + " had a queue without a Worker"
                        : name + " ran out of seats";
                }
                else if (bottleneck.HasValue)
                    warning.text = ResortUiText.BuildingName(bottleneck.Value.BuildingId) + " had the longest queue";
            }
            if (warningIcon != null) warningIcon.SetActive(bottleneck.HasValue);
            SetAmount(coinsReward, result.Rewards.Coins);
            SetAmount(energyReward, result.Rewards.Energy);
            SetAmount(resortValueReward, result.Rewards.ResortValue);
            view.ClaimButton.interactable = !result.Claimed;
        }

        private void Claim()
        {
            var result = gameplay.CurrentWaveResult;
            if (result == null)
            {
                view.ResetClaim();
                CommandFailed.Invoke("No completed wave reward is available.");
                return;
            }
            var command = gameplay.TryClaimWaveReward(result.RewardId);
            Render(gameplay.CurrentWaveResult); // Re-enable on failure; keep disabled if already claimed.
            if (!command.Succeeded) CommandFailed.Invoke(command.Message);
        }

        private void ShowServices(WaveResultFeedback report)
        {
            if (view.Services == null) return;
            for (var index = 0; index < view.Services.Length; index++)
            {
                var row = view.Services[index];
                if (row == null) continue;
                if (index >= report.Services.Count)
                {
                    row.Hide();
                    continue;
                }

                var line = report.Services[index];
                var guests = line.ServedUnits == 1 ? "1 guest" : line.ServedUnits.ToString(CultureInfo.InvariantCulture) + " guests";
                var detail = guests + ", avg wait " + Mathf.RoundToInt((float)line.AverageWait).ToString(CultureInfo.InvariantCulture) + "s";
                row.Show(NeedIcon(line.NeedType), ResortUiText.BuildingName(line.BuildingId), detail, StatusLabel(line.Status),
                    ChipColor(line.Status), StatusColor(line.Status), line.HadProblems);
            }
        }

        private Sprite NeedIcon(NeedType need)
        {
            var index = (int)need;
            var icons = view.NeedIcons;
            return icons != null && index < icons.Length ? icons[index] : null;
        }

        private double ReadPatienceGrace()
        {
            try
            {
                var config = gameplay == null ? null : gameplay.ProgressionConfiguration;
                if (config != null) return config.PatienceGrace;
            }
            catch (System.ArgumentException)
            {
            }
            catch (System.InvalidOperationException)
            {
            }

            return fallbackPatienceGrace;
        }

        private static string StatusLabel(ServiceResultStatus status)
        {
            switch (status)
            {
                case ServiceResultStatus.Great: return "GREAT";
                case ServiceResultStatus.Busy: return "BUSY";
                case ServiceResultStatus.NoWorker: return "NO WORKER";
                default: return "FULL";
            }
        }

        private static Color ChipColor(ServiceResultStatus status) =>
            status == ServiceResultStatus.Great ? GreatChip : status == ServiceResultStatus.Busy ? BusyChip : ProblemChip;

        private static Color StatusColor(ServiceResultStatus status) =>
            status == ServiceResultStatus.Great ? GreatText : status == ServiceResultStatus.Busy ? BusyText : ProblemText;

        private static void SetAmount(RewardItemView reward, int amount)
        {
            if (reward != null && reward.Amount != null)
                reward.Amount.text = "+" + amount.ToString("N0", CultureInfo.InvariantCulture);
        }
    }
}
