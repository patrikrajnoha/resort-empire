using UnityEngine;
namespace ResortEmpire.UI {
    public sealed class StarRatingView : MonoBehaviour {
        public UnityEngine.UI.Image[] Stars;
        public Sprite Filled;
        public Sprite Empty;
        [Range(0,5)] public int Rating = 4;
        private int? displayedStars;
        public void SetRating(int value) { Rating=Mathf.Clamp(value,0,5); displayedStars = null; Apply(); }
        public void SetDisplayedStars(int count) {
            displayedStars = Mathf.Clamp(count, 0, Rating);
            Apply();
        }
        public void ClearDisplayedStars() { displayedStars = null; Apply(); }
        void OnEnable() { Apply(); }
        void OnValidate() { Apply(); }
        void Apply() {
            if (Stars == null) return;
            var count = displayedStars ?? Rating;
            for (int i = 0; i < Stars.Length; i++)
                if (Stars[i]) { Stars[i].sprite = i < count ? Filled : Empty; Stars[i].color = Color.white; }
        }
    }
}
