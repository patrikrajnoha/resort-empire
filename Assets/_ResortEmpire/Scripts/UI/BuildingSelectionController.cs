using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ResortEmpire.UI
{
    /// <summary>Routes island building taps from the camera and HUD markers.</summary>
    [DisallowMultipleComponent]
    public sealed class BuildingSelectionController : MonoBehaviour
    {
        [Serializable]
        public sealed class BuildingTarget
        {
            public BuildingId Building;
            public Transform Root;
            public Image[] OutlineImages;
        }

        [SerializeField] private ResortGameplayBootstrap gameplay;
        [SerializeField] private BuildingInfoPanelPresenter informationPanel;
        [SerializeField] private BuildingTarget[] targets;

        private readonly List<RaycastResult> raycasts = new List<RaycastResult>();
        private BuildingTarget highlighted;
        private const float DoubleTapWindow = .3f;
        private BuildingId? pendingBuilding;
        private float pendingUntil;
        private TutorialController tutorial;
        private ResortUiStateCoordinator navigation;
        private PauseMenuController pauseMenu;

        public void Configure(ResortGameplayBootstrap runtime, BuildingInfoPanelPresenter panel, BuildingTarget[] configuredTargets)
        {
            gameplay = runtime;
            informationPanel = panel;
            targets = configuredTargets;
            PrepareOutlines();
        }

        private static readonly Vector2[] TutorialSamplePoints =
        {
            new(.5f, .5f), new(.5f, .65f), new(.4f, .55f), new(.6f, .55f),
            new(.5f, .35f), new(.35f, .4f), new(.65f, .4f)
        };

        internal bool TryGetTutorialTarget(BuildingId building, out RectTransform rect, out Vector2 localPoint)
        {
            rect = null;
            localPoint = default;
            if (targets == null) return false;

            foreach (var target in targets)
            {
                if (target == null || target.Building != building || target.OutlineImages == null) continue;
                foreach (var image in target.OutlineImages)
                {
                    if (image == null || !image.isActiveAndEnabled) continue;
                    var canvas = image.canvas.rootCanvas;
                    var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                    if (camera == null && canvas.renderMode != RenderMode.ScreenSpaceOverlay) camera = Camera.main;
                    var imageRect = image.rectTransform;
                    foreach (var sample in TutorialSamplePoints)
                    {
                        var point = imageRect.rect.min + Vector2.Scale(imageRect.rect.size, sample);
                        var screen = RectTransformUtility.WorldToScreenPoint(camera, imageRect.TransformPoint(point));
                        if (!Screen.safeArea.Contains(screen) || TargetAt(screen, out _) != target) continue;
                        rect = imageRect;
                        localPoint = point;
                        return true;
                    }
                }
            }
            return false;
        }

        private void Awake() => PrepareOutlines();

        private void OnEnable()
        {
            if (gameplay == null) gameplay = FindAnyObjectByType<ResortGameplayBootstrap>();
            tutorial = gameplay == null ? null : gameplay.GetComponent<TutorialController>();
            navigation = FindAnyObjectByType<ResortUiStateCoordinator>();
            pauseMenu = FindAnyObjectByType<PauseMenuController>();
            if (gameplay != null) gameplay.StateChanged += HandleStateChanged;
        }

        private void OnDisable()
        {
            if (gameplay != null) gameplay.StateChanged -= HandleStateChanged;
            pendingBuilding = null;
            SetHighlighted(null);
        }

        private void HandleStateChanged(GamePhase _, GamePhase next)
        {
            pendingBuilding = null;
            if (next == GamePhase.AWAITING_WAVE) return;
            SetHighlighted(null);
            informationPanel?.Close();
        }

        private void Update()
        {
            if (InputBlocked() || DetailIsOpen)
            {
                pendingBuilding = null;
                SetHighlighted(null);
                return;
            }

            if (pendingBuilding.HasValue && Time.unscaledTime > pendingUntil)
            {
                var building = pendingBuilding.Value;
                pendingBuilding = null;
                navigation?.OpenWorkerAllocationForService(building);
            }

            var touch = Touchscreen.current?.primaryTouch;
            var position = touch != null && touch.press.isPressed ? touch.position.ReadValue()
                : Mouse.current?.position.ReadValue();
            SetHighlighted(gameplay != null && gameplay.CurrentPhase == GamePhase.AWAITING_WAVE
                && position.HasValue ? TargetAt(position.Value, out _) : null);
        }

        internal void CancelPendingTap() => pendingBuilding = null;

        internal bool TryTapAt(Vector2 start, Vector2 end)
        {
            var hit = TargetAt(end, out _);
            return hit != null && hit == TargetAt(start, out _) && TapBuilding(hit.Building);
        }

        internal bool TapBuilding(BuildingId building)
        {
            if (!isActiveAndEnabled || gameplay == null || navigation == null || InputBlocked()
                || DetailIsOpen || gameplay.IsAwaitingWaveResume || !IsOwned(building))
                return false;

            switch (gameplay.CurrentPhase)
            {
                case GamePhase.WAVE_INCOMING:
                case GamePhase.WAVE_ACTIVE:
                    return navigation.OpenWorkerAllocationForService(building);
                case GamePhase.AWAITING_WAVE:
                    if (informationPanel == null)
                        return navigation.OpenWorkerAllocationForService(building);
                    if (pendingBuilding == building && Time.unscaledTime <= pendingUntil)
                    {
                        pendingBuilding = null;
                        informationPanel.Open(building);
                        return true;
                    }
                    pendingBuilding = building;
                    pendingUntil = Time.unscaledTime + DoubleTapWindow;
                    return true;
                default:
                    return false;
            }
        }

        private bool DetailIsOpen => informationPanel != null && informationPanel.gameObject.activeInHierarchy;

        private bool InputBlocked() => DebugModalState.BlocksInput
            || (tutorial != null && tutorial.FocusesIntroduction) || (pauseMenu != null && pauseMenu.IsPaused)
            || (navigation != null && (navigation.IsPreviewOverrideActive || navigation.IsAreaUnlockOpen
                || navigation.IsWorkerAllocationOpen || navigation.IsWaveForecastOpen));

        private BuildingTarget TargetAt(Vector2 screenPosition, out bool pointerOverBlockingUi)
        {
            pointerOverBlockingUi = false;
            if (EventSystem.current == null || targets == null) return null;
            raycasts.Clear();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = screenPosition }, raycasts);
            foreach (var raycast in raycasts)
            {
                foreach (var target in targets)
                    if (target != null && target.Root != null && raycast.gameObject.transform.IsChildOf(target.Root))
                        return target;

                // HUD buttons route themselves (including the building markers).
                // Ignore decorative world graphics so the actual building image can be hit.
                if (IsBlockingUi(raycast.gameObject))
                {
                    pointerOverBlockingUi = true;
                    return null;
                }
            }
            return null;
        }

        private bool IsBlockingUi(GameObject gameObject)
        {
            if (gameObject == null) return false;
            if (gameObject.transform.IsChildOf(transform)) return false;
            return gameObject.GetComponentInParent<Selectable>() != null;
        }

        private bool IsOwned(BuildingId id)
        {
            if (gameplay == null) return false;
            foreach (var building in gameplay.Buildings)
                if (building.BuildingId == id) return building.IsOwned;
            return false;
        }

        private void PrepareOutlines()
        {
            if (targets == null) return;
            foreach (var target in targets)
            {
                if (target == null || target.OutlineImages == null) continue;
                foreach (var image in target.OutlineImages)
                {
                    if (image == null) continue;
                    // A disabled raycast target was the original scene wiring issue.
                    // Keep selection limited to the visible building silhouette Image.
                    image.raycastTarget = true;
                    var outline = image.GetComponent<Outline>();
                    if (outline == null) outline = image.gameObject.AddComponent<Outline>();
                    outline.effectColor = Color.white;
                    outline.effectDistance = new Vector2(2f, -2f);
                    outline.useGraphicAlpha = true;
                    outline.enabled = false;
                }
            }
        }

        private void SetHighlighted(BuildingTarget target)
        {
            if (ReferenceEquals(highlighted, target)) return;
            var previous = highlighted;
            highlighted = target;
            RefreshOutline(previous);
            RefreshOutline(highlighted);
        }

        internal Image IntroductionBuildingVisual(BuildingId id)
        {
            if (targets == null) return null;
            foreach (var target in targets)
            {
                if (target == null || target.Building != id || target.OutlineImages == null) continue;
                foreach (var image in target.OutlineImages)
                    if (image != null && image.isActiveAndEnabled && image.sprite != null) return image;
            }
            return null;
        }

        private void RefreshOutline(BuildingTarget target)
        {
            if (target == null || target.OutlineImages == null) return;
            foreach (var image in target.OutlineImages)
            {
                if (image == null) continue;
                var outline = image.GetComponent<Outline>();
                if (outline == null) continue;
                outline.enabled = ReferenceEquals(highlighted, target);
            }
        }
    }
}
