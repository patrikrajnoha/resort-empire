using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    public sealed class VipRequestBoardData
    {
        public string VisitId;
        public string GuestName;
        public string GuestType;
        public Sprite Portrait;
        public string Timing;
        public string SatisfactionLabel;
        public float? SatisfactionProgress;
        public IReadOnlyList<string> PotentialRewards;
        public IReadOnlyList<VipRequestCardData> Requests;
        public bool CanServeAll;
        public bool IsCompleted;
    }

    public sealed class VipRequestBoardView : ResortWindowView
    {
        [SerializeField] private TextMeshProUGUI guest;
        [SerializeField] private Image portrait;
        [SerializeField] private TextMeshProUGUI timing;
        [SerializeField] private TextMeshProUGUI satisfaction;
        [SerializeField] private Image satisfactionFill;
        [SerializeField] private TextMeshProUGUI rewards;
        [SerializeField] private TextMeshProUGUI feedback;
        [SerializeField] private Button serveOrResults;
        [SerializeField] private TextMeshProUGUI serveOrResultsLabel;
        [SerializeField] private VipRequestCardView[] cards;

        private VipRequestBoardData board;
        private Func<string, bool> serveAll;
        private Func<string, string, bool> fix;
        private Func<string, string, bool> speedUp;
        private Action<string> openResults;
        private readonly HashSet<string> submittedFixes = new();
        private readonly HashSet<string> submittedBoosts = new();
        private string servedReadySet;
        private bool submitting;

        private bool HasVisit => !string.IsNullOrEmpty(board?.VisitId);

        private void Awake() => Refresh();

        public void BindActions(Func<string, bool> serveAllRequests, Func<string, string, bool> fixShortage,
            Func<string, string, bool> speedUpRequest, Action<string> showResults)
        {
            serveAll = serveAllRequests;
            fix = fixShortage;
            speedUp = speedUpRequest;
            openResults = showResults;
            Refresh();
        }

        public void Present(VipRequestBoardData snapshot)
        {
            if (board?.VisitId != snapshot?.VisitId)
            {
                submittedFixes.Clear();
                submittedBoosts.Clear();
                servedReadySet = null;
            }

            board = snapshot;
            submittedFixes.RemoveWhere(id => FindRequest(id)?.FixOffered != true);
            submittedBoosts.RemoveWhere(id => FindRequest(id)?.SpeedUpOffered != true);
            if (servedReadySet != ReadySet())
                servedReadySet = null;

            feedback.text = !HasVisit ? "No active VIP visit" :
                serveAll == null && fix == null && speedUp == null && openResults == null
                    ? "Visit actions unavailable" : string.Empty;
            Refresh();
        }

        public void ServeAllOrOpenResults()
        {
            if (!isActiveAndEnabled || !HasVisit || submitting)
                return;

            var visitId = board.VisitId;
            if (board.IsCompleted)
            {
                if (openResults == null)
                    return;
                var navigate = openResults;
                Close();
                navigate(visitId);
                return;
            }

            var readySet = ReadySet();
            if (serveAll == null || !board.CanServeAll || readySet.Length == 0 || servedReadySet == readySet)
                return;

            Submit(visitId, () => serveAll(visitId), () => servedReadySet = readySet);
        }

        private VipRequestCardData FindRequest(string id) =>
            board?.Requests?.FirstOrDefault(request => request != null && request.Id == id);

        private string ReadySet() => board?.Requests == null ? string.Empty :
            string.Join("\n", board.Requests
                .Where(request => request?.State == VipRequestDisplayState.Ready && !string.IsNullOrEmpty(request.Id))
                .Select(request => request.Id).OrderBy(id => id, StringComparer.Ordinal));

        private void RequestAction(VipRequestCardData request)
        {
            if (!HasVisit || board.IsCompleted || submitting || string.IsNullOrEmpty(request.Id) ||
                FindRequest(request.Id) != request)
                return;

            var visitId = board.VisitId;
            var id = request.Id;
            if (request.FixOffered && request.CanFix && fix != null && !submittedFixes.Contains(id))
                Submit(visitId, () => fix(visitId, id), () => submittedFixes.Add(id));
            else if (request.SpeedUpOffered && request.CanSpeedUp && speedUp != null && !submittedBoosts.Contains(id))
                Submit(visitId, () => speedUp(visitId, id), () => submittedBoosts.Add(id));
        }

        private void Submit(string visitId, Func<bool> execute, Action onSuccess)
        {
            submitting = true;
            Refresh();
            try
            {
                var succeeded = execute();
                if (board?.VisitId != visitId)
                    return;

                if (succeeded)
                {
                    onSuccess();
                    feedback.text = string.Empty;
                }
                else
                    feedback.text = "That action could not be completed. Check your resources and try again.";
            }
            finally
            {
                submitting = false;
                Refresh();
            }
        }

        private void Refresh()
        {
            guest.text = HasVisit ? string.Join("  •  ", new[] { board.GuestName, board.GuestType }
                .Where(value => !string.IsNullOrWhiteSpace(value))) : "VIP Request Board";
            portrait.sprite = board?.Portrait;
            portrait.enabled = portrait.sprite != null;
            timing.text = board?.Timing ?? "Timing unavailable";
            satisfaction.text = board?.SatisfactionLabel ?? "Satisfaction unavailable";
            satisfactionFill.gameObject.SetActive(board?.SatisfactionProgress != null);
            satisfactionFill.fillAmount = Mathf.Clamp01(board?.SatisfactionProgress ?? 0);
            rewards.text = board?.PotentialRewards?.Count > 0
                ? string.Join("   •   ", board.PotentialRewards) : "Rewards unavailable";

            var main = board?.Requests?.Where(request => request != null && !request.IsBonus).ToArray();
            var bonus = board?.Requests?.FirstOrDefault(request => request != null && request.IsBonus);
            for (var index = 0; index < cards.Length; index++)
            {
                var request = index == 3 ? bonus : main != null && index < main.Length ? main[index] : null;
                var canAct = HasVisit && !board.IsCompleted && !submitting && request != null &&
                    !string.IsNullOrEmpty(request.Id) &&
                    (request.FixOffered && request.CanFix && fix != null && !submittedFixes.Contains(request.Id) ||
                     request.SpeedUpOffered && request.CanSpeedUp && speedUp != null && !submittedBoosts.Contains(request.Id));
                cards[index].Present(request, index == 3, canAct, RequestAction);
            }

            serveOrResultsLabel.text = board?.IsCompleted == true ? "VIEW RESULTS" : "SERVE ALL";
            var readySet = ReadySet();
            serveOrResults.interactable = HasVisit && !submitting && (board.IsCompleted
                ? openResults != null : serveAll != null && board.CanServeAll && readySet.Length != 0 && readySet != servedReadySet);
        }
    }
}
