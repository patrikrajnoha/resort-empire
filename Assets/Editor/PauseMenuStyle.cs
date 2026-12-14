using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static ResortEmpire.EditorTools.MainMenuSceneSetup;

namespace ResortEmpire.EditorTools
{
    internal static class PauseMenuStyle
    {
        private const string PrefabPath = "Assets/_ResortEmpire/Prefabs/UI/PauseOverlay.prefab";
        private const float PauseButtonHeight = 122;

        [MenuItem("Resort Empire/UI/Apply Pause Menu Style")]
        private static void ApplyStyle()
        {
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                var rounded = Load<Sprite>(RoundedPath);
                root.GetComponent<Image>().color = ModalShade;
                var pause = root.transform.Find("SafeArea/PausePanel");
                var settings = root.transform.Find("SafeArea/SettingsPanel");
                StyleModalCard(pause.GetComponent<Image>(), rounded);
                StyleModalCard(settings.GetComponent<Image>(), rounded);

                var pauseRect = (RectTransform)pause;
                pauseRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 640);
                var layout = pause.GetComponent<VerticalLayoutGroup>();
                layout.padding = new RectOffset(40, 40, 28, 36);
                layout.spacing = 14;
                StyleLabel(pause, "PauseTitle", Cream, 34, 54).text = "GAME PAUSED";
                var warning = pause.Find("WarningText").GetComponent<TextMeshProUGUI>();
                warning.color = Gold;
                warning.enableAutoSizing = true;
                warning.fontSizeMin = 22;
                warning.fontSizeMax = 28;
                warning.GetComponent<LayoutElement>().preferredHeight = 88;
                StylePauseButton(pause, "ResumeButton", "RESUME", primary: true);
                StylePauseButton(pause, "SettingsButton", "SETTINGS", primary: false);
                StylePauseButton(pause, "MainMenuButton", "MAIN MENU", primary: false);

                StyleLabel(settings, "SettingsTitle", Cream, 40, 56).text = "SETTINGS";
                foreach (var name in new[] { "MusicLabel", "SfxLabel", "LanguageLabel" })
                    StyleLabel(settings, name, Surf, 26, 34);
                foreach (var name in new[] { "HowToPlayButton", "BackButton", "DeveloperModeButton" })
                    StyleGradientButton(settings.Find(name).GetComponent<Button>(), false, 88, 23, 33);
                var language = settings.Find("LanguageDropdown").GetComponent<TMP_Dropdown>();
                StyleGradientFace(language.GetComponent<Image>(), false, 82);
                language.captionText.color = language.itemText.color = Ink;
                UseSingleLineAutoSize((TextMeshProUGUI)language.captionText, 24, 34);
                UseSingleLineAutoSize((TextMeshProUGUI)language.itemText, 24, 34);

                LayoutRebuilder.ForceRebuildLayoutImmediate(pauseRect);
                if (!PrefabUtility.SaveAsPrefabAsset(root, PrefabPath))
                    throw new System.InvalidOperationException("Could not save the Pause Menu prefab.");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private static void StylePauseButton(Transform panel, string name, string caption, bool primary)
        {
            var button = panel.Find(name).GetComponent<Button>();
            button.GetComponent<LayoutElement>().preferredHeight = PauseButtonHeight;
            button.GetComponentInChildren<TextMeshProUGUI>(true).text = caption;
            StyleGradientButton(button, primary, PauseButtonHeight, 28, 40);
        }

        private static TextMeshProUGUI StyleLabel(Transform panel, string name, Color color, float min, float max)
        {
            var label = panel.Find(name).GetComponent<TextMeshProUGUI>();
            label.color = color;
            UseSingleLineAutoSize(label, min, max);
            return label;
        }
    }
}
