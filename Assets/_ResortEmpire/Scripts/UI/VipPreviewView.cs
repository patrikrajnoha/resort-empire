using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    public sealed class VipPreviewData
    {
        public string OfferId;
        public string GuestName;
        public string GuestType;
        public Sprite Portrait;
        public int? Difficulty;
        public string Timing;
        public float? TimingProgress;
        public IReadOnlyList<VipPreviewRequest> Requests;
        public IReadOnlyList<string> RewardRanges;
    }

    public sealed class VipPreviewRequest
    {
        public string Title;
        public bool IsBonus;
        public bool? IsReady;
        public string MissingBuildings;
        public string MissingManagers;
        public string MissingSpecialists;
    }

    public sealed class VipPreviewView : ResortWindowView
    {
        public TextMeshProUGUI GuestName;
        public TextMeshProUGUI Description;
        public TextMeshProUGUI Promise;
        public TextMeshProUGUI Arrival;
        public Image Progress;
        public Image Portrait;
        public GameObject MissingPortrait;
        public StarRatingView Difficulty;
        public RewardItemView[] Rewards;

        [SerializeField] private TextMeshProUGUI[] requestRows;
        [SerializeField] private TextMeshProUGUI rewardRanges;
        [SerializeField] private TextMeshProUGUI actionFeedback;
        [SerializeField] private Button openRequestsButton;
        [SerializeField] private Button deferButton;
        [SerializeField] private Button declineButton;

        public UnityEvent OpenRequestsRequested = new UnityEvent();

        private Func<string, bool> accept;
        private Func<string, bool> postpone;
        private Func<string, bool> decline;
        private string offerId;
        private bool submitting;
        private bool decided;
        private bool hasPresentation;

        private void Awake()
        {
            if (!hasPresentation)
                Present(null);
        }

        public void BindActions(Func<string, bool> acceptOffer, Func<string, bool> postponeOffer,
            Func<string, bool> declineOffer)
        {
            accept = acceptOffer;
            postpone = postponeOffer;
            decline = declineOffer;
            RefreshActions();
        }

        public void Present(VipPreviewData preview)
        {
            hasPresentation = true;
            if (offerId != preview?.OfferId)
                decided = false;

            offerId = preview?.OfferId;
            SetGuest(preview?.GuestName ?? "VIP Preview", preview?.GuestType ?? "No offer available",
                string.Empty, preview?.Portrait, preview?.Difficulty ?? 0);
            Difficulty.gameObject.SetActive(preview?.Difficulty != null);
            Arrival.text = preview?.Timing ?? "Timing unavailable";
            Progress.gameObject.SetActive(preview?.TimingProgress != null);
            Progress.fillAmount = Mathf.Clamp01(preview?.TimingProgress ?? 0);

            for (var index = 0; index < requestRows.Length; index++)
            {
                var row = requestRows[index];
                var request = preview?.Requests != null && index < preview.Requests.Count
                    ? preview.Requests[index] : null;
                row.gameObject.SetActive(request != null);
                if (request == null)
                    continue;

                var preparation = request.IsReady == true ? "Suitable" :
                    request.IsReady == false ? "Risky" : "Readiness unavailable";
                var missing = new List<string>();
                AddMissing(missing, "Buildings", request.MissingBuildings);
                AddMissing(missing, "Managers", request.MissingManagers);
                AddMissing(missing, "Specialists", request.MissingSpecialists);
                var category = request.IsBonus ? "Bonus" : "Main";
                row.text = $"{category} • {request.Title} — {preparation}";
                if (missing.Count > 0)
                    row.text += "\n" + string.Join("  •  ", missing);
                row.color = request.IsReady == false ? new Color32(255, 213, 139, 255) : Color.white;
            }

            Promise.text = preview?.Requests == null || preview.Requests.Count == 0
                ? "Visit requests unavailable"
                : "Missing preparation can limit service quality.";
            rewardRanges.text = preview?.RewardRanges != null && preview.RewardRanges.Count > 0
                ? string.Join("\n", preview.RewardRanges) : "Rewards unavailable";
            RefreshActions();
        }

        public void SetGuest(string guestName, string description, string promise, Sprite portrait, int difficulty)
        {
            GuestName.text = guestName;
            Description.text = description;
            Promise.text = promise;
            Portrait.sprite = portrait;
            Portrait.enabled = portrait != null;
            MissingPortrait.SetActive(portrait == null);
            Difficulty.SetRating(difficulty);
        }

        public void SetArrival(float secondsRemaining, float totalSeconds)
        {
            secondsRemaining = Mathf.Max(0, secondsRemaining);
            var arrival = TimeSpan.FromSeconds(secondsRemaining);
            Arrival.text = $"Arriving in {(int)arrival.TotalMinutes:00}:{arrival.Seconds:00}";
            Progress.gameObject.SetActive(true);
            Progress.fillAmount = totalSeconds > 0 ? Mathf.Clamp01(1 - secondsRemaining / totalSeconds) : 1;
        }

        public void OpenRequests() => Submit(accept, () => OpenRequestsRequested.Invoke());
        public void MaybeLater() => Submit(postpone, Close);
        public void Decline() => Submit(decline, Close);

        private void Submit(Func<string, bool> action, Action onSuccess)
        {
            if (!CanDecide || action == null)
                return;

            var submittedOffer = offerId;
            submitting = true;
            RefreshActions();
            try
            {
                if (action(submittedOffer))
                {
                    if (offerId == submittedOffer)
                    {
                        decided = true;
                        actionFeedback.text = string.Empty;
                    }
                    onSuccess();
                }
                else if (offerId == submittedOffer)
                    actionFeedback.text = "The offer could not be updated. Try again.";
            }
            finally
            {
                submitting = false;
                RefreshActions(updateFeedback: false);
            }
        }

        private bool CanDecide => !string.IsNullOrEmpty(offerId) && !submitting && !decided;

        private void RefreshActions(bool updateFeedback = true)
        {
            openRequestsButton.interactable = CanDecide && accept != null;
            deferButton.interactable = CanDecide && postpone != null;
            declineButton.interactable = CanDecide && decline != null;
            if (updateFeedback)
                actionFeedback.text = submitting ? "Updating offer…" :
                    accept == null && postpone == null && decline == null ? "Visit actions unavailable" : string.Empty;
        }

        private static void AddMissing(List<string> items, string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                items.Add($"{label}: {value}");
        }
    }
}
