using ResortEmpire.Gameplay.Integration;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static ResortEmpire.EditorTools.MainMenuSceneSetup;

namespace ResortEmpire.EditorTools
{
    internal static class SaveSlotOverlayInstaller
    {
        private static readonly Color DeleteTint = new Color32(255, 222, 209, 255);
        private const string Art = "Assets/_ResortEmpire/Art/";
        private const string PrefabPath = "Assets/_ResortEmpire/Prefabs/UI/SaveManagerPopup.prefab";
        private const string RoundedPath = Art + "Shared/WorldAndUI/UI/ImplementedScreens/RoundedPanel.png";
        private const string ButtonPath = "Assets/_ResortEmpire/Art/UI/HomeIsland/Buttons/start-wave-button-v2.png";
        private const string FontPath = "Assets/_ResortEmpire/Art/Shared/Fonts/rubik/TextMeshPro/Rubik-Regular SDF.asset";

        [MenuItem("Resort Empire/Save Slots/Update Overlay Layout")]
        public static void UpdateOverlayLayout()
        {
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                var rounded = Load<Sprite>(RoundedPath);
                var regular = Load<TMP_FontAsset>(FontPath);
                var bold = Load<TMP_FontAsset>(Art + "Shared/Fonts/rubik/TextMeshPro/Rubik-Bold SDF.asset");
                var panel = (RectTransform)root.transform.Find("SaveSlotsPanel");
                Place(panel, 0, 0, 1420, 856);
                StyleModalCard(Paint(panel, rounded, DeepOcean, Image.Type.Sliced), rounded);
                root.transform.Find("SaveSlotsBackdrop").GetComponent<Image>().color = ModalShade;
                Fit(Label(panel, "Title", "SAVE MANAGER", bold, 56, Cream, -234, 338, 780, 78, TextAlignmentOptions.MidlineLeft), 40);
                Divider(panel, "TitleDivider", 1260, 270);
                Wrap(Label(panel, "Message", "Choose a slot to manage.", regular, 31, Surf, 0, -209, 1236, 70,
                    TextAlignmentOptions.MidlineLeft), 25);
                Divider(panel, "ActionDivider", 1260, -253);
                var coins = Load<Sprite>(Art + "UI/HomeIsland/CoinsCard/CoinStack.png");
                var value = Load<Sprite>(Art + "UI/HomeIsland/ResortValueCard/ResortStar.png");
                for (var slot = 1; slot <= SaveSlotStorage.SlotCount; slot++)
                {
                    var face = Face(panel, "Slot" + slot, rounded, SaveSlotOverlayController.UnselectedSlotColor,
                        0, 192 - (slot - 1) * 144, 1260, 130, 1260, 128);
                    Fit(Label(face, "SlotTitle", "SLOT " + slot, bold, 35, Ink, -409, 23, 366, 47, TextAlignmentOptions.MidlineLeft), 27);
                    Wrap(Label(face, "State", "Empty Slot", regular, 25, Ink, -392, -29, 400, 54, TextAlignmentOptions.MidlineLeft), 20);
                    Icon(face, "CoinsIcon", coins, -151, 0, 42);
                    Fit(Label(face, "WaveAndCoins", "", regular, 28, Ink, -29, 0, 178, 84, TextAlignmentOptions.MidlineLeft), 21);
                    Icon(face, "ValueIcon", value, 100, 0, 42);
                    Fit(Label(face, "Value", "", regular, 28, Ink, 249, 0, 240, 84, TextAlignmentOptions.MidlineLeft), 21);
                    Fit(Label(face, "SavedAt", "", regular, 25, Ink, 480, 0, 220, 82, TextAlignmentOptions.MidlineRight), 22);
                }

                Action("Back", "BACK", -496, -332);
                Action("Delete", "DELETE", -248, -332, tint: DeleteTint);
                Action("Load", "LOAD", 0, -332, primary: true);
                Action("NewGame", "NEW GAME", 248, -332);
                Action("RestoreCloud", "RESTORE CLOUD", 496, -332, tint: Surf);
                Label(Face(panel, "CloseX", rounded, Surf, 571, 339, 110, 108, 76, 76),
                    "Label", "×", bold, 48, Ink, 0, 0, 72, 76);
                panel.Find("SaveActive").gameObject.SetActive(false);

                var shade = Node(panel, "ConfirmationShade");
                shade.anchorMin = Vector2.zero;
                shade.anchorMax = Vector2.one;
                shade.offsetMin = shade.offsetMax = Vector2.zero;
                Paint(shade, rounded, ModalShade, Image.Type.Sliced).raycastTarget = true;
                var card = Node(panel, "ConfirmationCard");
                Place(card, 0, 0, 900, 560);
                StyleModalCard(Paint(card, rounded, DeepOcean, Image.Type.Sliced), rounded);
                BuildWarningBadge(card, new Vector2(-344, 164));
                Fit(Label(card, "DialogTitle", "NEW GAME", bold, 54, Cream, 50, 164, 655, 86,
                    TextAlignmentOptions.MidlineLeft), 36);
                Wrap(Label(card, "DialogMessage", "", regular, 36, Surf, 0, 20, 762, 170,
                    TextAlignmentOptions.MidlineLeft), 26);
                Divider(card, "ActionDivider", 762, -87);
                Action("Cancel", "CANCEL", -188, -179, 365, 356, 112);
                Action("Confirm", "CONFIRM", 188, -179, 365, 356, 112, primary: true);
                shade.SetAsLastSibling();
                card.SetAsLastSibling();
                panel.Find("Cancel").SetAsLastSibling();
                panel.Find("Confirm").SetAsLastSibling();
                foreach (var name in new[] { "ConfirmationShade", "ConfirmationCard", "Cancel", "Confirm" })
                    panel.Find(name).gameObject.SetActive(false);
                panel.gameObject.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);

                void Action(string name, string title, int x, int y, int width = 232, int faceWidth = 214,
                    int faceHeight = 102, bool primary = false, Color? tint = null)
                {
                    var face = Face(panel, name, rounded, Color.white, x, y, width, 146, faceWidth, faceHeight);
                    Label(face, "Label", title, bold, 30, Ink, 0, 0, faceWidth - 16, faceHeight);
                    StyleGradientButton(face.parent.GetComponent<Button>(), primary, faceHeight, 24, 30, tint);
                }
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private static RectTransform Face(Transform panel, string name, Sprite sprite, Color fill,
            int x, int y, int width, int height, int faceWidth, int faceHeight)
        {
            var rect = Node(panel, name);
            var button = rect.GetComponent<Button>() ?? rect.gameObject.AddComponent<Button>();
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
        private static void Icon(Transform parent, string name, Sprite sprite, int x, int y, int size)
        {
            var rect = Node(parent, name);
            Place(rect, x, y, size, size);
            Paint(rect, sprite, Color.white).preserveAspect = true;
        }

        private static void Divider(Transform parent, string name, int width, int y)
        {
            var rect = Node(parent, name);
            Place(rect, 0, y, width, 2);
            Paint(rect, null, DividerColor);
        }

        private static void Wrap(TextMeshProUGUI label, float min)
        {
            label.textWrappingMode = TextWrappingModes.Normal;
            Fit(label, min);
        }

        private static void Fit(TextMeshProUGUI label, float min)
        {
            var max = label.fontSize;
            label.enableAutoSizing = true;
            label.fontSizeMin = min;
            label.fontSizeMax = max;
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
                    AssetDatabase.LoadAssetAtPath<Sprite>(RoundedPath),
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
