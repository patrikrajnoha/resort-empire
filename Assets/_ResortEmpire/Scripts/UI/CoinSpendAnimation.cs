using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>A screen-space spend effect that survives the upgrade popup closing.</summary>
    public sealed class CoinSpendAnimation : MonoBehaviour
    {
        private const float Duration = 1.18f;
        private const int CoinCount = 5;
        private const float CoinDelay = .09f;

        public static void Play(Image coinArt, RectTransform wallet, RectTransform destination)
        {
            if (coinArt == null || coinArt.sprite == null || wallet == null || destination == null)
                return;

            // Tutorial advice can hide the wallet when a purchase commits.
            var start = ScreenPoint(wallet);
            var end = ScreenPoint(destination);
            var root = new GameObject("Coin Spend Effect", typeof(RectTransform), typeof(Canvas),
                typeof(CoinSpendAnimation));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.overrideSorting = true;
            canvas.sortingOrder = 30000;
            root.GetComponent<CoinSpendAnimation>().StartCoroutine(Animate(root.transform, coinArt.sprite, start, end));
        }

        private static Vector2 ScreenPoint(RectTransform target)
        {
            var canvas = target.GetComponentInParent<Canvas>(true);
            var camera = canvas == null || canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay
                ? null : canvas.rootCanvas.worldCamera;
            if (camera == null && canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
                camera = Camera.main;
            return RectTransformUtility.WorldToScreenPoint(camera, target.position);
        }

        private static IEnumerator Animate(Transform root, Sprite sprite, Vector2 start, Vector2 end)
        {
            var coins = new Image[CoinCount];
            for (var index = 0; index < CoinCount; index++)
            {
                var coin = new GameObject("Spent Coin", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                coin.transform.SetParent(root, false);
                coins[index] = coin.GetComponent<Image>();
                coins[index].sprite = sprite;
                coins[index].preserveAspect = true;
                coins[index].raycastTarget = false;
                var rect = coins[index].rectTransform;
                rect.sizeDelta = new Vector2(58f, 58f);
                rect.position = start;
            }

            var began = Time.unscaledTime;
            while (Time.unscaledTime - began < Duration)
            {
                var elapsed = Time.unscaledTime - began;
                for (var index = 0; index < CoinCount; index++)
                {
                    var t = Mathf.Clamp01((elapsed - index * CoinDelay) / (Duration - (CoinCount - 1) * CoinDelay));
                    var horizontal = t * t * (3f - 2f * t);
                    var sideways = (index - (CoinCount - 1) * .5f) * 21f * Mathf.Sin(Mathf.PI * t);
                    var falling = t * t;
                    var rect = coins[index].rectTransform;
                    rect.position = new Vector2(Mathf.Lerp(start.x, end.x, horizontal) + sideways,
                        Mathf.Lerp(start.y, end.y, falling) + 18f * Mathf.Sin(Mathf.PI * t));
                    rect.localRotation = Quaternion.Euler(0f, 0f, (index % 2 == 0 ? 1f : -1f) * 32f * t);
                    rect.localScale = Vector3.one * Mathf.Lerp(1f, .68f, t);
                    coins[index].color = new Color(1f, 1f, 1f, 1f - Mathf.InverseLerp(.86f, 1f, t));
                }
                yield return null;
            }
            Destroy(root.gameObject);
        }
    }
}
