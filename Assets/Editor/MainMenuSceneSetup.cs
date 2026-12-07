using System.Linq;
using ResortEmpire.Gameplay.Integration;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace ResortEmpire.EditorTools
{
    /// <summary>
    /// Builds the Main Menu canvas and scene, adds the S1 MENU button and puts Main Menu first in Build Settings.
    /// </summary>
    public static class MainMenuSceneSetup
    {
        public const string ScenePath = "Assets/_ResortEmpire/Scenes/MainMenu.unity";
        public const string GameplayScenePath = "Assets/_ResortEmpire/Scenes/Resort.unity";
        private const string HomeIslandPrefabPath = "Assets/_ResortEmpire/Prefabs/UI/HomeIslandView.prefab";
        private const string MenuPrefabPath = "Assets/_ResortEmpire/Prefabs/UI/MainMenuCanvas.prefab";
        private const string CharacterMessagesPrefabPath = "Assets/_ResortEmpire/Prefabs/UI/CharacterMessageNotification.prefab";
        private const string EconomyPath = "Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset";
        private const string BackdropPath = "Assets/_ResortEmpire/Art/UI/MainMenu/resort-arrival-daylight.png";
        private const string LogoPath = "Assets/_ResortEmpire/Art/UI/MainMenu/resort-empire-wordmark.png";
        private const string CompanyLogoPath = "Assets/_ResortEmpire/Art/UI/MainMenu/company-logo.png";
        private const string SettingsGearPath = "Assets/_ResortEmpire/Art/UI/MainMenu/settings-gear.png";
        private const string PrimaryPlayFacePath = "Assets/_ResortEmpire/Art/UI/MainMenu/primary-play-button.png";
        private const string SecondaryPlayFacePath = "Assets/_ResortEmpire/Art/UI/MainMenu/secondary-play-button.png";
        private const string HudMenuButtonPath = "Assets/_ResortEmpire/Art/UI/HomeIsland/Buttons/menu-button-v2.png";
        internal const string RoundedPath = "Assets/_ResortEmpire/Art/Shared/WorldAndUI/UI/ImplementedScreens/RoundedPanel.png";
        private const string AlertPath = "Assets/_ResortEmpire/Art/Shared/UI/Icons/alert.png";
        private const string BoldFontPath = "Assets/_ResortEmpire/Art/Shared/Fonts/rubik/TextMeshPro/Rubik-Bold SDF.asset";
        private const string RegularFontPath = "Assets/_ResortEmpire/Art/Shared/Fonts/rubik/TextMeshPro/Rubik-Regular SDF.asset";

        private static readonly Vector2 ReferenceResolution = new Vector2(2340, 1080);
        // 48 dp on a 360 dp tall 720p phone, where the canvas is scaled by 0.6.
        private const float TouchHeight = 165;
        private const float PlayButtonWidth = 560;
        private const float PlayButtonHeight = 140;
        internal static readonly Color Ink = new Color32(20, 45, 70, 255);
        internal static readonly Color DeepOcean = new Color32(11, 42, 75, 255);
        internal static readonly Color Cream = new Color32(255, 246, 220, 255);
        internal static readonly Color Gold = new Color32(255, 223, 156, 255);
        internal static readonly Color Surf = new Color32(204, 235, 255, 255);
        internal static readonly Color ActionOrange = new Color32(255, 146, 65, 255);
        internal static readonly Color DividerColor = new Color32(105, 155, 190, 130);
        internal static readonly Color ModalShade = new Color32(5, 23, 46, 187);

        [MenuItem("Resort Empire/UI/Build Main Menu Scene")]
        public static void BuildAll()
        {
            BuildMainMenuScene();
            AddMenuButtonToHomeIsland();
            PutMainMenuFirstInBuildSettings();
            AssetDatabase.SaveAssets();
            Debug.Log("Main Menu scene, S1 MENU button and Build Settings are ready.");
        }

        public static void BuildMainMenuScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camera = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
            camera.tag = "MainCamera";
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = DeepOcean;

            var events = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            events.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();

            var canvas = new GameObject("MainMenuCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = ReferenceResolution;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = .5f;
            var root = canvas.transform;

            var backdrop = Picture("ResortArrival", root, null);
            Anchor(backdrop, new Vector2(.5f, .5f), new Vector2(.5f, .5f), new Vector2(.5f, .5f), new Vector2(0, -46), Vector2.zero);
            backdrop.gameObject.AddComponent<BackdropEnvelopeFitter>();
            var boatArtwork = Node("BoatArtBounds", backdrop);
            // Normalized bounds of the boat in the menu backdrop sprite.
            Anchor(boatArtwork, new Vector2(.68f, .08f), new Vector2(.91f, .405f), Vector2.one * .5f,
                Vector2.zero, Vector2.zero);

            var safeArea = Node("SafeArea", root);
            Stretch(safeArea);
            safeArea.gameObject.AddComponent<ScreenSafeAreaFitter>();

            var panel = Node("MenuPanel", safeArea);
            var panelAnchor = new Vector2(.058f, .5f);
            Anchor(panel, panelAnchor, panelAnchor, new Vector2(0, .5f), Vector2.zero, new Vector2(560, 920));
            var logo = Picture("ResortEmpireLogo", panel, Load<Sprite>(LogoPath));
            logo.GetComponent<Image>().preserveAspect = true;
            Center(logo, new Vector2(560, 392), new Vector2(0, 245));

            var primaryFace = MakePlaySlot("PrimaryAction", panel, new Vector2(0, -115), PlayButtonWidth);
            var secondaryFace = MakePlaySlot("SecondaryAction", panel, new Vector2(0, -282), PlayButtonWidth);
            var newGameButton = MakePlayButton("NewGameButton", "NEW GAME", primaryFace);
            var continueButton = MakePlayButton("ContinueButton", "CONTINUE", secondaryFace);
            continueButton.interactable = false;

            var continueDetail = Text("ContinueDetail", panel, "No saved resort yet", Regular, 31, Cream);
            continueDetail.alignment = TextAlignmentOptions.Midline;

            var messageRow = Node("MessageRow", panel);
            var alert = Picture("AlertIcon", messageRow, Load<Sprite>(AlertPath));
            Anchor(alert, new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(0, 0), new Vector2(44, 44));
            var message = Text("Message", messageRow, "", Regular, 29, Gold);
            message.alignment = TextAlignmentOptions.MidlineLeft;
            Anchor(message.transform, Vector2.zero, Vector2.one, new Vector2(.5f, .5f), new Vector2(30, 0), new Vector2(-60, 0));
            messageRow.gameObject.SetActive(false);

            var loading = Text("LoadingIndicator", panel, "LOADING YOUR RESORT...", Bold, 30, Gold);
            loading.alignment = TextAlignmentOptions.Midline;
            Center(loading.transform, new Vector2(560, 48), new Vector2(0, -435));
            loading.gameObject.SetActive(false);

            var companyLogo = Picture("CompanyLogo", safeArea, Load<Sprite>(CompanyLogoPath));
            Anchor(companyLogo, Vector2.zero, Vector2.zero, Vector2.zero,
                new Vector2(44, 32), new Vector2(76, 80));
            var logoMask = companyLogo.gameObject.AddComponent<Mask>();
            logoMask.showMaskGraphic = false;
            var whiteLogo = Node("WhiteLogo", companyLogo).gameObject.AddComponent<Image>();
            whiteLogo.color = Color.white;
            whiteLogo.raycastTarget = false;
            Stretch(whiteLogo.transform);

            var settingsAction = Node("SettingsAction", safeArea);
            Anchor(settingsAction, Vector2.one, Vector2.one, Vector2.one,
                new Vector2(-58, -18), new Vector2(270, TouchHeight));
            var settingsSprite = Load<Sprite>(RoundedPath);
            var settingsFace = Picture("Face", settingsAction, null).GetComponent<Image>();
            var settingsButton = MakePlayButton("SettingsButton", "SETTINGS", settingsFace);
            var settingsLabel = settingsButton.GetComponentInChildren<TextMeshProUGUI>();
            Center(settingsLabel.transform, new Vector2(178, 72), new Vector2(35, 0));
            var settingsGear = Picture("GearIcon", settingsButton.transform, Load<Sprite>(SettingsGearPath));
            Center(settingsGear, new Vector2(48, 48), new Vector2(-92, 0));

            var characterMessages = PrefabUtility.InstantiatePrefab(Load<GameObject>(CharacterMessagesPrefabPath), safeArea) as GameObject;

            var settingsOverlay = Node("SettingsOverlay", safeArea);
            Stretch(settingsOverlay);
            var settingsDim = settingsOverlay.gameObject.AddComponent<Image>();
            settingsDim.color = ModalShade;
            settingsDim.raycastTarget = true;
            var settingsPanel = Node("SettingsPanel", settingsOverlay);
            Center(settingsPanel, new Vector2(820, 620), Vector2.zero);
            StyleModalCard(settingsPanel.gameObject.AddComponent<Image>(), settingsSprite);
            var settingsTitle = Text("Title", settingsPanel, "SETTINGS", Bold, 58, Cream);
            Center(settingsTitle.transform, new Vector2(700, 86), new Vector2(0, 202));
            var settingsDescription = Text("Description", settingsPanel, "Manage your resort saves", Regular, 32, Surf);
            Center(settingsDescription.transform, new Vector2(700, 54), new Vector2(0, 128));
            var settingsDivider = Node("Divider", settingsPanel).gameObject.AddComponent<Image>();
            settingsDivider.color = DividerColor;
            settingsDivider.raycastTarget = false;
            Center(settingsDivider.transform, new Vector2(690, 2), new Vector2(0, 76));
            var saveFilesFace = MakePlaySlot("SaveFilesAction", settingsPanel, new Vector2(0, -22), 560);
            var saveFilesButton = MakePlayButton("SaveFilesButton", "SAVE FILES", saveFilesFace);
            var settingsBackFace = MakePlaySlot("SettingsBackAction", settingsPanel, new Vector2(0, -186), 320);
            var settingsCloseButton = MakePlayButton("SettingsCloseButton", "BACK", settingsBackFace);
            settingsOverlay.gameObject.SetActive(false);

            var dialog = Node("NewGameConfirmation", safeArea);
            Stretch(dialog);
            var dim = dialog.gameObject.AddComponent<Image>();
            dim.color = ModalShade;
            dim.raycastTarget = true;
            var dialogPanel = Node("Dialog", dialog);
            Center(dialogPanel, new Vector2(900, 560), Vector2.zero);
            var dialogImage = dialogPanel.gameObject.AddComponent<Image>();
            StyleModalCard(dialogImage, Load<Sprite>(RoundedPath));
            BuildWarningBadge(dialogPanel, new Vector2(-344, 164));
            var dialogTitle = Text("Title", dialogPanel, "NEW GAME", Bold, 54, Cream);
            dialogTitle.alignment = TextAlignmentOptions.MidlineLeft;
            Center(dialogTitle.transform, new Vector2(655, 86), new Vector2(50, 164));
            var dialogText = Text("Message", dialogPanel, "Your current resort will be replaced.\nThis cannot be undone.", Regular, 36, Surf);
            dialogText.alignment = TextAlignmentOptions.MidlineLeft;
            Center(dialogText.transform, new Vector2(762, 170), new Vector2(0, 20));
            dialogText.enableAutoSizing = true;
            dialogText.fontSizeMin = 28;
            dialogText.fontSizeMax = 36;
            var dialogDivider = Node("ActionDivider", dialogPanel);
            Center(dialogDivider, new Vector2(762, 2), new Vector2(0, -87));
            var dividerImage = dialogDivider.gameObject.AddComponent<Image>();
            dividerImage.color = DividerColor;
            dividerImage.raycastTarget = false;
            var cancel = MakeButton("CancelButton", dialogPanel, Load<Sprite>(RoundedPath), Image.Type.Sliced, Cream, new Vector2(347, 108));
            Center(cancel.transform, new Vector2(365, TouchHeight), new Vector2(-197, -179));
            Fill(Text("Label", cancel.transform.Find("Face"), "CANCEL", Bold, 32, Ink).transform, Vector2.zero, Vector2.one);
            var confirm = MakeButton("ConfirmButton", dialogPanel, Load<Sprite>(RoundedPath), Image.Type.Sliced, ActionOrange, new Vector2(347, 108));
            Center(confirm.transform, new Vector2(365, TouchHeight), new Vector2(197, -179));
            Fill(Text("Label", confirm.transform.Find("Face"), "START NEW", Bold, 32, Ink).transform, Vector2.zero, Vector2.one);
            dialog.gameObject.SetActive(false);

            var controller = canvas.AddComponent<MainMenuController>();
            var serialized = new SerializedObject(controller);
            serialized.FindProperty("economy").objectReferenceValue = Load<ResortEconomyConfig>(EconomyPath);
            serialized.FindProperty("continueButton").objectReferenceValue = continueButton;
            serialized.FindProperty("continueDetail").objectReferenceValue = continueDetail;
            serialized.FindProperty("newGameButton").objectReferenceValue = newGameButton;
            serialized.FindProperty("saveFilesButton").objectReferenceValue = saveFilesButton;
            serialized.FindProperty("settingsButton").objectReferenceValue = settingsButton;
            serialized.FindProperty("settingsOverlay").objectReferenceValue = settingsOverlay.gameObject;
            serialized.FindProperty("settingsCloseButton").objectReferenceValue = settingsCloseButton;
            serialized.FindProperty("primaryPlayFace").objectReferenceValue = primaryFace;
            serialized.FindProperty("secondaryPlayFace").objectReferenceValue = secondaryFace;
            serialized.FindProperty("messageRow").objectReferenceValue = messageRow.gameObject;
            serialized.FindProperty("messageText").objectReferenceValue = message;
            serialized.FindProperty("loadingIndicator").objectReferenceValue = loading.gameObject;
            serialized.FindProperty("confirmationDialog").objectReferenceValue = dialog.gameObject;
            serialized.FindProperty("confirmationText").objectReferenceValue = dialogText;
            serialized.FindProperty("confirmButton").objectReferenceValue = confirm;
            serialized.FindProperty("cancelButton").objectReferenceValue = cancel;
            serialized.FindProperty("saveManagerPrefab").objectReferenceValue =
                Load<GameObject>("Assets/_ResortEmpire/Prefabs/UI/SaveManagerPopup.prefab").GetComponent<SaveSlotOverlayController>();
            serialized.FindProperty("saveManagerHost").objectReferenceValue = safeArea;
            serialized.FindProperty("characterMessages").objectReferenceValue = characterMessages.GetComponent<CharacterMessageNotification>();
            serialized.FindProperty("characterMessageArtwork").objectReferenceValue = boatArtwork;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            StyleMenu(controller);

            PrefabUtility.SaveAsPrefabAssetAndConnect(canvas, MenuPrefabPath, InteractionMode.AutomatedAction, out var saved);
            if (!saved || !EditorSceneManager.SaveScene(scene, ScenePath))
                throw new System.InvalidOperationException("Could not save the Main Menu canvas and scene.");
        }

        [MenuItem("Resort Empire/UI/Apply Main Menu Style")]
        public static void ApplyMenuStyle()
        {
            var canvas = PrefabUtility.LoadPrefabContents(MenuPrefabPath);
            try
            {
                StyleMenu(canvas.GetComponent<MainMenuController>());
                if (!PrefabUtility.SaveAsPrefabAsset(canvas, MenuPrefabPath))
                    throw new System.InvalidOperationException("Could not save the Main Menu canvas.");
            }
            finally { PrefabUtility.UnloadPrefabContents(canvas); }
        }

        private static void StyleMenu(MainMenuController menu)
        {
            var backdrop = menu.transform.Find("ResortArrival");
            var sprite = Load<Sprite>(BackdropPath);
            var image = backdrop.GetComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = false;
            var envelopeFitter = backdrop.GetComponent<BackdropEnvelopeFitter>();
            if (envelopeFitter != null) envelopeFitter.Refresh();
            var aspectFitter = backdrop.GetComponent<AspectRatioFitter>();
            if (aspectFitter != null) aspectFitter.aspectRatio = sprite.rect.width / sprite.rect.height;

            var shade = menu.transform.Find("LagoonShade");
            if (shade != null) Object.DestroyImmediate(shade.gameObject);

            var panel = menu.transform.Find("SafeArea/MenuPanel");
            var continueDetail = panel.Find("ContinueDetail").GetComponent<TextMeshProUGUI>();
            continueDetail.color = Cream;
            Center(continueDetail.transform, new Vector2(PlayButtonWidth, 42), new Vector2(0, -379));
            UseSingleLineAutoSize(continueDetail, 22, 31);
            var messageRow = panel.Find("MessageRow");
            Center(messageRow, new Vector2(PlayButtonWidth, 92), new Vector2(0, -448));
            var message = messageRow.Find("Message").GetComponent<TextMeshProUGUI>();
            message.color = Gold;
            message.fontSizeMin = 25;
            message.fontSizeMax = 29;
            message.enableAutoSizing = true;
            panel.Find("LoadingIndicator").GetComponent<TextMeshProUGUI>().color = Gold;

            StyleMenuButtons(menu);
        }

        private static void StyleMenuButtons(MainMenuController menu)
        {
            StylePlayButton(menu.NewGameButton, primary: true);
            StylePlayButton(menu.ContinueButton, primary: false);
            StyleAction(menu.SaveFilesButton, true, 560, 116, 40);
            StyleAction(menu.SettingsCloseButton, false, 320, 104, 34);
            StyleAction(menu.ConfirmButton, true, 356, 112, 34);
            StyleAction(menu.CancelButton, false, 356, 112, 34);
            Center(menu.CancelButton.transform, new Vector2(365, TouchHeight), new Vector2(-188, -179));
            Center(menu.ConfirmButton.transform, new Vector2(365, TouchHeight), new Vector2(188, -179));

            var settingsFace = (Image)menu.SettingsButton.targetGraphic;
            var teal = new Color32(30, 86, 82, 255);
            settingsFace.sprite = Load<Sprite>(RoundedPath);
            settingsFace.color = new Color32(202, 238, 222, 255);
            settingsFace.type = Image.Type.Sliced;
            settingsFace.pixelsPerUnitMultiplier = .7f;
            settingsFace.preserveAspect = false;
            Center(settingsFace.transform, new Vector2(268, 84), Vector2.zero);
            var outline = settingsFace.GetComponent<Outline>() ?? settingsFace.gameObject.AddComponent<Outline>();
            outline.effectColor = teal;
            outline.effectDistance = new Vector2(2, 2);
            menu.SettingsButton.transform.Find("GearIcon").GetComponent<Image>().color = teal;
            var settingsLabel = menu.SettingsButton.GetComponentInChildren<TextMeshProUGUI>(true);
            settingsLabel.color = Ink;
            UseSingleLineAutoSize(settingsLabel, 24, 31);

            var settingsPanel = menu.transform.Find("SafeArea/SettingsOverlay/SettingsPanel");
            UseSingleLineAutoSize(settingsPanel.Find("Title").GetComponent<TextMeshProUGUI>(), 40, 58);
            UseSingleLineAutoSize(settingsPanel.Find("Description").GetComponent<TextMeshProUGUI>(), 25, 32);
            var dialogTitle = menu.transform.Find("SafeArea/NewGameConfirmation/Dialog/Title").GetComponent<TextMeshProUGUI>();
            UseSingleLineAutoSize(dialogTitle, 36, 54);

            static void StyleAction(Button button, bool primary, float width, float height, float fontSize)
            {
                var face = (Image)button.targetGraphic;
                Center(face.transform, new Vector2(width, height), Vector2.zero);
                StyleGradientButton(button, primary, height, 24, fontSize);
            }
        }

        private static void StylePlayButton(Button button, bool primary)
        {
            Center(button.targetGraphic.transform, new Vector2(PlayButtonWidth, PlayButtonHeight), Vector2.zero);
            Center(button.GetComponentInChildren<TextMeshProUGUI>(true).transform,
                new Vector2(PlayButtonWidth - 64, PlayButtonHeight), Vector2.zero);
            StyleGradientButton(button, primary, PlayButtonHeight, 30, 42);
        }

        internal static void StyleGradientFace(Image face, bool primary, float height, Color? tint = null)
        {
            face.sprite = Load<Sprite>(primary ? PrimaryPlayFacePath : SecondaryPlayFacePath);
            face.color = tint ?? Color.white;
            face.type = Image.Type.Sliced;
            // Only slice the horizontal caps so the gradient spans the full face height.
            face.pixelsPerUnitMultiplier = face.sprite.rect.height / height;
            face.preserveAspect = false;
        }

        internal static void StyleGradientButton(Button button, bool primary, float height, float minFontSize, float maxFontSize,
            Color? tint = null)
        {
            var face = (Image)button.targetGraphic;
            if (face.TryGetComponent<Shadow>(out var shadow)) Object.DestroyImmediate(shadow);
            StyleGradientFace(face, primary, height, tint);

            var colors = button.colors;
            colors.normalColor = colors.highlightedColor = colors.selectedColor = Color.white;
            colors.pressedColor = new Color32(222, 222, 222, 255);
            colors.disabledColor = new Color32(211, 211, 211, 255);
            button.colors = colors;

            var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
            label.color = Ink;
            label.font = Bold;
            label.fontStyle = FontStyles.Normal;
            label.alignment = TextAlignmentOptions.Midline;
            UseSingleLineAutoSize(label, minFontSize, maxFontSize);
        }

        internal static void UseSingleLineAutoSize(TextMeshProUGUI label, float min, float max)
        {
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.fontSize = max;
            label.fontSizeMin = min;
            label.fontSizeMax = max;
            label.enableAutoSizing = true;
        }

        private static Image MakePlaySlot(string name, Transform parent, Vector2 position, float width)
        {
            var slot = Node(name, parent);
            Center(slot, new Vector2(width, TouchHeight), position);
            slot.gameObject.AddComponent<CanvasGroup>();
            return Picture("Face", slot, null).GetComponent<Image>();
        }

        private static Button MakePlayButton(string name, string caption, Image face)
        {
            var button = MakeButton(name, face.transform.parent, null, Image.Type.Simple, Color.clear);
            button.GetComponent<CanvasRenderer>().cullTransparentMesh = false;
            button.targetGraphic = face;
            Stretch(button.transform);
            var label = Text("Label", button.transform, caption, Bold, 34, Color.white);
            Fill(label.transform, Vector2.zero, Vector2.one);
            return button;
        }

        /// <summary>Adds the S1 MENU button next to Pause. It shows only between waves.</summary>
        public static void AddMenuButtonToHomeIsland()
        {
            var root = PrefabUtility.LoadPrefabContents(HomeIslandPrefabPath);
            try
            {
                var top = root.transform.Find("Top");
                var existing = top.Find("MainMenuButton");
                if (existing != null) Object.DestroyImmediate(existing.gameObject);

                var button = MakeButton("MainMenuButton", top, Load<Sprite>(HudMenuButtonPath),
                    Image.Type.Simple, Color.white, new Vector2(112, 112));
                button.image.preserveAspect = true;
                var rect = (RectTransform)button.transform;
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
                rect.anchoredPosition = new Vector2(146, 12);
                rect.sizeDelta = new Vector2(128, 144);
                button.gameObject.AddComponent<CanvasGroup>();
                button.gameObject.AddComponent<ReturnToMainMenuButton>();
                PrefabUtility.SaveAsPrefabAsset(root, HomeIslandPrefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        public static void PutMainMenuFirstInBuildSettings()
        {
            var others = EditorBuildSettings.scenes.Where(s => s.path != ScenePath && s.path != GameplayScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true), new EditorBuildSettingsScene(GameplayScenePath, true) }
                .Concat(others).ToArray();
        }

        private static TMP_FontAsset Bold => Load<TMP_FontAsset>(BoldFontPath);
        private static TMP_FontAsset Regular => Load<TMP_FontAsset>(RegularFontPath);

        internal static T Load<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null) throw new System.InvalidOperationException("Missing " + typeof(T).Name + ": " + path);
            return asset;
        }

        internal static void StyleModalCard(Image surface, Sprite rounded)
        {
            surface.sprite = rounded;
            surface.type = Image.Type.Sliced;
            surface.color = DeepOcean;
            surface.raycastTarget = true;
            var shadow = surface.GetComponent<Shadow>() ?? surface.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color32(0, 12, 27, 154);
            shadow.effectDistance = new Vector2(0, -9);
        }

        internal static void BuildWarningBadge(Transform parent, Vector2 position)
        {
            var badge = (RectTransform)parent.Find("Alert") ?? Node("Alert", parent);
            Center(badge, new Vector2(68, 68), position);
            var plate = badge.GetComponent<Image>() ?? badge.gameObject.AddComponent<Image>();
            plate.sprite = Load<Sprite>(RoundedPath);
            plate.type = Image.Type.Sliced;
            plate.preserveAspect = false;
            plate.color = Gold;
            plate.raycastTarget = false;
            var mark = badge.Find("Mark")?.GetComponent<TextMeshProUGUI>() ?? Text("Mark", badge, "!", Bold, 47, Ink);
            Stretch(mark.transform);
            UseSingleLineAutoSize(mark, 36, 47);
        }

        private static RectTransform Node(string name, Transform parent)
        {
            var node = new GameObject(name, typeof(RectTransform));
            node.layer = LayerMask.NameToLayer("UI");
            node.transform.SetParent(parent, false);
            return (RectTransform)node.transform;
        }

        private static Button MakeButton(string name, Transform parent, Sprite sprite, Image.Type type, Color color, Vector2? faceSize = null)
        {
            var node = Node(name, parent);
            var image = node.gameObject.AddComponent<Image>();
            image.raycastTarget = true;
            var face = image;
            if (faceSize.HasValue)
            {
                // A transparent tap area around a smaller face; a culled transparent mesh would not receive raycasts.
                image.color = Color.clear;
                node.GetComponent<CanvasRenderer>().cullTransparentMesh = false;
                face = Node("Face", node).gameObject.AddComponent<Image>();
                Center(face.transform, faceSize.Value, Vector2.zero);
                face.raycastTarget = false;
            }
            face.sprite = sprite;
            face.type = type;
            face.color = color;
            var button = node.gameObject.AddComponent<Button>();
            button.targetGraphic = face;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = Color.white;
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color(.82f, .88f, .82f);
            colors.disabledColor = new Color(.6f, .6f, .6f, .7f);
            button.colors = colors;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            return button;
        }

        private static TextMeshProUGUI Text(string name, Transform parent, string value, TMP_FontAsset font, float size, Color color)
        {
            var text = Node(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = size;
            text.color = color;
            text.text = value;
            text.alignment = TextAlignmentOptions.Midline;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.raycastTarget = false;
            return text;
        }

        private static RectTransform Picture(string name, Transform parent, Sprite sprite)
        {
            var image = Node(name, parent).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
            return image.rectTransform;
        }

        private static void Stretch(Transform target) => Anchor(target, Vector2.zero, Vector2.one, new Vector2(.5f, .5f), Vector2.zero, Vector2.zero);
        private static void Center(Transform target, Vector2 size, Vector2 position) =>
            Anchor(target, new Vector2(.5f, .5f), new Vector2(.5f, .5f), new Vector2(.5f, .5f), position, size);
        private static void Fill(Transform target, Vector2 min, Vector2 max) =>
            Anchor(target, min, max, new Vector2(.5f, .5f), Vector2.zero, Vector2.zero);

        private static void Anchor(Transform target, Vector2 min, Vector2 max, Vector2 pivot, Vector2 position, Vector2 size)
        {
            var rect = (RectTransform)target;
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }
    }
}
