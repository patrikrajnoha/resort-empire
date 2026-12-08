using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.Gameplay.Integration
{
    internal enum TouristPropActivity
    {
        None,
        CheckPhone,
        TakePhoto,
        Fan
    }

    /// <summary>Shows a small handheld prop on a tourist during a visual activity.</summary>
    public sealed class TouristActivityView : MonoBehaviour
    {
        internal const float PhoneDuration = 2.4f;
        internal const float PhotoDuration = 1.6f;
        internal const float FanDuration = 2.1f;

        [SerializeField] private Sprite phoneSprite;
        [SerializeField] private Sprite cameraSprite;
        [SerializeField] private Sprite drinkSprite;
        [SerializeField] private Sprite fanSprite;

        private Image prop;
        private bool holdingDrink;
        private float drinkTime;

        internal void AdvanceDrink(bool seatedAtBar, float deltaTime, float stagger)
        {
            if (!seatedAtBar)
            {
                holdingDrink = false;
                HideProp();
                return;
            }

            if (!holdingDrink)
            {
                holdingDrink = true;
                drinkTime = stagger;
            }

            drinkTime = (drinkTime + deltaTime) % 5f;
            var sipTime = drinkTime - 3.4f;
            ShowProp(drinkSprite, new Vector2(10f, 13f), -2f + 8f * Lift(sipTime, 1.2f, 0.35f), 1f);
        }

        internal void ShowQueueProp(TouristPropActivity activity, float time, float opacity)
        {
            switch (activity)
            {
                case TouristPropActivity.CheckPhone:
                    ShowProp(phoneSprite, new Vector2(9f, 12f), 1f + Lift(time, PhoneDuration, 0.25f), opacity);
                    break;
                case TouristPropActivity.TakePhoto:
                    var shutter = time >= 0.85f && time < 0.98f ? 1f : 0f;
                    ShowProp(cameraSprite, new Vector2(13f, 10f), 4f + 12f * Lift(time, PhotoDuration, 0.35f) - shutter, opacity);
                    break;
                case TouristPropActivity.Fan:
                    var wave = Mathf.Sin(time * 15f) * Lift(time, FanDuration, 0.23f);
                    ShowProp(fanSprite, new Vector2(15f, 13f), 4f + 2f * wave, opacity, 26f * wave);
                    break;
                default:
                    HideProp();
                    break;
            }
        }

        private static float Lift(float time, float duration, float ramp)
        {
            var progress = Mathf.Clamp01(Mathf.Min(time, duration - time) / ramp);
            return Mathf.SmoothStep(0f, 1f, progress);
        }

        private void ShowProp(Sprite sprite, Vector2 size, float height, float opacity, float angle = 0f)
        {
            if (sprite == null)
            {
                HideProp();
                return;
            }

            if (prop == null)
            {
                var propObject = new GameObject("TouristProp", typeof(RectTransform), typeof(Image));
                propObject.transform.SetParent(transform, false);
                propObject.layer = gameObject.layer;
                prop = propObject.GetComponent<Image>();
                prop.rectTransform.anchorMin = prop.rectTransform.anchorMax = new Vector2(0.7f, 0.32f);
                prop.raycastTarget = false;
                prop.preserveAspect = true;
            }

            if (prop.sprite != sprite)
            {
                prop.sprite = sprite;
                prop.rectTransform.sizeDelta = size;
            }
            prop.rectTransform.anchoredPosition = new Vector2(0f, height);
            prop.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angle);
            var color = new Color(1f, 1f, 1f, opacity);
            if (prop.color != color)
                prop.color = color;
            if (!prop.enabled)
                prop.enabled = true;
        }

        private void HideProp()
        {
            if (prop != null && prop.enabled)
                prop.enabled = false;
        }

        private void OnDisable()
        {
            holdingDrink = false;
            HideProp();
        }
    }
}
