using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static ResortEmpire.UI.LearningUi;

namespace ResortEmpire.UI
{
    internal sealed class EnergyVideoOverlay
    {
        private static readonly Vector2 Center = new Vector2(0.5f, 0.5f);
        private const float ProgressWidth = 640f;

        private readonly GameObject root;
        private readonly HomeIslandPresenter home;
        private readonly TextMeshProUGUI description;
        private readonly RectTransform progress;
        private readonly TextMeshProUGUI status;
        private readonly Button claim;
        private readonly TextMeshProUGUI claimLabel;
        private readonly Button cancel;

        internal EnergyVideoOverlay(Canvas canvas, LearningUi ui, HomeIslandPresenter home,
            Action onClaim, Action onCancel)
        {
            this.home = home;
            var overlay = Rect(canvas.transform, "Energy Video Overlay");
            root = overlay.gameObject;
            root.SetActive(false);
            Fill(overlay);
            // Block gameplay touches without changing the project's global time scale.
            var modalCanvas = root.AddComponent<Canvas>();
            modalCanvas.overrideSorting = true;
            modalCanvas.sortingLayerID = canvas.sortingLayerID;
            modalCanvas.sortingOrder = 40;
            root.AddComponent<GraphicRaycaster>();
            overlay.gameObject.AddComponent<Image>().color = new Color32(14, 38, 42, 188);

            var stage = Rect(overlay, "Energy Video Stage");
            Fill(stage);
            var card = ui.Surface(stage, "Energy Video Card", Cream);
            var cardRect = card.rectTransform;
            Place(cardRect, Center, Center, 0f, 0f, 760f, 468f);
            card.gameObject.AddComponent<DesignStage>().ReferenceSize = new Vector2(1040f, 860f);

            Place(ui.Label(cardRect, "Title", "Earn Energy", 50f, Ink, true, TextAlignmentOptions.Midline)
                .rectTransform, Center, Center, 0f, 154f, 640f, 72f);
            description = ui.Label(cardRect, "Reward Description", string.Empty, 32f, MutedInk,
                alignment: TextAlignmentOptions.Midline);
            Place(description.rectTransform, Center, Center, 0f, 63f, 640f, 100f);

            var track = ui.Surface(cardRect, "Video Progress", Mint);
            Place(track.rectTransform, Center, Center, 0f, -23f, ProgressWidth, 20f);
            progress = ui.Surface(track.transform, "Video Progress Fill", Lagoon).rectTransform;
            Place(progress, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), 0f, 0f, 0f, 20f);

            status = ui.Label(cardRect, "Video Status", string.Empty, 29f, Ink,
                alignment: TextAlignmentOptions.Midline);
            Place(status.rectTransform, Center, Center, 0f, -74f, 640f, 66f);

            cancel = ui.Action(cardRect, "Cancel Video", "Cancel", onCancel, primary: false);
            Place((RectTransform)cancel.transform, Center, Center, -160f, -160f, 292f, 80f);
            claim = ui.Action(cardRect, "Claim Energy", "Claim Energy", onClaim, primary: true);
            Place((RectTransform)claim.transform, Center, Center, 160f, -160f, 292f, 80f);
            claimLabel = claim.GetComponentInChildren<TextMeshProUGUI>();
        }

        internal void Show(int reward, double duration)
        {
            root.transform.SetAsLastSibling();
            description.text = "Finish this simulated video to earn " + reward + " Energy.\nYour wave is paused.";
            claimLabel.text = "Claim +" + reward + " Energy";
            Refresh(duration, duration, null);
            root.SetActive(true);
            if (home != null) home.SetBuildingMarkersHidden(true);
            cancel.Select();
        }

        internal void Refresh(double remaining, double duration, string error)
        {
            var width = ProgressWidth * Mathf.Clamp01(1f - (float)(remaining / duration));
            progress.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            var ready = remaining <= 0d;
            claim.interactable = ready;
            var text = error ?? (ready ? "Video complete" : "Playing video • " + Math.Ceiling(remaining) + "s");
            if (status.text != text) status.text = text;
        }

        internal void Hide()
        {
            if (root != null) root.SetActive(false);
            if (home != null) home.SetBuildingMarkersHidden(false);
        }

        internal void Destroy()
        {
            Hide();
            UnityEngine.Object.Destroy(root);
        }
    }
}
