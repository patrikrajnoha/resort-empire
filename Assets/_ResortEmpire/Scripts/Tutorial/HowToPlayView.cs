using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static ResortEmpire.UI.LearningUi;

namespace ResortEmpire.UI
{
    public sealed class HowToPlayView : MonoBehaviour
    {
        private static readonly (string Title, string Copy, SummerPose Pose, (int Icon, string Label)[] Examples)[] Pages =
        {
            ("Your Resort",
                "Welcome aboard! Tap the letter above a building to check your team. Your island begins with three services and two Workers.",
                SummerPose.Guidance, new[] { (7, "Your island"), (3, "Your Workers") }),
            ("Island HUD",
                "Tap an indicator on the island for help. Tap NEXT to see the forecast between waves. VIP visits are planned for later.",
                SummerPose.Guidance, new[] { (5, "Coins · build and upgrade"), (8, "Energy · speed up service"), (6, "Resort Value · progress") }),
            ("Guest Needs",
                "Tap NEXT to open the tablet in Forecast mode. Compare expected needs and tap a service to move Workers.",
                SummerPose.Guidance, new[] { (0, "Rooms · Reception"), (1, "Food · Restaurant"), (2, "Drinks · Beach Bar") }),
            ("Managing Workers",
                "Tap a building or its letter once to open Worker Allocation. Moving is free. The destination speeds up and the original building slows down.",
                SummerPose.Guidance, new[] { (3, "Move from here"), (1, "Faster service") }),
            ("Running a Wave",
                "Tap Start Wave when you're ready. Tap LIVE at the top right to open the tablet. The bars show how many needs you've served.",
                SummerPose.Guidance, new[] { (4, "Start Wave"), (0, "Live tablet") }),
            ("Queues and Bottlenecks",
                "A growing queue means guests are waiting. Move a Worker to help an unstaffed service. If a staffed building keeps filling up, add seats between waves.",
                SummerPose.Concern, new[] { (3, "Missing Worker"), (1, "Full service seats") }),
            ("Rewards and Resort Growth",
                "Claim the normal wave rewards after all guests have been served. Double-tap a building between waves to see its upgrade. Spend Coins on seats or new areas. Energy can speed up service during a wave.",
                SummerPose.Celebration, new[] { (5, "Coins"), (6, "Resort Value"), (7, "New areas") }),
        };

        private readonly Image[] dots = new Image[Pages.Length];
        private readonly RectTransform[] examples = new RectTransform[3];
        private readonly Image[] exampleIcons = new Image[3];
        private readonly TextMeshProUGUI[] exampleLabels = new TextMeshProUGUI[3];
        private LearningUi ui;
        private RectTransform root;
        private RectTransform panel;
        private RectTransform progressExample;
        private TextMeshProUGUI title;
        private Image captain;
        private Image parrot;
        private TextMeshProUGUI description;
        private Button previous;
        private Button next;
        private Button turnOffHints;
        private Action closeRequested;
        private Func<bool> turnOffHintsRequested;
        private int page;

        public bool IsOpen => root != null && root.gameObject.activeSelf;

        internal void Open(Action onClose, Func<bool> onTurnOffHints)
        {
            if (IsOpen) return;
            if (root == null) Build();
            closeRequested = onClose;
            turnOffHintsRequested = onTurnOffHints;
            turnOffHints.gameObject.SetActive(turnOffHintsRequested != null);
            root.gameObject.SetActive(true);
            panel.gameObject.SetActive(true);
            RenderPage(0);
            Layout();
        }

        internal void Close()
        {
            if (root != null) root.gameObject.SetActive(false);
            if (panel != null) panel.gameObject.SetActive(false);
            closeRequested = null;
            turnOffHintsRequested = null;
        }

        private void Build()
        {
            ui = GetComponent<LearningUi>();
            root = Rect(ui.SafeArea.parent, "How To Play");
            root.SetAsFirstSibling();
            Fill(root);
            var inputShield = root.gameObject.AddComponent<Image>();
            inputShield.color = Color.clear;
            inputShield.raycastTarget = true;

            // Share the same fitted area as the tutorial. The input shield covers the entire screen.
            panel = Rect(ui.SafeArea, "How To Play Guide");
            Fill(ui.Surface(panel, "Shadow", ShadowTint).rectTransform, 0, -12, 0, 12);
            Fill(ui.Surface(panel, "Paper", Cream).rectTransform);
            var header = ui.Surface(panel, "Guide header", Lagoon).rectTransform;
            header.anchorMin = new Vector2(0, 1);
            header.anchorMax = Vector2.one;
            header.offsetMin = new Vector2(20, -139);
            header.offsetMax = new Vector2(-20, -16);
            captain = ui.Icon(header, "Captain Summer portrait");
            Place(captain.rectTransform, Vector2.up, Vector2.up, 10, 0, 142, 123);
            parrot = ui.Icon(header, "Rio");
            ui.SetRio(parrot);
            Place(parrot.rectTransform, Vector2.up, Vector2.up, 112, -49, 69, 67);
            var guideTitle = ui.Label(header, "Guide title", "Captain Summer's Resort Guide", 39, Cream, true);
            guideTitle.enableAutoSizing = true;
            guideTitle.fontSizeMin = 26;
            guideTitle.fontSizeMax = 39;
            Fill(guideTitle.rectTransform, 198, 12, 208, 12);
            var close = ui.Action(panel, "CloseGuideButton", "CLOSE", () => closeRequested?.Invoke(), false);
            Place((RectTransform)close.transform, Vector2.one, Vector2.one, -44, -28, 180, 92);

            title = ui.Label(panel, "Page title", "", 64, Ink, true, TextAlignmentOptions.TopLeft);
            title.enableAutoSizing = true;
            title.fontSizeMin = 46;
            title.fontSizeMax = 64;
            title.rectTransform.anchorMin = new Vector2(0, 1);
            title.rectTransform.anchorMax = new Vector2(0.58f, 1);
            title.rectTransform.offsetMin = new Vector2(56, -326);
            title.rectTransform.offsetMax = new Vector2(-24, -144);
            description = ui.Label(panel, "Page text", "", 42, MutedInk, alignment: TextAlignmentOptions.TopLeft);
            description.enableAutoSizing = true;
            description.fontSizeMin = 32;
            description.fontSizeMax = 42;
            description.rectTransform.anchorMin = Vector2.zero;
            description.rectTransform.anchorMax = new Vector2(0.57f, 1);
            description.rectTransform.offsetMin = new Vector2(56, 135);
            description.rectTransform.offsetMax = new Vector2(-26, -339);

            var visual = Rect(panel, "Examples");
            visual.anchorMin = new Vector2(0.58f, 0);
            visual.anchorMax = Vector2.one;
            visual.offsetMin = new Vector2(0, 156);
            visual.offsetMax = new Vector2(-52, -157);
            Fill(ui.Surface(visual, "Mint", Mint).rectTransform);
            for (var i = 0; i < examples.Length; i++)
            {
                var row = Rect(visual, "Example " + (i + 1));
                row.anchorMin = new Vector2(0, 0.68f - i * 0.28f);
                row.anchorMax = new Vector2(1, 0.92f - i * 0.28f);
                row.offsetMin = new Vector2(23, 0);
                row.offsetMax = new Vector2(-23, 0);
                Fill(ui.Surface(row, "Tile", Cream).rectTransform);
                exampleIcons[i] = ui.Icon(row, "Icon");
                Place(exampleIcons[i].rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), 14, 0, 68, 68);
                exampleLabels[i] = ui.Label(row, "Label", "", 30, Ink, true);
                Fill(exampleLabels[i].rectTransform, 100, 0, 12, 0);
                examples[i] = row;
            }

