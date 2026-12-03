using ResortEmpire.Gameplay.Integration;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace ResortEmpire.EditorTools
{
    internal static class SaveSlotOverlayInstaller
    {
        private static readonly Color Ink = new Color(.22f, .31f, .27f);
        private static readonly Color Sand = new Color(.87f, .82f, .70f);
        private static readonly Color Green = new Color(.08f, .55f, .45f);
        private static readonly Color Shade = new Color(.02f, .12f, .14f, .65f);
        private const string Art = "Assets/_ResortEmpire/Art/";
        private const string PrefabPath = "Assets/_ResortEmpire/Prefabs/UI/SaveManagerPopup.prefab";
        private const string PanelPath = "Assets/_ResortEmpire/Art/Shared/UI/Surfaces/tropical-panel.png";
        private const string ButtonPath = "Assets/_ResortEmpire/Art/UI/HomeIsland/Buttons/start-wave-button-v2.png";
        private const string FontPath = "Assets/_ResortEmpire/Art/Shared/Fonts/rubik/TextMeshPro/Rubik-Regular SDF.asset";

        [MenuItem("Resort Empire/Save Slots/Update Overlay Layout")]
        public static void UpdateOverlayLayout()
        {
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                var frame = Load<Sprite>(PanelPath);
                var rounded = Load<Sprite>(Art + "Shared/WorldAndUI/UI/ImplementedScreens/RoundedPanel.png");
                var regular = Load<TMP_FontAsset>(FontPath);
                var bold = Load<TMP_FontAsset>(Art + "Shared/Fonts/rubik/TextMeshPro/Rubik-Bold SDF.asset");
                var panel = (RectTransform)root.transform.Find("SaveSlotsPanel");
                Place(panel, 0, 0, 1360, 840);
                Paint(panel, frame, Color.white);
                root.transform.Find("SaveSlotsBackdrop").GetComponent<Image>().color = Shade;
                Label(panel, "Title", "SAVE MANAGER", bold, 56, Ink, 0, 332, 870, 76);
                Wrap(Label(panel, "Message", "Choose a slot to manage.", regular, 29, Ink, 0, -117, 1100, 70), 23);
                var coins = Load<Sprite>(Art + "UI/HomeIsland/CoinsCard/CoinStack.png");
                var value = Load<Sprite>(Art + "UI/HomeIsland/ResortValueCard/ResortStar.png");
                for (var slot = 1; slot <= SaveSlotStorage.SlotCount; slot++)
                {
                    var face = Face(panel, "Slot" + slot, rounded, SaveSlotOverlayController.UnselectedSlotColor,
                        0, 226 - (slot - 1) * 112, 1150, 104, 1150, 100);
                    Fit(Label(face, "SlotTitle", "SLOT " + slot, bold, 31, Ink, -391, 20, 286, 43, TextAlignmentOptions.MidlineLeft), 24);
                    Fit(Label(face, "State", "Empty Slot", regular, 24, Ink, -365, -22, 338, 37, TextAlignmentOptions.MidlineLeft), 17);
                    Icon(face, "CoinsIcon", coins, -146, 0);
                    Fit(Label(face, "WaveAndCoins", "", regular, 25, Ink, -39, 0, 172, 46, TextAlignmentOptions.MidlineLeft), 16);
                    Icon(face, "ValueIcon", value, 80, 0);
                    Fit(Label(face, "Value", "", regular, 25, Ink, 224, 0, 248, 46, TextAlignmentOptions.MidlineLeft), 17);
                    Fit(Label(face, "SavedAt", "", regular, 24, Ink, 447, 0, 182, 72, TextAlignmentOptions.MidlineRight), 18);
                }

                Action("Back", "BACK", Sand, Ink, -459, -247);
                Action("Delete", "DELETE", Sand, Ink, -153, -247);
                Action("Load", "LOAD", Green, Color.white, 153, -247);
                Action("NewGame", "NEW GAME", Sand, Ink, 459, -247);
                Label(Face(panel, "CloseX", rounded, Sand, 565, 329, 112, 100, 68, 68),
                    "Label", "X", bold, 32, Ink, 0, 0, 60, 68);
                panel.Find("SaveActive").gameObject.SetActive(false);

                var shade = Node(panel, "ConfirmationShade");
                shade.anchorMin = Vector2.zero;
                shade.anchorMax = Vector2.one;
                shade.offsetMin = shade.offsetMax = Vector2.zero;
                Paint(shade, frame, new Color(.10f, .16f, .15f, .50f));
                var card = Node(panel, "ConfirmationCard");
                Place(card, 0, 0, 860, 510);
                Paint(card, frame, Color.white);
                Icon(card, "Alert", Load<Sprite>(Art + "Shared/UI/Icons/alert.png"), 0, 167);
                Label(card, "DialogTitle", "NEW GAME", bold, 46, Ink, 0, 98, 680, 64);
                Wrap(Label(card, "DialogMessage", "", regular, 30, Ink, 0, 10, 660, 108), 24);
                Action("Cancel", "CANCEL", Sand, Ink, -165, -130);
                Action("Confirm", "CONFIRM", Green, Color.white, 165, -130);
                shade.SetAsLastSibling();
                card.SetAsLastSibling();
                panel.Find("Cancel").SetAsLastSibling();
                panel.Find("Confirm").SetAsLastSibling();
                foreach (var name in new[] { "ConfirmationShade", "ConfirmationCard", "Cancel", "Confirm" })
                    panel.Find(name).gameObject.SetActive(false);
                panel.gameObject.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);

                void Action(string name, string title, Color fill, Color text, int x, int y)
                {
                    var face = Face(panel, name, rounded, fill, x, y, 284, 168, 246, 94);
                    Label(face, "Label", title, bold, 32, text, 0, 0, 226, 94);
                }
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private static RectTransform Face(Transform panel, string name, Sprite sprite, Color fill,
            int x, int y, int width, int height, int faceWidth, int faceHeight)
        {
            var rect = (RectTransform)panel.Find(name);
            var button = rect.GetComponent<Button>();
            foreach (var old in rect.GetComponentsInChildren<TextMeshProUGUI>(true))
                if (old.transform.parent == rect) Destroy(old.gameObject);
            Place(rect, x, y, width, height);
            var hit = Paint(rect, null, Color.clear);
            hit.raycastTarget = true;
            hit.canvasRenderer.cullTransparentMesh = false;
            var face = Node(rect, "Face");
            Place(face, 0, 0, faceWidth, faceHeight);
            button.targetGraphic = Paint(face, sprite, fill, Image.Type.Sliced);
            var colors = button.colors;
            colors.normalColor = colors.highlightedColor = colors.selectedColor = Color.white;
            colors.pressedColor = new Color(.82f, .88f, .82f);
            colors.disabledColor = new Color(.6f, .6f, .6f, .7f);
            button.colors = colors;
            return face;
        }

        private static void Destroy(GameObject target) => Object.DestroyImmediate(target);
        private static void Icon(Transform parent, string name, Sprite sprite, int x, int y)
        {
            var rect = Node(parent, name);
            Place(rect, x, y, 34, 34);
            Paint(rect, sprite, Color.white).preserveAspect = true;
        }

        private static void Wrap(TextMeshProUGUI label, float min)
        {
            label.textWrappingMode = TextWrappingModes.Normal;
            Fit(label, min);
        }

        private static void Fit(TextMeshProUGUI label, float min)
        {
            label.enableAutoSizing = true;
            label.fontSizeMin = min;
            label.fontSizeMax = label.fontSize;
        }

        private static TextMeshProUGUI Label(Transform parent, string name, string content, TMP_FontAsset font,
            int size, Color ink, int x, int y, int width, int height, TextAlignmentOptions alignment = TextAlignmentOptions.Midline)
        {
            var rect = Node(parent, name);
            Place(rect, x, y, width, height);
            var label = rect.GetComponent<TextMeshProUGUI>() ?? rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.fontStyle = FontStyles.Normal;
            label.fontSize = size;
            label.text = content;
            label.color = ink;
            label.alignment = alignment;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = false;
            return label;
        }

        private static RectTransform Node(Transform parent, string name)
        {
            if (parent.Find(name) is RectTransform existing) return existing;
            var node = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            node.transform.SetParent(parent, false);
            return (RectTransform)node.transform;
        }

        private static void Place(RectTransform rect, int x, int y, int width, int height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static Image Paint(RectTransform rect, Sprite sprite, Color tint, Image.Type type = Image.Type.Simple)
        {
            var image = rect.GetComponent<Image>() ?? rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = tint;
            image.type = type;
            image.raycastTarget = false;
            return image;
        }

        private static T Load<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new System.InvalidOperationException("Missing UI asset: " + path);

        [MenuItem("Resort Empire/Save Slots/Create Overlay Prefab")]
        private static void CreateOverlayPrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
            {
                var root = new GameObject("SaveManagerPopup", typeof(RectTransform));
                var rect = root.GetComponent<RectTransform>();
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;

                var controller = root.AddComponent<SaveSlotOverlayController>();
                controller.Configure(
                    AssetDatabase.LoadAssetAtPath<Sprite>(PanelPath),
                    AssetDatabase.LoadAssetAtPath<Sprite>(ButtonPath),
                    AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath));
                controller.BuildPrefabContents();
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Object.DestroyImmediate(root);
            }
            UpdateOverlayLayout();
            AssetDatabase.SaveAssets();
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Debug.Log("Updated the Save Manager popup prefab.", Selection.activeObject);
        }
    }
}
