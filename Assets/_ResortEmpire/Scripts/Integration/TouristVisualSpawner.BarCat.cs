using System.Collections.Generic;
using ResortEmpire.Gameplay.Progression;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Integration
{
    public sealed partial class TouristVisualSpawner
    {
        private const float BarCatWidth = 20f;
        // The level-one positions are centered on seated tourists, 20.5 units above the stool tops.
        private const float BarStoolTopOffset = 20.5f;
        private const float SleepLoopSeconds = 3.2f;
        private const float SleepLetterLifetime = 1.5f;
        private const float SleepLetterInterval = 0.38f;

        [SerializeField] private Sprite sleepingBarCatSprite;
        [SerializeField] private TMP_FontAsset barCatSleepFont;

        private int barCatSeatIndex = -1;
        private Image sleepingBarCat;
        private TextMeshProUGUI[] barCatSleepLetters;
        private float barCatSleepTime;

        private void HandleBarCatBuildingsChanged(IReadOnlyList<BuildingStateSnapshot> _)
        {
            RefreshBarCat();
        }

        private void RefreshBarCat()
        {
            var shouldShow = GetBarLevel() == 1 && sleepingBarCatSprite != null
                && barSeatOverlay != null && barSeatPoint != null && touristContainer != null;
            if (sleepingBarCat != null)
            {
                if (sleepingBarCat.gameObject.activeSelf != shouldShow)
                    sleepingBarCat.gameObject.SetActive(shouldShow);
                return;
            }

            if (!shouldShow)
                return;

            // Keep the seat for this resort visit, including across wave transitions.
            if (barCatSeatIndex < 0)
                barCatSeatIndex = Random.Range(0, BarSeatVisualOffsets.Length);

            var catObject = new GameObject("SleepingBarCat", typeof(RectTransform), typeof(Image));
            sleepingBarCat = catObject.GetComponent<Image>();
            sleepingBarCat.sprite = sleepingBarCatSprite;
            sleepingBarCat.raycastTarget = false;

            var cat = sleepingBarCat.rectTransform;
            cat.SetParent(barSeatOverlay, false);
            cat.pivot = new Vector2(0.5f, 0f);
            var spriteRect = sleepingBarCatSprite.rect;
            cat.sizeDelta = new Vector2(BarCatWidth, BarCatWidth * spriteRect.height / spriteRect.width);
            var stoolTop = GetBarSeatPosition(barCatSeatIndex) - Vector2.up * BarStoolTopOffset;
            cat.localPosition = barSeatOverlay.InverseTransformPoint(touristContainer.TransformPoint(stoolTop));
            SortBarSeatVisual(cat);

            if (barCatSleepFont == null)
                return;

            barCatSleepLetters = new TextMeshProUGUI[3];
            for (var index = 0; index < barCatSleepLetters.Length; index++)
            {
                var letterObject = new GameObject("SleepLetter", typeof(RectTransform), typeof(TextMeshProUGUI));
                var letter = letterObject.GetComponent<TextMeshProUGUI>();
                letter.rectTransform.SetParent(cat, false);
                letter.rectTransform.sizeDelta = new Vector2(16f, 16f);
                letter.font = barCatSleepFont;
                letter.fontSize = 9f + index;
                letter.alignment = TextAlignmentOptions.Center;
                letter.text = index == 2 ? "Z" : "z";
                letter.color = new Color(1f, 0.97f, 0.85f, 0f);
                letter.raycastTarget = false;
                barCatSleepLetters[index] = letter;
            }
        }

        private void AdvanceBarCat(float deltaTime)
        {
            if (barCatSleepLetters == null || !sleepingBarCat.gameObject.activeInHierarchy
                || gameplayFacade?.CurrentPhase == GamePhase.WAVE_PAUSED)
                return;

            barCatSleepTime = Mathf.Repeat(barCatSleepTime + deltaTime, SleepLoopSeconds);
            for (var index = 0; index < barCatSleepLetters.Length; index++)
            {
                var letter = barCatSleepLetters[index];
                var progress = Mathf.Clamp01((barCatSleepTime - index * SleepLetterInterval) / SleepLetterLifetime);
                letter.rectTransform.anchoredPosition = new Vector2(-4f - 9f * progress, 3f + 21f * progress);
                letter.alpha = 0.9f * Mathf.Sin(Mathf.PI * progress);
            }
        }
    }
}