            progressExample = Rect(visual, "Illustrative service progress");
            progressExample.anchorMin = new Vector2(0, 0.11f);
            progressExample.anchorMax = new Vector2(1, 0.31f);
            progressExample.offsetMin = new Vector2(32, 0);
            progressExample.offsetMax = new Vector2(-32, 0);
            Fill(ui.Label(progressExample, "Example served count", "SERVED 6 / 12", 27, Ink, true).rectTransform,
                0, 27, 0, 0);
            var track = ui.Surface(progressExample, "Track", Cream).rectTransform;
            track.anchorMin = Vector2.zero;
            track.anchorMax = Vector2.right;
            track.offsetMin = Vector2.zero;
            track.offsetMax = new Vector2(0, 22);
            var fill = ui.Surface(track, "Half served", Lagoon).rectTransform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0.5f, 1);
            fill.offsetMin = fill.offsetMax = Vector2.zero;

            previous = ui.Action(panel, "PreviousGuidePageButton", "PREVIOUS", () => RenderPage(page - 1), false);
            next = ui.Action(panel, "NextGuidePageButton", "NEXT", () => RenderPage(page + 1), true);
            Place((RectTransform)previous.transform, Vector2.zero, Vector2.zero, 54, 32, 230, 92);
            Place((RectTransform)next.transform, Vector2.right, Vector2.right, -54, 32, 230, 92);
            turnOffHints = ui.Action(panel, "TurnOffHintsButton", "TURN OFF HINTS", DisableHints, false);
            Place((RectTransform)turnOffHints.transform, new Vector2(.5f, 0), new Vector2(.5f, 0), 0, 22, 328, 92);
            for (var i = 0; i < dots.Length; i++)
                dots[i] = ui.Surface(panel, "Page dot " + (i + 1), Mint);
        }

        private void DisableHints()
        {
            if (turnOffHintsRequested?.Invoke() != true) return;
            turnOffHintsRequested = null;
            turnOffHints.gameObject.SetActive(false);
            LayoutPageDots();
        }

        private void LayoutPageDots()
        {
            var y = turnOffHints.gameObject.activeSelf ? 126f : 79f;
            for (var i = 0; i < dots.Length; i++)
                Place(dots[i].rectTransform, new Vector2(.5f, 0), new Vector2(.5f, .5f), (i - (dots.Length - 1) * .5f) * 30f, y, 15, 15);
        }

        private void RenderPage(int index)
        {
            if (index < 0 || index >= Pages.Length) return;
            page = index;
            var content = Pages[page];
            ui.SetSummer(captain, content.Pose);
            title.text = content.Title;
            description.text = content.Copy;
            for (var i = 0; i < examples.Length; i++)
            {
                var visible = i < content.Examples.Length;
                examples[i].gameObject.SetActive(visible);
                if (!visible) continue;
                var example = content.Examples[i];
                ui.SetIcon(exampleIcons[i], example.Icon);
                exampleLabels[i].text = example.Label;
            }
            progressExample.gameObject.SetActive(page == 4);
            for (var i = 0; i < dots.Length; i++)
                dots[i].color = i == page ? Lagoon : new Color32(154, 193, 182, 255);
            previous.interactable = page > 0;
            next.interactable = page < Pages.Length - 1;
            LayoutPageDots();
        }

        private void LateUpdate()
        {
            if (IsOpen) Layout();
        }

        private void Layout()
        {
            var area = ui.SafeArea.rect.size;
            var size = new Vector2(Mathf.Min(1340, area.x - 76), Mathf.Min(814, area.y - 64));
            if (panel.sizeDelta == size) return;
            Place(panel, Vector2.one * 0.5f, Vector2.one * 0.5f, 0, 0, size.x, size.y);
        }
    }
}
