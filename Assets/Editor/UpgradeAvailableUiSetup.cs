using System.Linq;
using ResortEmpire.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Applies the New Area Available-inspired S5 art to the prefab and the scene-owned copy.</summary>
public static class UpgradeAvailableUiSetup
{
    private const string Art = "Assets/_ResortEmpire/Art/UI/UpgradeAvailableRefresh/";
    private const string PrefabPath = "Assets/_ResortEmpire/Prefabs/UI/UpgradeSuggestionPanel.prefab";
    private const string ScenePath = "Assets/_ResortEmpire/Scenes/Resort.unity";
    private const string FontPath = "Assets/_ResortEmpire/Art/Shared/Fonts/rubik/TextMeshPro/";
    private static readonly Color Ink = new Color(.32f, .16f, .07f);
    private static readonly Color Muted = new Color(.36f, .40f, .44f);

    [MenuItem("Resort Empire/UI/Apply Upgrade Available Style")]
    public static void Apply()
    {
        var prefab = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Style(prefab);
            PrefabUtility.SaveAsPrefabAsset(prefab, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(prefab); }

        var scene = SceneManager.GetSceneByPath(ScenePath);
        var opened = !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        try
        {
            var instance = scene.GetRootGameObjects()
                .SelectMany(x => x.GetComponentsInChildren<Transform>(true))
                .FirstOrDefault(x => x.name == "UpgradeSuggestionPanel");
            if (instance == null) throw new System.InvalidOperationException("Scene upgrade panel not found.");
            Style(instance.gameObject);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
        finally
        {
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
        AssetDatabase.SaveAssets();
    }

    public static void Style(GameObject root)
    {
        var modal = Find(root, "Modal") as RectTransform;
        if (!modal) throw new System.InvalidOperationException("Upgrade Modal not found.");
        modal.anchorMin = modal.anchorMax = modal.pivot = new Vector2(.5f, .5f);
        modal.anchoredPosition = Vector2.zero;
        modal.sizeDelta = new Vector2(900, 630);
        modal.localScale = Vector3.one;
        var fit = modal.GetComponent<DesignStage>();
        if (!fit) fit = modal.gameObject.AddComponent<DesignStage>();
        fit.ReferenceSize = new Vector2(1280, 820);
        SetImage(modal.GetComponent<Image>(), Sprite("Panel"));

        Find(root, "IslandDim").GetComponent<Image>().color = new Color(.02f, .12f, .14f, .68f);
        var regular = Font("Rubik-Regular SDF.asset");
        var semibold = Font("Rubik-Semibold SDF.asset");
        var bold = Font("Rubik-Bold SDF.asset");
        foreach (var label in modal.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            label.font = regular;
            label.fontStyle = FontStyles.Normal;
            label.enableAutoSizing = false;
            label.color = Ink;
            label.verticalAlignment = VerticalAlignmentOptions.Middle;
            label.raycastTarget = false;
        }

        var emblem = ImageNode(modal, "UpgradeEmblem", Sprite("UpgradeMark"));
        Place(emblem.transform, 64, 25, 96, 96);
        emblem.transform.SetSiblingIndex(1);
        Text(Find(root, "Title"), "UPGRADE AVAILABLE!", 34, bold, Ink,
            TextAlignmentOptions.MidlineLeft, 180, 43, 660, 56);

        var card = Find(root, "SuggestionCard");
        Place(card, 60, 130, 780, 158);
        SetImage(card.GetComponent<Image>(), Sprite("BuildingCard"));
        var iconBack = card.Find("IconBackground");
        Place(iconBack, 20, 23, 112, 112);
        SetImage(iconBack.GetComponent<Image>(), Sprite("Food"));
        var icon = card.Find("RestaurantIcon").GetComponent<Image>();
        Place(icon.transform, 20, 23, 112, 112);
        icon.sprite = Sprite("Food");
        icon.color = Color.white;
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        iconBack.gameObject.SetActive(false);
        Text(card.Find("BuildingName"), "Restaurant", 32, bold, Ink,
            TextAlignmentOptions.MidlineLeft, 160, 31, 560, 46);
        Text(card.Find("Description"), "More seats shorten the queue!", 24, regular, Muted,
            TextAlignmentOptions.MidlineLeft, 160, 81, 560, 42);

        var capacity = ImageNode(modal, "CapacityBackground", Sprite("CapacityStrip"));
        Place(capacity.transform, 60, 311, 780, 88);
        capacity.transform.SetAsFirstSibling();
        Text(Find(root, "CapacityLabel"), "Food Capacity", 27, regular, Ink,
            TextAlignmentOptions.MidlineLeft, 90, 330, 440, 50);
        Text(Find(root, "CapacityValue"), "6 -> <color=#0BAF75>9</color>", 33, bold, Ink,
            TextAlignmentOptions.MidlineRight, 570, 330, 240, 50);

        foreach (var name in new[] { "QualityLabel", "QualityValue", "ResortValueIcon", "ResortValueReward", "CostIcon" })
        {
            var old = Find(root, name);
            if (old) old.gameObject.SetActive(false);
        }
        var costBack = ImageNode(modal, "CostBackground", Sprite("CostStrip"));
        Place(costBack.transform, 205, 427, 490, 68);
        costBack.transform.SetAsFirstSibling();
        var costLabel = Find(root, "CostLabel");
        if (!costLabel) costLabel = NewText(modal, "CostLabel");
        Text(costLabel, "UPGRADE COST", 23, semibold, Ink,
            TextAlignmentOptions.MidlineLeft, 229, 440, 205, 43);
        var coin = ImageNode(modal, "CostCoin", Sprite("Coin"));
        Place(coin.transform, 446, 436, 50, 50);
        Text(Find(root, "CostValue"), "200", 31, bold, Ink,
            TextAlignmentOptions.MidlineLeft, 513, 438, 160, 46);

        SetButton(root, "LaterButton", "LaterButton", "LATER", 180, 520, 180, 72,
            semibold, Ink);
        SetButton(root, "UpgradeNowButton", "UpgradeButton", "UPGRADE NOW", 380, 520, 350, 72,
            bold, Color.white);

        var art = root.GetComponent<UpgradeSuggestionArt>();
        if (!art) art = root.AddComponent<UpgradeSuggestionArt>();
        art.ServiceIcons = new[] { Sprite("Rooms"), Sprite("Drinks"), Sprite("Food"),
            Sprite("Relax"), Sprite("OceanView") };
    }

    private static void SetButton(GameObject root, string name, string sprite, string caption,
        float x, float y, float width, float height, TMP_FontAsset font, Color color)
    {
        var node = Find(root, name);
        Place(node, x, y, width, height);
        var image = node.GetComponent<Image>();
        SetImage(image, Sprite(sprite));
        image.raycastTarget = true;
        var button = node.GetComponent<UnityEngine.UI.Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.normalColor = colors.highlightedColor = Color.white;
        colors.pressedColor = new Color(.9f, .85f, .79f);
        colors.disabledColor = new Color(.65f, .65f, .65f, .7f);
        button.colors = colors;
        var label = node.Find("Label").GetComponent<TextMeshProUGUI>();
        label.text = caption;
        label.font = font;
        label.fontSize = 26;
        label.fontStyle = FontStyles.Normal;
        label.color = color;
        label.alignment = TextAlignmentOptions.Midline;
        label.margin = Vector4.zero;
        label.raycastTarget = false;
        var rect = label.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static void Text(Transform node, string value, float size, TMP_FontAsset font,
        Color color, TextAlignmentOptions alignment, float x, float y, float width, float height)
    {
        Place(node, x, y, width, height);
        var label = node.GetComponent<TextMeshProUGUI>();
        label.text = value;
        label.font = font;
        label.fontSize = size;
        label.color = color;
        label.alignment = alignment;
        label.margin = Vector4.zero;
    }

    private static Transform NewText(Transform parent, string name)
    {
        var node = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        node.transform.SetParent(parent, false);
        return node.transform;
    }

    private static Image ImageNode(Transform parent, string name, Sprite sprite)
    {
        var node = parent.Find(name);
        if (!node)
        {
            node = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).transform;
            node.SetParent(parent, false);
        }
        var image = node.GetComponent<Image>();
        SetImage(image, sprite);
        image.raycastTarget = false;
        return image;
    }

    private static void SetImage(Image image, Sprite sprite)
    {
        image.sprite = sprite;
        image.type = Image.Type.Simple;
        image.color = Color.white;
        image.preserveAspect = false;
    }

    private static TMP_FontAsset Font(string name) =>
        AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath + name);

    private static Sprite Sprite(string name) =>
        AssetDatabase.LoadAssetAtPath<Sprite>(Art + name + ".png");

    private static Transform Find(GameObject root, string name) =>
        root.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == name);

    private static void Place(Transform target, float x, float y, float width, float height)
    {
        var rect = (RectTransform)target;
        rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
        rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }
}
