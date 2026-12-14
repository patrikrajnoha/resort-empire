using System;
using System.Linq;
using ResortEmpire.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using MenuStyle = ResortEmpire.EditorTools.MainMenuSceneSetup;

public static class WaveCompleteUiSetup
{
    private const string PrefabPath = "Assets/_ResortEmpire/Prefabs/UI/WaveComplete.prefab";
    private const string Art = "Assets/_ResortEmpire/Art/";
    private const string Rubik = Art + "Shared/Fonts/rubik/TextMeshPro/Rubik-";
    private const string IconsPath = Art + "UI/WaveComplete/Icons/WaveCompleteIcons.png";
    private static readonly Color Ink = new Color32(64, 42, 30, 255);
    private static readonly Color Body = new Color32(99, 87, 76, 255);
    private static readonly Color Green = new Color32(52, 94, 79, 255);
    private static readonly Color Panel = new Color32(253, 249, 241, 255);
    private static readonly Color Divider = new Color32(226, 214, 200, 255);

    [MenuItem("Resort Empire/UI/Apply Wave Complete Style")]
    public static void Apply()
    {
        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            var rounded = Load<Sprite>(MenuStyle.RoundedPath);
            var bold = Load<TMP_FontAsset>(Rubik + "Bold SDF.asset");
            var semibold = Load<TMP_FontAsset>(Rubik + "Semibold SDF.asset");
            var regular = Load<TMP_FontAsset>(Rubik + "Regular SDF.asset");
            var icons = AssetDatabase.LoadAllAssetsAtPath(IconsPath).OfType<Sprite>().ToDictionary(sprite => sprite.name);
            var view = root.GetComponent<ResultsView>();
            var content = (RectTransform)root.transform.Find("Content");
            content.sizeDelta = new Vector2(960, 500);
            content.GetComponent<DesignStage>().ReferenceSize = content.sizeDelta;
            var shade = root.transform.Find("Background").GetComponent<Image>();
            shade.sprite = null;
            shade.color = new Color32(10, 28, 35, 209);

            var hero = Node(content, "RatingBanner");
            Place(hero, 250, 12, 460, 110);
            RemoveImage(hero);
            Remove(hero, "Face");
            Remove(hero, "ResortEmblem");
            Remove(hero, "RatingDivider");
            Remove(hero, "RatingLabel");
            Remove(content, "Confetti");
            var confetti = Node(root.transform, "Confetti");
            Stretch(confetti);
            confetti.SetSiblingIndex(shade.transform.GetSiblingIndex() + 1);
            var celebration = root.GetComponent<WaveCompleteCelebration>();
            celebration.ConfettiLayer = confetti;
            celebration.Dot = Load<Sprite>(Art + "UI/WaveNeeds/Icons/StatusDot.png");
            celebration.Twinkle = icons["Twinkle"];

            Move(view.Heading.transform, hero, 0, 0, 460, 44);
            StyleText(view.Heading, bold, 30, Color.white, TextAlignmentOptions.Midline);
            FitText(view.Heading, 26);
            view.Heading.text = "WAVE 1 COMPLETE!";

            var ratingPlate = Node(hero, "RatingPlate");
            Place(ratingPlate, 117, 44, 226, 43);
            Paint(ratingPlate, rounded, new Color32(176, 151, 110, 255), 1.2f);
            var plateFace = Node(ratingPlate, "Face");
            Place(plateFace, 1, 1, 224, 41);
            Paint(plateFace, rounded, new Color32(22, 57, 68, 255), 1.3f);
            plateFace.SetAsFirstSibling();
            var rating = view.Stars;
            Move(rating.transform, ratingPlate, 22, 6, 182, 30);
            rating.Filled = icons["StarFilled"];
            rating.Empty = icons["StarEmpty"];
            for (var index = 0; index < rating.Stars.Length; index++)
            {
                var star = rating.Stars[index];
                Place(star.transform, index * 38, 0, 30, 30);
                star.preserveAspect = true;
                star.raycastTarget = false;
            }
            rating.SetRating(rating.Rating);

            var perfect = (RectTransform)view.PerfectStayBadge.transform;
            Move(perfect, hero, 168, 92, 124, 16);
            Paint(perfect, rounded, new Color32(255, 229, 153, 255), 2f);
            Label(perfect, "Label", "PERFECT STAY", bold, 11, Ink, 0, 0, 124, 16, TextAlignmentOptions.Midline);

            var card = Node(content, "ResultCard");
            Place(card, 104, 125, 752, 275);
            Paint(card, rounded, new Color32(209, 185, 157, 255), 1.15f);
            var cardShadow = card.GetComponent<Shadow>() ?? card.gameObject.AddComponent<Shadow>();
            cardShadow.effectColor = new Color32(5, 28, 38, 125);
            cardShadow.effectDistance = new Vector2(0, -7);
            cardShadow.useGraphicAlpha = true;
            var face = Node(card, "Face");
            Place(face, 1, 1, 750, 273);
            Paint(face, rounded, Panel, 1.2f);
            card.SetAsFirstSibling();

            var separator = Node(card, "ColumnsDivider");
            Place(separator, 376, 22, 1, 231);
            Paint(separator, null, Divider);

            var performance = (RectTransform)content.Find("PerformancePanel");
            Place(performance, 130, 145, 324, 235);
            Remove(performance, "Face");
            RemoveImage(performance);
            Label(performance, "Title", "PERFORMANCE", semibold, 19, Ink, 0, 0, 324, 26);
            Metric(view.Served, "ServedLabel", "Needs served", 0);
            Metric(view.Satisfaction, "SatisfactionLabel", "Avg. satisfaction", 166);
            PlaceDivider(performance, "FeedbackDivider", 100);

            var list = Node(performance, "ServicesList");
            Place(list, 0, 109, 324, 125);
            var sampleNames = new[] { "Reception", "Restaurant", "Beach Bar" };
            var sampleIcons = new[] { view.NeedIcons[0], view.NeedIcons[2], view.NeedIcons[1] };
            for (var index = 0; index < view.Services.Length; index++)
            {
                var row = view.Services[index];
                var showSample = index < sampleNames.Length;
                row.gameObject.SetActive(showSample);
                Place(row.transform, 0, index * 25, 324, 23);
                Stretch(row.Highlight.rectTransform);
                Paint(row.Highlight.rectTransform, rounded, new Color32(249, 238, 224, 255), 2.5f);
                Place(row.Icon.transform, 4, 3, 17, 17);
                Move(row.Name.transform, row.transform, 27, 0, 101, 23);
                StyleText(row.Name, semibold, 13, Ink);
                FitText(row.Name, 11);
                Place(row.Detail.transform, 133, 0, 113, 23);
                StyleText(row.Detail, regular, 12, Body);
                FitText(row.Detail, 10);
                Place(row.StatusChip.transform, 250, 3, 71, 17);
                Place(row.Status.transform, 0, 0, 71, 17);
                StyleText(row.Status, semibold, 10, Green, TextAlignmentOptions.Midline);
                if (showSample)
                {
                    var queued = index == 1;
                    row.Name.text = sampleNames[index];
                    row.Icon.sprite = sampleIcons[index];
                    row.Detail.text = queued ? "4 guests, 18s avg" : "4 guests, 2s avg";
                    row.Status.text = queued ? "FULL" : "GREAT";
                    row.Status.color = queued ? new Color32(125, 67, 33, 255) : Green;
                    row.StatusChip.color = new Color32(242, 217, 191, 255);
                    row.StatusChip.enabled = queued;
                    row.Highlight.enabled = queued;
                }
            }

            var rewards = (RectTransform)content.Find("RewardsPanel");
            Place(rewards, 506, 145, 324, 235);
            Remove(rewards, "Face");
            RemoveImage(rewards);
            Label(rewards, "Title", "REWARDS EARNED", semibold, 19, Ink, 0, 0, 324, 26);
            Reward("Coins", "Coins", "+270", 0);
            Reward("Energy", "Energy", "+3", 108);
            Reward("ResortValue", "Resort Value", "+5", 216);
            PlaceDivider(rewards, "ReviewDivider", 100);

            var review = Node(rewards, "GuestReview");
            Place(review, 0, 108, 324, 46);
            RemoveImage(review);
            Remove(review, "PositiveIcon");
            Remove(review, "ReviewTitle");
            Place(view.Feedback.transform, 0, 0, 324, 46);
            StyleText(view.Feedback, regular, 15, Body);
            view.Feedback.textWrappingMode = TextWrappingModes.Normal;
            FitText(view.Feedback, 12);

            var tipStrip = content.Find("TipStrip") ?? rewards.Find("TipStrip");
            Move(tipStrip, rewards, 0, 160, 324, 73);
            Paint((RectTransform)tipStrip, rounded, new Color32(246, 238, 224, 255), 1.9f);
            var warningIcon = tipStrip.Find("WarningIcon").GetComponent<Image>();
            Place(warningIcon.transform, 12, 12, 17, 17);
            SetIcon(warningIcon, icons["QueueWarning"]);
            var warning = tipStrip.Find("Warning").GetComponent<TextMeshProUGUI>();
            Place(warning.transform, 38, 9, 274, 21);
            StyleText(warning, semibold, 14, Ink);
            FitText(warning, 12);
            Place(view.Tip.transform, 38, 34, 274, 34);
            StyleText(view.Tip, regular, 13, Body, TextAlignmentOptions.TopLeft);
            view.Tip.textWrappingMode = TextWrappingModes.Normal;
            FitText(view.Tip, 12);
            view.Tip.text = "Upgrade the Restaurant for more seats.";

            var button = (RectTransform)view.ClaimButton.transform;
            Remove(content, "ClaimButtonShadow");
            button.SetAsLastSibling();
            const int buttonHeight = 53;
            Place(button, 340, 423, 280, buttonHeight);
            var buttonImage = Paint(button, null, Color.white);
            buttonImage.raycastTarget = true;
            view.ClaimButton.targetGraphic = buttonImage;
            var claimIcon = Node(button, "CelebrationIcon");
            Place(claimIcon, 23, 12, 29, 29);
            Paint(claimIcon, icons["ClaimRewards"], Color.white).preserveAspect = true;
            Label(button, "Label", "CLAIM REWARDS", bold, 22, MenuStyle.Ink, 52, 0, 204, buttonHeight,
                TextAlignmentOptions.Midline);
            MenuStyle.StyleGradientButton(view.ClaimButton, true, buttonHeight, 18, 22);

            if (!PrefabUtility.SaveAsPrefabAsset(root, PrefabPath))
                throw new InvalidOperationException("Could not save the Wave Complete prefab.");

            void PlaceDivider(Transform section, string nodeName, int y)
            {
                var divider = Node(section, nodeName);
                Place(divider, 0, y, 324, 1);
                Paint(divider, null, Divider);
            }

            void Metric(TextMeshProUGUI value, string labelName, string label, int x)
            {
                var tile = (RectTransform)value.transform.parent;
                Place(tile, x, 35, 156, 59);
                RemoveImage(tile);
                Place(value.transform, 0, 0, 156, 34);
                StyleText(value, bold, 26, Ink);
                FitText(value, 20);
                Label(tile, labelName, label, regular, 14, Body, 0, 35, 156, 22);
            }

            void Reward(string name, string label, string sample, int x)
            {
                var row = (RectTransform)rewards.Find(name);
                Place(row, x, 30, 108, 65);
                RemoveImage(row);
                var item = row.GetComponent<RewardItemView>();
                SetIcon(item.Icon, icons[name]);
                Place(item.Icon.transform, 42, 0, 24, 24);
                Place(item.Amount.transform, 0, 24, 108, 24);
                StyleText(item.Amount, bold, 20, Ink, TextAlignmentOptions.Midline);
                FitText(item.Amount, 16);
                item.Amount.text = sample;
                Label(row, "RewardName", label, regular, 12, Body, 0, 48, 108, 17, TextAlignmentOptions.Midline);
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static T Load<T>(string path) where T : UnityEngine.Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (!asset)
            throw new InvalidOperationException("Missing Wave Complete UI asset: " + path);
        return asset;
    }

    private static RectTransform Node(Transform parent, string name)
    {
        var existing = parent.Find(name);
        if (existing)
            return (RectTransform)existing;
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.gameObject.layer = parent.gameObject.layer;
        return rect;
    }

    private static void Remove(Transform parent, string name)
    {
        var child = parent.Find(name);
        if (child)
            UnityEngine.Object.DestroyImmediate(child.gameObject);
    }

    private static void RemoveImage(Transform target)
    {
        var image = target.GetComponent<Image>();
        if (image)
            UnityEngine.Object.DestroyImmediate(image);
    }

    private static Image Paint(RectTransform rect, Sprite sprite, Color color, float sliceScale = 0)
    {
        var image = rect.GetComponent<Image>() ?? rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.type = sliceScale > 0 ? Image.Type.Sliced : Image.Type.Simple;
        image.pixelsPerUnitMultiplier = sliceScale > 0 ? sliceScale : 1f;
        image.preserveAspect = false;
        image.raycastTarget = false;
        return image;
    }

    private static void SetIcon(Image image, Sprite sprite)
    {
        image.sprite = sprite;
        image.color = Color.white;
        image.type = Image.Type.Simple;
        image.preserveAspect = true;
        image.raycastTarget = false;
    }

    private static TextMeshProUGUI Label(Transform parent, string name, string value, TMP_FontAsset font, int size,
        Color color, int x, int y, int width, int height, TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
    {
        var rect = Node(parent, name);
        Place(rect, x, y, width, height);
        var label = rect.GetComponent<TextMeshProUGUI>() ?? rect.gameObject.AddComponent<TextMeshProUGUI>();
        StyleText(label, font, size, color, alignment);
        FitText(label, Mathf.CeilToInt(size * .8f));
        label.text = value;
        return label;
    }

    private static void StyleText(TextMeshProUGUI label, TMP_FontAsset font, int size, Color color,
        TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
    {
        label.font = font;
        label.fontSharedMaterial = font.material;
        label.fontStyle = FontStyles.Normal;
        label.fontSize = size;
        label.color = color;
        label.alignment = alignment;
        label.margin = Vector4.zero;
        label.characterSpacing = 0;
        label.enableAutoSizing = false;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;
    }

    private static void FitText(TextMeshProUGUI label, int minimum)
    {
        label.enableAutoSizing = true;
        label.fontSizeMin = minimum;
        label.fontSizeMax = label.fontSize;
    }

    private static void Move(Transform target, Transform parent, int x, int y, int width, int height)
    {
        if (target.parent != parent)
            target.SetParent(parent, false);
        Place(target, x, y, width, height);
    }

    private static void Place(Transform target, int x, int y, int width, int height)
    {
        var rect = (RectTransform)target;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}
