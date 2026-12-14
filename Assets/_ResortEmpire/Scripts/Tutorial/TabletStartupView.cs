using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    [DisallowMultipleComponent]
    internal sealed class TabletStartupView : MonoBehaviour
    {
        private const float Duration = 1.15f;
        private const float ReducedMotionDuration = .55f;
        private const float FadeDuration = .17f;

        [SerializeField] private CanvasGroup screen;
        [SerializeField] private Image progress;

        private float elapsed;
        private bool reducedMotion;

        internal void Play(bool reduceMotion)
        {
            elapsed = 0f;
            reducedMotion = reduceMotion;
            screen.alpha = 1f;
            progress.fillAmount = reduceMotion ? .65f : .07f;
            gameObject.SetActive(true);
        }

        internal void Hide() => gameObject.SetActive(false);

        private void Update()
        {
            elapsed += Time.unscaledDeltaTime;
            var duration = reducedMotion ? ReducedMotionDuration : Duration;
            if (elapsed >= duration)
            {
                Hide();
                return;
            }
            if (reducedMotion) return;

            var fraction = Mathf.Clamp01(elapsed / (duration - FadeDuration));
            progress.fillAmount = Mathf.Lerp(.07f, 1f, 1f - (1f - fraction) * (1f - fraction));
            screen.alpha = Mathf.Clamp01((duration - elapsed) / FadeDuration);
        }
    }
}
