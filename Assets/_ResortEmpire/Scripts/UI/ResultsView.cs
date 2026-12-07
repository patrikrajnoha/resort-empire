using TMPro;
using UnityEngine;
using UnityEngine.Events;
namespace ResortEmpire.UI {
    public sealed class ResultsView : ResortWindowView {
        public TextMeshProUGUI Heading;
        public TextMeshProUGUI Served;
        public TextMeshProUGUI Satisfaction;
        public TextMeshProUGUI Feedback;
        public StarRatingView Stars;
        public GameObject PerfectStayBadge;
        public UnityEngine.UI.Button ClaimButton;
        public RewardItemView[] Rewards;
        [Tooltip("One row per service that had guests, in building order.")]
        public ServiceResultRowView[] Services;
        [Tooltip("Recommendation for the next wave.")]
        public TextMeshProUGUI Tip;
        [Tooltip("Service icons in NeedType order: Rooms, Drinks, Food, Relax, Ocean View.")]
        public Sprite[] NeedIcons;
        public UnityEvent ClaimRequested = new UnityEvent();
        bool claimPending;
        public void SetResults(string served, string satisfaction, string feedback, int stars, bool perfectStay) {
            Served.text=served; Satisfaction.text=satisfaction; Feedback.text=feedback;
            Stars.SetRating(stars); PerfectStayBadge.SetActive(perfectStay); ResetClaim();
            var celebration = GetComponent<WaveCompleteCelebration>();
            if (celebration != null) celebration.Play();
        }
        public void RequestClaim() { if(claimPending)return; claimPending=true; ClaimButton.interactable=false; ClaimRequested.Invoke(); }
        public void ResetClaim() { claimPending=false; ClaimButton.interactable=true; }
    }
}
