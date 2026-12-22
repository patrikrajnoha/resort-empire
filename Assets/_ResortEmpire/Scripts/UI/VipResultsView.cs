using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    public sealed class VipResultData
    {
        public string VisitId;
        public bool IsCompleted;
        public bool RewardsClaimed;
        public string GuestName;
        public string GuestType;
        public Sprite Portrait;
        public string Satisfaction;
        public int Rating;
        public bool PerfectStay;
        public string GuestFeedback;
        public IReadOnlyList<VipResultRequest> Requests;
        public IReadOnlyList<VipResultReward> Rewards;
    }

    public sealed class VipResultRequest
    {
        public string Title;
        public bool Completed;
        public bool IsBonus;
        public string QualityFeedback;
        public Sprite Icon;
    }

    public sealed class VipResultReward
    {
        public string Label;
        public bool IsReputation;
        public Sprite Icon;
    }

    [DisallowMultipleComponent]
    public sealed class VipResultsView : ResortWindowView
    {
        [SerializeField] private ResultsView template;
        [SerializeField] private Image guestPortrait;
        [SerializeField] private TextMeshProUGUI guest;
        [SerializeField] private TextMeshProUGUI claimLabel;
        [SerializeField] private TextMeshProUGUI claimStatus;
        [SerializeField] private TextMeshProUGUI noRewards;
        [SerializeField] private RewardItemView rewardTemplate;
        [SerializeField] private ScrollRect rewardList;

        private static readonly Color32 ReputationColor = new(255, 222, 146, 255);
        private static readonly Color32 RestrictedChip = new(109, 65, 53, 255);
        private static readonly Color32 RestrictedText = new(255, 224, 172, 255);

        private readonly List<RewardItemView> rewardRows = new();
        private VipResultData result;
        private Func<string, bool> claim;
        private Action<string> returnToResort;
        private bool submitting;
        private string claimedVisit;

        private bool HasCompletedVisit => result?.IsCompleted == true && !string.IsNullOrEmpty(result.VisitId);
        private bool IsClaimed => HasCompletedVisit && (result.RewardsClaimed || claimedVisit == result.VisitId);

        private void Awake()
        {
            if (result == null)
                Present(null);
        }

        public void BindClaim(Func<string, bool> tryClaimAllRewards, Action<string> continueToResort)
        {
            claim = tryClaimAllRewards;
            returnToResort = continueToResort;
            RefreshClaim();
        }

        public void Present(VipResultData snapshot)
        {
            var newVisit = result?.VisitId != snapshot?.VisitId;
            result = snapshot;
            if (newVisit)
                claimedVisit = null;

            var ready = HasCompletedVisit;
            var requests = ready ? result.Requests?.Where(request => request != null).ToArray() : null;
            var requestCount = requests?.Length ?? 0;
            var served = requestCount > 0 ? $"{requests.Count(request => request.Completed)}/{requestCount}" : "—";

            template.SetResults(served, ready ? result.Satisfaction ?? "—" : "—",
                ready ? result.GuestFeedback ?? string.Empty : string.Empty,
                ready ? result.Rating : 0, ready && result.PerfectStay);
            template.Stars.gameObject.SetActive(ready);
            guest.text = ready ? string.Join("  •  ", new[] { result.GuestName, result.GuestType }
                .Where(text => !string.IsNullOrWhiteSpace(text))) : "No completed VIP visit";
            guestPortrait.sprite = ready ? result.Portrait : null;
            guestPortrait.enabled = guestPortrait.sprite != null;
            SetRequests(requests);
            SetRewards(ready ? result.Rewards : null);
            if (newVisit)
                rewardList.verticalNormalizedPosition = 1;
            RefreshClaim();
        }

        public void ClaimOrContinue()
        {
            if (!isActiveAndEnabled || !HasCompletedVisit || submitting)
                return;

            var visitId = result.VisitId;
            if (IsClaimed)
            {
                if (returnToResort == null)
                    return;
                var navigate = returnToResort;
                Close();
                navigate(visitId);
                return;
            }

            if (claim == null)
                return;

            submitting = true;
            RefreshClaim();
            var failed = false;
            try
            {
                var succeeded = claim(visitId);
                if (result?.VisitId == visitId)
                {
                    if (succeeded)
                        claimedVisit = visitId;
                    else
                        failed = true;
                }
            }
            finally
            {
                submitting = false;
                RefreshClaim();
                if (failed && !IsClaimed)
                    claimStatus.text = "Rewards could not be claimed. Try again.";
            }
        }

        private void SetRequests(IReadOnlyList<VipResultRequest> requests)
        {
            for (var index = 0; index < template.Services.Length; index++)
            {
                var row = template.Services[index];
                if (requests == null || index >= requests.Count)
                {
                    row.Hide();
                    continue;
                }

                var request = requests[index];
                var hasQualityFeedback = !string.IsNullOrWhiteSpace(request.QualityFeedback);
                var highlight = !request.Completed || hasQualityFeedback;
                row.Show(request.Icon, request.IsBonus ? "Bonus • " + request.Title : request.Title,
                    request.QualityFeedback ?? string.Empty, request.Completed ? "COMPLETED" : "INCOMPLETE",
                    RestrictedChip, highlight ? RestrictedText : Color.white, highlight);
            }
        }

        private void SetRewards(IReadOnlyList<VipResultReward> rewards)
        {
            var applicable = rewards?.Where(reward => reward != null && !string.IsNullOrWhiteSpace(reward.Label))
                .OrderByDescending(reward => reward.IsReputation).ToArray();
            var count = applicable?.Length ?? 0;
            noRewards.gameObject.SetActive(count == 0);
            noRewards.text = HasCompletedVisit ? "No rewards to display" : "Rewards unavailable";

            for (var index = 0; index < count; index++)
            {
                if (index == rewardRows.Count)
                    rewardRows.Add(Instantiate(rewardTemplate, rewardList.content, false));

                var row = rewardRows[index];
                var reward = applicable[index];
                row.SetReward(reward.Label, reward.Icon, reward.IsReputation ? ReputationColor : Color.white);
                row.Icon.enabled = reward.Icon != null;
                row.gameObject.SetActive(true);
            }

            for (var index = count; index < rewardRows.Count; index++)
                rewardRows[index].gameObject.SetActive(false);

            LayoutRebuilder.ForceRebuildLayoutImmediate(rewardList.content);
        }

        private void RefreshClaim()
        {
            template.ClaimButton.interactable = HasCompletedVisit && !submitting &&
                (IsClaimed ? returnToResort != null : claim != null);
            claimLabel.text = IsClaimed && returnToResort != null ? "CONTINUE" : "CLAIM REWARDS";
            claimStatus.text = !HasCompletedVisit ? "Results unavailable" :
                submitting ? "Claiming rewards…" :
                IsClaimed ? "Rewards claimed" :
                claim == null ? "Reward claiming unavailable" : string.Empty;
        }
    }
}
