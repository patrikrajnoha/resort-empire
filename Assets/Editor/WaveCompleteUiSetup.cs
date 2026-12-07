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
            // Tall enough for a per-service breakdown, the guest review and a tip while still
            // leaving a margin on 16:9 to 21:9 Android landscape screens (540 reference height).
            content.sizeDelta = new Vector2(720, 482);
            content.GetComponent<DesignStage>().ReferenceSize = new Vector2(960, 540);
            root.transform.Find("Background").GetComponent<Image>().color = MenuStyle.ModalShade;

            var frame = Node(content, "ResultCard");
            Stretch(frame);
            var frameImage = Paint(frame, rounded, MenuStyle.DeepOcean, 1.1f);
            MenuStyle.StyleModalCard(frameImage, rounded);
            frameImage.raycastTarget = false;
            frame.SetAsFirstSibling();

            var hero = Node(content, "RatingBanner");
            Place(hero, 24, 18, 672, 88);
            Paint(hero, rounded, LagoonBorder, 1.1f);
            hero.SetSiblingIndex(1);
            var heroFace = Node(hero, "Face");
            Place(heroFace, 1, 1, 670, 86);
            Paint(heroFace, rounded, LagoonSurface, 1.15f);
            heroFace.SetAsFirstSibling();

            var emblem = content.Find("ResortEmblem") ?? hero.Find("ResortEmblem");
            Move(emblem, hero, 14, 8, 72, 72);
            SetIcon(emblem.GetComponent<Image>(), WaveArt("resort-emblem"));
            Move(view.Heading.transform, hero, 100, 18, 318, 52);
            StyleText(view.Heading, bold, 30, MenuStyle.Cream);
            FitText(view.Heading, 23);
            view.Heading.text = "WAVE 1 COMPLETE!";

            var ratingDivider = Node(hero, "RatingDivider");
            Place(ratingDivider, 426, 14, 1, 60);
            Paint(ratingDivider, null, MenuStyle.DividerColor);
            var ratingLabel = Label(hero, "RatingLabel", "GUEST RATING", semibold, 12, LagoonText,
                444, 6, 204, 20, TextAlignmentOptions.Midline);
            ratingLabel.characterSpacing = 6;

            var rating = view.Stars;
            Move(rating.transform, hero, 449, 26, 196, 36);
            rating.Filled = WaveArt("rating-star");
            rating.Empty = WaveArt("rating-empty");
            for (var index = 0; index < rating.Stars.Length; index++)
            {
                var star = rating.Stars[index];
                Place(star.transform, index * 40, 0, 36, 36);
                star.preserveAspect = true;
                star.raycastTarget = false;
            }
            rating.SetRating(rating.Rating);

            var perfect = view.PerfectStayBadge.transform;
            Move(perfect, hero, 482, 65, 130, 18);
            Paint((RectTransform)perfect, rounded, new Color32(255, 232, 169, 255), 2f);
            Remove(perfect, "Fill");
            Remove(perfect, "LeftStar");
            Remove(perfect, "RightStar");
            Label(perfect, "Label", "PERFECT STAY", bold, 11, Ink, 0, 0, 130, 18, TextAlignmentOptions.Midline);

            var performance = (RectTransform)content.Find("PerformancePanel");
            Place(performance, 28, 118, 364, 246);
            Remove(performance, "Fill");
            RemoveImage(performance);
            Label(performance, "Title", "PERFORMANCE", bold, 17, MenuStyle.Cream, 0, 0, 364, 24);

            Metric(view.Served, "ServedLabel", "Guests served", 0,
                new Color32(248, 229, 193, 255), Ink);
            Metric(view.Satisfaction, "SatisfactionLabel", "Wave satisfaction", 188,
                new Color32(223, 239, 224, 255), LagoonInk);

            var feedbackDivider = Node(performance, "FeedbackDivider");
            Place(feedbackDivider, 0, 98, 364, 1);
            Paint(feedbackDivider, null, MenuStyle.DividerColor);

            // One row per service that had guests: Reception, Restaurant, Beach Bar, Pool, Bungalows.
            var list = Node(performance, "ServicesList");
            Place(list, 0, 106, 364, 140);
            view.Services = new ServiceResultRowView[5];
            for (var index = 0; index < view.Services.Length; index++)
                view.Services[index] = ServiceRow(list, index);
            view.NeedIcons = new[]
            {
                Load<Sprite>(Art + "UI/WaveNeeds/Icons/Rooms.png"),
                Load<Sprite>(Art + "UI/WaveNeeds/Icons/Drinks.png"),
                Load<Sprite>(Art + "UI/WaveNeeds/Icons/Food.png"),
                Load<Sprite>(Art + "UI/WaveNeeds/Icons/Relax.png"),
                Load<Sprite>(Art + "UI/WaveNeeds/Icons/OceanView.png")
            };

            var columnsDivider = Node(content, "ColumnsDivider");
            Place(columnsDivider, 406, 122, 1, 240);
            Paint(columnsDivider, null, MenuStyle.DividerColor);

            var rewards = (RectTransform)content.Find("RewardsPanel");
            Place(rewards, 421, 118, 271, 246);
            Remove(rewards, "Fill");
            RemoveImage(rewards);
            Label(rewards, "Title", "REWARDS EARNED", bold, 17, MenuStyle.Cream, 0, 0, 271, 24);
            Reward("Coins", "Coins", "+270", "CoinsCard/CoinStack.png", 30, new Color32(253, 237, 203, 255), Ink);
            Reward("Energy", "Energy", "+3", "EnergyCard/EnergyBolt.png", 72, new Color32(223, 239, 224, 255), LagoonInk);
            Reward("ResortValue", "Resort Value", "+5", "ResortValueCard/ResortStar.png", 114, new Color32(253, 237, 203, 255), Ink);

            // A guest quote that reflects the wave's best or worst moment.
            var review = Node(rewards, "GuestReview");
            Place(review, 0, 162, 271, 84);
            Paint(review, rounded, LagoonSurface, 1.6f);
            var positiveIcon = (content.Find("PerformancePanel/PositiveIcon") ?? review.Find("PositiveIcon")).GetComponent<Image>();
            Move(positiveIcon.transform, review, 10, 8, 20, 20);
            SetIcon(positiveIcon, Load<Sprite>(Art + "UI/WaveComplete/Icons/HappyGuests.png"));
            var reviewTitle = Label(review, "ReviewTitle", "GUEST REVIEW", semibold, 12, LagoonText, 38, 8, 222, 20);
            reviewTitle.characterSpacing = 4;
            Move(view.Feedback.transform, review, 12, 32, 247, 46);
            StyleText(view.Feedback, regular, 14, MenuStyle.Cream);
            view.Feedback.fontStyle = FontStyles.Italic;
            view.Feedback.textWrappingMode = TextWrappingModes.Normal;
            view.Feedback.alignment = TextAlignmentOptions.TopLeft;
            FitText(view.Feedback, 11);
            view.Feedback.text = "\u201CThe Restaurant was packed. We waited ages.\u201D";

            // The main queue and one concrete recommendation for the next wave.
            var tipStrip = Node(content, "TipStrip");
            Place(tipStrip, 28, 370, 664, 40);
            var warningIcon = (content.Find("PerformancePanel/WarningIcon") ?? tipStrip.Find("WarningIcon")).GetComponent<Image>();
            Move(warningIcon.transform, tipStrip, 0, 8, 24, 24);
            SetIcon(warningIcon, Load<Sprite>(Art + "UI/WaveComplete/Icons/GuestQueue.png"));
            var warning = (content.Find("PerformancePanel/Warning") ?? tipStrip.Find("Warning")).GetComponent<TextMeshProUGUI>();
            // Warning above, tip below, each across the full width so neither text shrinks.
            Move(warning.transform, tipStrip, 32, 0, 632, 20);
            StyleText(warning, semibold, 15, MenuStyle.Gold);
            FitText(warning, 12);
            warning.text = "Restaurant ran out of seats";
            var tip = Label(tipStrip, "Tip", "<b>Tip:</b> Upgrade the Restaurant for more seats.", regular, 14, LagoonText, 32, 20, 632, 20);
            tip.richText = true;
            view.Tip = tip;

            var button = (RectTransform)view.ClaimButton.transform;
            const int buttonWidth = 300;
            const int buttonHeight = 48;
            Place(button, 210, 418, buttonWidth, buttonHeight);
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
                Place(tile, x, 30, width, 60);
                Paint(tile, rounded, fill, 1.65f);
                Move(value.transform, tile, 12, 3, width - 24, 34);
                StyleText(value, bold, 27, valueColor);
                FitText(value, 20);
                var caption = performance.Find(labelName) ?? tile.Find(labelName);
                Move(caption, tile, 12, 36, width - 24, 20);
                var captionText = caption.GetComponent<TextMeshProUGUI>();
                StyleText(captionText, semibold, 13, valueColor);
                FitText(captionText, 11);
                captionText.text = label;
            }

            void Reward(string name, string label, string sample, string iconPath, int y, Color fill, Color color)
            {
                var row = (RectTransform)rewards.Find(name);
                Place(row, 0, y, 271, 38);
                Paint(row, rounded, fill, 1.8f);
                var item = row.GetComponent<RewardItemView>();
                SetIcon(item.Icon, Load<Sprite>(Art + "UI/HomeIsland/" + iconPath));
                Place(item.Icon.transform, 9, 4, 30, 30);
                Label(row, "RewardName", label, semibold, 15, color, 48, 0, 109, 38);
                Place(item.Amount.transform, 157, 0, 101, 38);
                StyleText(item.Amount, bold, 23, color, TextAlignmentOptions.MidlineRight);
                FitText(item.Amount, 13);
                item.Amount.text = sample;
            }

            ServiceResultRowView ServiceRow(RectTransform parent, int index)
            {
                var row = Node(parent, "Service" + index);
                Place(row, 0, index * 28, 364, 26);
                if (!row.TryGetComponent<ServiceResultRowView>(out var rowView))
                    rowView = row.gameObject.AddComponent<ServiceResultRowView>();
                var highlight = Node(row, "Highlight");
                Stretch(highlight);
                rowView.Highlight = Paint(highlight, rounded, new Color32(255, 196, 180, 46), 2.4f);
                var icon = Node(row, "Icon");
                Place(icon, 6, 3, 20, 20);
                if (!icon.TryGetComponent<Image>(out var iconImage))
                    iconImage = icon.gameObject.AddComponent<Image>();
                rowView.Icon = iconImage;
                SetIcon(rowView.Icon, Load<Sprite>(Art + "UI/WaveNeeds/Icons/Rooms.png"));
                rowView.Name = Label(row, "Name", "Reception", semibold, 14, MenuStyle.Cream, 32, 0, 104, 26);
                rowView.Detail = Label(row, "Detail", "12 guests, avg wait 2s", regular, 12, LagoonText, 138, 0, 134, 26);
                var chip = Node(row, "StatusChip");
                Place(chip, 278, 3, 84, 20);
                rowView.StatusChip = Paint(chip, rounded, new Color32(203, 236, 212, 255), 2.6f);
                rowView.Status = Label(chip, "Status", "GREAT", bold, 11, LagoonInk, 0, 0, 84, 20, TextAlignmentOptions.Midline);
                return rowView;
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
