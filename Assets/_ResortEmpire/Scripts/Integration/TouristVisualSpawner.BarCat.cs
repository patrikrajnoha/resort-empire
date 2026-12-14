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
        // The visual positions are centered on seated tourists. Lower the cat to the stool surface.
        private const float BarStoolTopOffset = 20.5f;
        private const float SleepLoopSeconds = 3.2f;
        private const float SleepLetterLifetime = 1.5f;
        private const float SleepLetterInterval = 0.38f;

        [SerializeField] private Sprite sleepingBarCatSprite;
        [SerializeField] private TMP_FontAsset barCatSleepFont;

        private readonly int[] barCatSeatIndices = { -1, -1 };
        private string barCatProfile;
        private Image sleepingBarCat;
        private TextMeshProUGUI[] barCatSleepLetters;
        private float barCatSleepTime;

        private void HandleBarCatBuildingsChanged(IReadOnlyList<BuildingStateSnapshot> _)
        {
            RefreshBarSeatAssignments();
        }

        private bool CanShowBarCat(int level)
        {
            return level >= 1 && level <= barCatSeatIndices.Length && sleepingBarCatSprite != null
                && barSeatOverlay != null && barSeatPoint != null && touristContainer != null;
        }

        private int GetBarCatSeatIndex(int level, int stoolCount)
        {
            if (!CanShowBarCat(level))
                return -1;

            var seatIndex = barCatSeatIndices[level - 1];
            return seatIndex >= 0 && seatIndex < stoolCount ? seatIndex : -1;
        }

        private int SelectBarCatSeat(int level)
        {
            if (!CanShowBarCat(level))
                return -1;

            var stoolCount = CountBarStools(level);
            if (stoolCount == 0)
                return -1;

            var profile = gameplayBootstrap?.ProfileId;
            if (barCatProfile != profile)
            {
                barCatProfile = profile;
                for (var index = 0; index < barCatSeatIndices.Length; index++)
                    barCatSeatIndices[index] = -1;
            }
            var seatIndex = GetBarCatSeatIndex(level, stoolCount);
            if (seatIndex < 0)
            {
                // Reserve the same stool when a saved profile returns to this level.
                uint seed = (uint)level;
                if (profile != null)
                    foreach (var character in profile)
                        seed = unchecked(seed * 31 + character);
                barCatSeatIndices[level - 1] = seatIndex = (int)(seed % (uint)stoolCount);
            }

            return seatIndex;
        }

        private void RefreshBarCat(int seatIndex)
        {
            if (seatIndex < 0)
            {
                if (sleepingBarCat != null)
                    sleepingBarCat.gameObject.SetActive(false);
                return;
            }

            if (sleepingBarCat == null)
                CreateBarCat();

            var cat = sleepingBarCat.rectTransform;
            var stoolTop = GetBarSeatPosition(seatIndex) - Vector2.up * BarStoolTopOffset;
            cat.localPosition = barSeatOverlay.InverseTransformPoint(touristContainer.TransformPoint(stoolTop));
            SortBarSeatVisual(cat);
            sleepingBarCat.gameObject.SetActive(true);
        }

        private void CreateBarCat()
        {
            var catObject = new GameObject("SleepingBarCat", typeof(RectTransform), typeof(Image));
            sleepingBarCat = catObject.GetComponent<Image>();
            sleepingBarCat.sprite = sleepingBarCatSprite;
            sleepingBarCat.raycastTarget = false;

            var cat = sleepingBarCat.rectTransform;
            cat.SetParent(barSeatOverlay, false);
            cat.pivot = new Vector2(0.5f, 0f);
            var spriteRect = sleepingBarCatSprite.rect;
            cat.sizeDelta = new Vector2(BarCatWidth, BarCatWidth * spriteRect.height / spriteRect.width);
            barCatSleepLetters = null;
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
            if (barCatSleepLetters == null || sleepingBarCat == null || !sleepingBarCat.gameObject.activeInHierarchy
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
