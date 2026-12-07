using System;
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
    private static readonly Color Ink = MenuStyle.Ink;
    private static readonly Color LagoonInk = new Color32(29, 82, 72, 255);
    private static readonly Color LagoonBorder = new Color32(67, 117, 124, 255);
    private static readonly Color LagoonSurface = new Color32(20, 66, 83, 255);
    private static readonly Color LagoonText = new Color32(198, 239, 218, 255);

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
            var view = root.GetComponent<ResultsView>();
            var content = (RectTransform)root.transform.Find("Content");
            content.sizeDelta = new Vector2(720, 406);
            content.GetComponent<DesignStage>().ReferenceSize = new Vector2(960, 540);
            root.transform.Find("Background").GetComponent<Image>().color = MenuStyle.ModalShade;

            var frame = Node(content, "ResultCard");
            Stretch(frame);
            var frameImage = Paint(frame, rounded, MenuStyle.DeepOcean, 1.1f);
            MenuStyle.StyleModalCard(frameImage, rounded);
            frameImage.raycastTarget = false;
            frame.SetAsFirstSibling();

            var hero = Node(content, "RatingBanner");
            Place(hero, 24, 22, 672, 104);
            Paint(hero, rounded, LagoonBorder, 1.1f);
            hero.SetSiblingIndex(1);
            var heroFace = Node(hero, "Face");
            Place(heroFace, 1, 1, 670, 102);
            Paint(heroFace, rounded, LagoonSurface, 1.15f);
            heroFace.SetAsFirstSibling();

            var emblem = content.Find("ResortEmblem") ?? hero.Find("ResortEmblem");
            Move(emblem, hero, 16, 11, 82, 82);
            SetIcon(emblem.GetComponent<Image>(), WaveArt("resort-emblem"));
            Move(view.Heading.transform, hero, 108, 25, 318, 53);
            StyleText(view.Heading, bold, 30, MenuStyle.Cream);
            FitText(view.Heading, 23);
            view.Heading.text = "WAVE 1 COMPLETE!";

            var ratingDivider = Node(hero, "RatingDivider");
            Place(ratingDivider, 426, 20, 1, 63);
            Paint(ratingDivider, null, MenuStyle.DividerColor);
            var ratingLabel = Label(hero, "RatingLabel", "GUEST RATING", semibold, 12, LagoonText,
                444, 10, 204, 21, TextAlignmentOptions.Midline);
            ratingLabel.characterSpacing = 6;

            var rating = view.Stars;
            Move(rating.transform, hero, 447, 32, 199, 38);
            rating.Filled = WaveArt("rating-star");
            rating.Empty = WaveArt("rating-empty");
            for (var index = 0; index < rating.Stars.Length; index++)
            {
                var star = rating.Stars[index];
                Place(star.transform, index * 40, 0, 38, 38);
                star.preserveAspect = true;
                star.raycastTarget = false;
            }
            rating.SetRating(rating.Rating);

            var perfect = view.PerfectStayBadge.transform;
            Move(perfect, hero, 481, 74, 130, 20);
            Paint((RectTransform)perfect, rounded, new Color32(255, 232, 169, 255), 2f);
            Remove(perfect, "Fill");
            Remove(perfect, "LeftStar");
            Remove(perfect, "RightStar");
            Label(perfect, "Label", "PERFECT STAY", bold, 11, Ink, 0, 0, 130, 20, TextAlignmentOptions.Midline);

            var performance = (RectTransform)content.Find("PerformancePanel");
            Place(performance, 28, 140, 364, 178);
            Remove(performance, "Fill");
            RemoveImage(performance);
            Label(performance, "Title", "PERFORMANCE", bold, 17, MenuStyle.Cream, 0, 0, 364, 24);

            Metric(view.Served, "ServedLabel", "Guests served", 0,
                new Color32(248, 229, 193, 255), Ink);
            Metric(view.Satisfaction, "SatisfactionLabel", "Avg. satisfaction", 188,
                new Color32(223, 239, 224, 255), LagoonInk);

            var feedbackDivider = Node(performance, "FeedbackDivider");
            Place(feedbackDivider, 0, 102, 364, 1);
            Paint(feedbackDivider, null, MenuStyle.DividerColor);
            var positiveIcon = performance.Find("PositiveIcon").GetComponent<Image>();
            Place(positiveIcon.transform, 1, 109, 24, 24);
            SetIcon(positiveIcon, Load<Sprite>(Art + "UI/WaveComplete/Icons/HappyGuests.png"));
            Place(view.Feedback.transform, 32, 106, 332, 31);
            StyleText(view.Feedback, regular, 15, LagoonText);
            FitText(view.Feedback, 13);

            var warningIcon = performance.Find("WarningIcon").GetComponent<Image>();
            Place(warningIcon.transform, 1, 145, 24, 24);
            SetIcon(warningIcon, Load<Sprite>(Art + "UI/WaveComplete/Icons/GuestQueue.png"));
            var warning = performance.Find("Warning").GetComponent<TextMeshProUGUI>();
            Place(warning.transform, 32, 137, 332, 40);
            StyleText(warning, regular, 15, MenuStyle.Gold);
            FitText(warning, 13);
            warning.textWrappingMode = TextWrappingModes.Normal;

            var columnsDivider = Node(content, "ColumnsDivider");
            Place(columnsDivider, 406, 144, 1, 171);
            Paint(columnsDivider, null, MenuStyle.DividerColor);

            var rewards = (RectTransform)content.Find("RewardsPanel");
            Place(rewards, 421, 140, 271, 178);
            Remove(rewards, "Fill");
            RemoveImage(rewards);
            Label(rewards, "Title", "REWARDS EARNED", bold, 17, MenuStyle.Cream, 0, 0, 271, 24);
            Reward("Coins", "Coins", "+270", "CoinsCard/CoinStack.png", 30, new Color32(253, 237, 203, 255), Ink);
            Reward("Energy", "Energy", "+3", "EnergyCard/EnergyBolt.png", 79, new Color32(223, 239, 224, 255), LagoonInk);
            Reward("ResortValue", "Resort Value", "+5", "ResortValueCard/ResortStar.png", 128, new Color32(253, 237, 203, 255), Ink);

            var button = (RectTransform)view.ClaimButton.transform;
            const int buttonWidth = 300;
            const int buttonHeight = 56;
            Place(button, 210, 330, buttonWidth, buttonHeight);
            Remove(button, "Fill");
            Remove(button, "CelebrationIcon");
            var buttonImage = Paint(button, null, Color.white);
            buttonImage.raycastTarget = true;
            view.ClaimButton.targetGraphic = buttonImage;
            Label(button, "Label", "COLLECT REWARDS", bold, 22, Ink, 16, 0, buttonWidth - 32, buttonHeight,
                TextAlignmentOptions.Midline);
            MenuStyle.StyleGradientButton(view.ClaimButton, true, buttonHeight, 17, 22);

            var confetti = (RectTransform)content.Find("Confetti");
            Stretch(confetti);
            confetti.SetAsLastSibling();
            var celebration = root.GetComponent<WaveCompleteCelebration>();
            celebration.ParticleCount = 24;
            celebration.ConfettiSprite = WaveArt("confetti");

            if (!PrefabUtility.SaveAsPrefabAsset(root, PrefabPath))
                throw new InvalidOperationException("Could not save the Wave Complete prefab.");

            void Metric(TextMeshProUGUI value, string labelName, string label, int x, Color fill, Color valueColor)
            {
                const int width = 176;
                var tile = Node(performance, value.name + "Tile");
                Place(tile, x, 30, width, 64);
                Paint(tile, rounded, fill, 1.65f);
                Move(value.transform, tile, 12, 4, width - 24, 36);
                StyleText(value, bold, 28, valueColor);
                FitText(value, 20);
                var caption = performance.Find(labelName) ?? tile.Find(labelName);
                Move(caption, tile, 12, 39, width - 24, 20);
                var captionText = caption.GetComponent<TextMeshProUGUI>();
                StyleText(captionText, semibold, 13, valueColor);
                FitText(captionText, 11);
                captionText.text = label;
            }

            void Reward(string name, string label, string sample, string iconPath, int y, Color fill, Color color)
            {
                var row = (RectTransform)rewards.Find(name);
                Place(row, 0, y, 271, 44);
                Paint(row, rounded, fill, 1.8f);
                var item = row.GetComponent<RewardItemView>();
                SetIcon(item.Icon, Load<Sprite>(Art + "UI/HomeIsland/" + iconPath));
                Place(item.Icon.transform, 10, 6, 32, 32);
                Label(row, "RewardName", label, semibold, 15, color, 51, 0, 106, 44);
                Place(item.Amount.transform, 157, 0, 101, 44);
                StyleText(item.Amount, bold, 23, color, TextAlignmentOptions.MidlineRight);
                FitText(item.Amount, 13);
                item.Amount.text = sample;
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static Sprite WaveArt(string name) => ResortArtCatalog.LoadSprite("WaveComplete", name);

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
