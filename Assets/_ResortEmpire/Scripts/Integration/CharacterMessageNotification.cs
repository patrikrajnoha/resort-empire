using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Integration
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform), typeof(CanvasGroup))]
    public sealed class CharacterMessageNotification : MonoBehaviour
    {
        private const float ArtworkGap = 12f;

        [SerializeField] private CharacterMessageCatalog catalog;
        [SerializeField] private Image avatar;
        [SerializeField] private Image avatarPlate;
        [SerializeField] private Sprite fallbackAvatar;
        [SerializeField] private TextMeshProUGUI senderName;
        [SerializeField] private TextMeshProUGUI body;

        [Header("Timing")]
        [SerializeField, Min(0)] private float firstDelay = 4f;
        [SerializeField, Min(0.1f)] private float minimumInterval = 12f;
        [SerializeField, Min(0.1f)] private float maximumInterval = 20f;
        [SerializeField, Min(0.1f)] private float readingTime = 7f;
        [SerializeField, Min(0)] private int extraReadingAfterCharacters = 70;
        [SerializeField, Min(0)] private float extraSecondsPerCharacter = .045f;
        [SerializeField, Min(0)] private float maximumExtraReadingTime = 4f;
        [SerializeField, Min(0)] private float idleMessagesStart = 45f;
        [SerializeField, Min(0)] private float idleMessagesFullWeightAt = 60f;

        [Header("Motion")]
        [SerializeField, Min(0)] private float transitionDuration = .35f;
        [SerializeField, Min(0)] private float entranceDistance = 36f;
        [SerializeField, Min(0)] private float exitDistance = 20f;
        [SerializeField] private bool reducedMotion;

        [Header("Layout")]
        [SerializeField, Range(.1f, 1f)] private float maximumSafeAreaWidthFraction = .36f;

        private readonly System.Random random = new System.Random();
        private RectTransform card;
        private RectTransform host;
        private CanvasGroup visibility;
        private Vector2 restPosition;
        private Vector2 preferredSize;
        private float timeInMenu;
        private float nextArrival;
        private float arrivedAt;
        private float exitsAt;
        private float lastWidth;
        private bool applicationPaused;
        private CharacterMessageCatalog.Selection previous;
        private CharacterMessageCatalog.Selection current;

        private float MotionDuration => reducedMotion ? 0f : transitionDuration;

        private void Awake()
        {
            card = (RectTransform)transform;
            host = transform.parent as RectTransform;
            visibility = GetComponent<CanvasGroup>();
            visibility.interactable = false;
            visibility.blocksRaycasts = false;
            restPosition = card.anchoredPosition;
            preferredSize = card.sizeDelta;
        }

        private void OnEnable() => ResetSession();
        private void OnDisable() => ResetSession();

        private void OnApplicationPause(bool paused)
        {
            applicationPaused = paused;
            if (paused && visibility != null) visibility.alpha = 0f;
        }

        internal void ResetSession()
        {
            timeInMenu = 0f;
            nextArrival = firstDelay;
            current = previous = default;
            if (visibility != null) visibility.alpha = 0f;
            if (card != null) card.anchoredPosition = restPosition;
        }

        internal void Advance(float elapsed, bool suspended, MainMenuSaveSummary save, RectTransform protectedArtwork)
        {
            if (!isActiveAndEnabled || catalog == null) return;
            if (suspended || applicationPaused)
            {
                visibility.alpha = 0f;
                return;
            }

            timeInMenu += elapsed;
            var duration = MotionDuration;
            if (current.IsValid && (timeInMenu >= exitsAt + duration || !current.Fits(save))) current = default;
            if (!current.IsValid && timeInMenu >= nextArrival) Arrive(save, duration);

            if (!current.IsValid)
            {
                visibility.alpha = 0f;
                return;
            }

            FitCard();
            var enter = duration > 0f ? Mathf.Clamp01((timeInMenu - arrivedAt) / duration) : 1f;
            var exit = duration > 0f ? Mathf.Clamp01((timeInMenu - exitsAt) / duration) : 0f;
            var entranceOffset = 1f - enter;
            entranceOffset = entranceOffset * entranceOffset * entranceOffset;
            card.anchoredPosition = PositionClearOf(protectedArtwork)
                + Vector2.right * (entranceDistance * entranceOffset + exitDistance * exit * exit);
            visibility.alpha = Mathf.SmoothStep(0f, 1f, enter) * Mathf.SmoothStep(1f, 0f, exit);
        }

        private void Arrive(MainMenuSaveSummary save, float duration)
        {
            nextArrival = timeInMenu + Mathf.Lerp(minimumInterval, Mathf.Max(minimumInterval, maximumInterval),
                (float)random.NextDouble());
            var idleWeight = Mathf.SmoothStep(0f, 1.6f, Mathf.InverseLerp(idleMessagesStart,
                Mathf.Max(idleMessagesStart + .01f, idleMessagesFullWeightAt), timeInMenu));
            current = catalog.Pick(save, previous, idleWeight, random);
            if (!current.IsValid) return;
            previous = current;
            arrivedAt = timeInMenu;
            var extra = Mathf.Min(Mathf.Max(0, current.Text.Length - extraReadingAfterCharacters) * extraSecondsPerCharacter,
                maximumExtraReadingTime);
            exitsAt = arrivedAt + duration + readingTime + extra;
            avatar.sprite = current.Portrait != null ? current.Portrait : fallbackAvatar;
            avatarPlate.color = current.AvatarBackground;
            senderName.text = current.Sender;
            body.text = current.Text;
            lastWidth = 0f;
        }

        private void FitCard()
        {
            var width = host != null && host.rect.width > 0f
                ? Mathf.Min(preferredSize.x, host.rect.width * maximumSafeAreaWidthFraction)
                : preferredSize.x;
            if (Mathf.Approximately(lastWidth, width)) return;
            lastWidth = width;
            card.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            var bodyRect = body.rectTransform;
            var bodyHeight = body.GetPreferredValues(body.text, bodyRect.rect.width, 0f).y;
            var verticalInsets = bodyRect.offsetMin.y - bodyRect.offsetMax.y;
            card.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                Mathf.Max(preferredSize.y, Mathf.Ceil(bodyHeight + verticalInsets)));
        }

        private Vector2 PositionClearOf(RectTransform artwork)
        {
            if (artwork == null || host == null) return restPosition;

            var artworkMin = (Vector2)host.InverseTransformPoint(artwork.TransformPoint(artwork.rect.min));
            var artworkMax = (Vector2)host.InverseTransformPoint(artwork.TransformPoint(artwork.rect.max));
            var corner = new Vector2(host.rect.xMax, host.rect.yMin) + restPosition;
            var slide = reducedMotion ? 0f : Mathf.Max(entranceDistance, exitDistance);
            if (corner.x + slide <= artworkMin.x || corner.x - card.rect.width >= artworkMax.x
                || corner.y >= artworkMax.y || corner.y + card.rect.height + ArtworkGap <= artworkMin.y)
                return restPosition;

            return new Vector2(restPosition.x, artworkMax.y - host.rect.yMin + ArtworkGap);
        }
    }
}
