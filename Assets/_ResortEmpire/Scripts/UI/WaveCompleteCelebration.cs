using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>Reveals earned stars one at a time and keeps confetti falling while results are visible.</summary>
    public sealed class WaveCompleteCelebration : MonoBehaviour
    {
        public StarRatingView Rating;
        public RectTransform ConfettiLayer;
        public Sprite Dot;
        public Sprite Twinkle;

        private const int Columns = 12;
        private const int Rows = 6;
        private static readonly Color32[] ConfettiColors =
        {
            new Color32(255, 195, 106, 207), new Color32(106, 217, 203, 202),
            new Color32(239, 143, 125, 202), new Color32(255, 230, 178, 200),
        };

        private struct ConfettiPiece
        {
            public RectTransform Rect;
            public Vector2 Start;
            public Vector2 Size;
            public float Fall;
            public float Tilt;
        }

        private ConfettiPiece[] pieces;
        private bool played;
        private bool playRequested;

        private void OnEnable()
        {
            if (!Application.isPlaying) return;

            if (Rating != null) Rating.SetDisplayedStars(0);

            if (ConfettiLayer != null)
            {
                BuildConfetti();
                ResizeConfetti();
                StartCoroutine(Drift());
            }

            if (playRequested) BeginPlay();
        }

        private void OnRectTransformDimensionsChange() => ResizeConfetti();

        public void Play()
        {
            if (!Application.isPlaying || played || Rating == null || Rating.Stars == null)
                return;

            playRequested = true;
            if (isActiveAndEnabled) BeginPlay();
        }

        private void BeginPlay()
        {
            if (played || !playRequested || !isActiveAndEnabled) return;

            played = true;
            Rating.SetDisplayedStars(0);
            StartCoroutine(RevealStars());
        }

        private void OnDisable()
        {
            StopAllCoroutines();
            played = false;
            playRequested = false;
            if (Rating != null && Rating.Stars != null)
            {
                foreach (var star in Rating.Stars)
                    if (star != null) star.rectTransform.localScale = Vector3.one;
                Rating.ClearDisplayedStars();
            }
        }

        private IEnumerator RevealStars()
        {
            const float initialDelay = .30f;
            const float interval = .28f;
            const float pulseDuration = .24f;
            var count = Mathf.Min(Rating.Rating, Rating.Stars.Length);
            yield return new WaitForSecondsRealtime(initialDelay);
            for (var index = 0; index < count; index++)
            {
                Rating.SetDisplayedStars(index + 1);
                var star = Rating.Stars[index];
                if (star != null)
                {
                    for (var elapsed = 0f; elapsed < pulseDuration; elapsed += Time.unscaledDeltaTime)
                    {
                        var progress = Mathf.Clamp01(elapsed / pulseDuration);
                        star.rectTransform.localScale = Vector3.one * (1f + Mathf.Sin(progress * Mathf.PI) * .18f);
                        yield return null;
                    }
                    star.rectTransform.localScale = Vector3.one;
                }
                if (index < count - 1)
                    yield return new WaitForSecondsRealtime(star == null ? interval : interval - pulseDuration);
            }
        }

        private void BuildConfetti()
        {
            if (pieces != null) return;

            var random = new System.Random(54);
            var arranged = new ConfettiPiece[Columns * Rows];
            for (var index = 0; index < arranged.Length; index++)
            {
                var piece = new GameObject("Confetti Piece", typeof(RectTransform), typeof(Image));
                piece.layer = ConfettiLayer.gameObject.layer;
                piece.transform.SetParent(ConfettiLayer, false);
                var image = piece.GetComponent<Image>();
                image.raycastTarget = false;
                var size = 6f + (float)random.NextDouble() * 5f;
                var shape = (index + index / Columns * 5) % 6;
                image.sprite = shape == 0 ? Twinkle : shape <= 2 ? Dot : null;
                image.color = shape == 0 ? new Color32(255, 244, 208, 206)
                    : ConfettiColors[random.Next(ConfettiColors.Length)];
                arranged[index] = new ConfettiPiece
                {
                    Rect = image.rectTransform,
                    Start = new Vector2((index % Columns + Jitter()) / Columns, (index / Columns + Jitter()) / Rows),
                    Size = shape <= 2 ? Vector2.one * size : new Vector2(size + 6f, size * .44f),
                    Fall = .15f + (float)random.NextDouble() * .28f,
                    Tilt = random.Next(-80, 81)
                };
            }
            pieces = arranged;

            float Jitter() => .1f + (float)random.NextDouble() * .8f;
        }

        private void ResizeConfetti()
        {
            if (pieces == null || ConfettiLayer == null) return;

            var scale = ConfettiLayer.rect.height / 500f;
            foreach (var piece in pieces)
                piece.Rect.sizeDelta = piece.Size * scale;
        }

        private IEnumerator Drift()
        {
            var elapsed = 0f;
            while (true)
            {
                PlaceConfetti(elapsed);
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        private void PlaceConfetti(float elapsed)
        {
            for (var index = 0; index < pieces.Length; index++)
            {
                var piece = pieces[index];
                var travel = elapsed * piece.Fall;
                var x = piece.Start.x + Mathf.Sin(index + elapsed * 2f) * .018f;
                var y = 1f - Mathf.Repeat(1f - piece.Start.y + travel, 1f);
                piece.Rect.anchorMin = piece.Rect.anchorMax = new Vector2(x, y);
                piece.Rect.anchoredPosition = Vector2.zero;
                piece.Rect.localRotation = Quaternion.Euler(0, 0, piece.Tilt + elapsed * 90f);
            }
        }
    }
}
