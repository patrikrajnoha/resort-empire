using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    internal enum SummerPose { Welcome, Guidance, Concern, Celebration }


    /// <summary>Shared Rubik typography and tropical surfaces for the two learning views.</summary>
    public sealed class LearningUi : MonoBehaviour
    {
        [SerializeField] private RectTransform safeArea;
        [SerializeField] private TMP_FontAsset regular;
        [SerializeField] private TMP_FontAsset semibold;
        [SerializeField] private Sprite roundedSurface;
        [SerializeField] private Sprite popupBackground;
        [SerializeField] private Sprite popupButton;
        [SerializeField] private Sprite[] icons;
        [SerializeField] private Sprite[] summerPortraits;
        [SerializeField] private Sprite rioPerched;
        [SerializeField] private Sprite swipeHand;
        [SerializeField] private Sprite[] introductionArrows;

        internal static readonly Color Ink = new Color32(23, 58, 55, 255);
        internal static readonly Color MutedInk = new Color32(53, 87, 82, 255);
        internal static readonly Color Cream = new Color32(255, 249, 230, 255);
        internal static readonly Color Mint = new Color32(220, 240, 231, 255);
        internal static readonly Color Lagoon = new Color32(28, 107, 94, 255);
        internal static readonly Color ShadowTint = new Color32(17, 49, 47, 72);

        internal RectTransform SafeArea => safeArea;
        internal Sprite PopupBackground => popupBackground;
        internal Sprite PopupButton => popupButton;
        internal Sprite SwipeHand => swipeHand;
        internal Sprite IntroductionArrow(int index) =>
            introductionArrows != null && index < introductionArrows.Length ? introductionArrows[index] : null;

        internal static RectTransform Rect(Transform parent, string name)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            return rect;
        }

        internal Image Surface(Transform parent, string name, Color color, Sprite artwork = null)
        {
            var image = Rect(parent, name).gameObject.AddComponent<Image>();
            image.sprite = artwork != null ? artwork : roundedSurface;
            if (image.sprite != null)
            {
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = artwork != null ? 1f : 0.5f;
            }
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        internal TextMeshProUGUI Label(Transform parent, string name, string value, float size, Color color,
            bool strong = false, TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
        {
            var text = Rect(parent, name).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = strong && semibold != null ? semibold : regular;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.text = value;
            text.raycastTarget = false;
            return text;
        }

        internal Button Action(Transform parent, string name, string value, Action action, bool primary, Sprite artwork = null)
        {
            var tint = primary ? Lagoon : Mint;
            var image = Surface(parent, name, artwork != null ? Color.white : tint, artwork);
            image.raycastTarget = true;
            // Keep 92-unit artwork while reserving a 144-unit touch target at 1080p.
            image.raycastPadding = new Vector4(-14, -26, -14, -26);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = new Color32(238, 245, 232, 255);
            colors.pressedColor = new Color32(211, 230, 218, 255);
            colors.disabledColor = new Color32(218, 221, 209, 156);
            button.colors = colors;
            var label = Label(image.transform, "Label", value, 30f, primary ? Color.white : Ink, true,
                TextAlignmentOptions.Midline);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            Fill(label.rectTransform, 12f, 0f, 12f, 0f);
            button.onClick.AddListener(() => action());
            return button;
        }

        internal Image Icon(Transform parent, string name)
        {
            var image = Rect(parent, name).gameObject.AddComponent<Image>();
            image.preserveAspect = true;
            image.raycastTarget = false;
            return image;
        }

        internal void SetIcon(Image image, int index)
        {
            image.sprite = icons != null && index >= 0 && index < icons.Length ? icons[index] : null;
            image.enabled = image.sprite != null;
        }

        internal void SetSummer(Image image, SummerPose pose) => SetSprite(image, summerPortraits, (int)pose);
        internal void SetRio(Image image)
        {
            image.sprite = rioPerched;
            image.enabled = rioPerched != null;
        }

        private static void SetSprite(Image image, Sprite[] frames, int index)
        {
            image.sprite = frames != null && index < frames.Length ? frames[index] : null;
            image.enabled = image.sprite != null;
        }

        internal static void Fill(RectTransform rect, float left = 0, float bottom = 0, float right = 0, float top = 0)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        internal static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
        }
    }
}
