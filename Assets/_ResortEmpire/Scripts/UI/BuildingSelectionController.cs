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
        private const float DoubleTapWindow = .3f;
        private BuildingId? pendingBuilding;
        private float pendingUntil;
        private TutorialController tutorial;
        private ResortUiStateCoordinator navigation;
        private PauseMenuController pauseMenu;
        private bool inspectLiveWaveBuildings;

        internal IReadOnlyList<BuildingTarget> Targets => targets ?? Array.Empty<BuildingTarget>();

        public void Configure(ResortGameplayBootstrap runtime, BuildingInfoPanelPresenter panel, BuildingTarget[] configuredTargets)
        {
            gameplay = runtime;
            informationPanel = panel;
            targets = configuredTargets;
            PrepareTargets();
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

        private void Awake() => PrepareTargets();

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
            CancelPendingTap();
            if (informationPanel != null) informationPanel.Close();
        }

        private void HandleStateChanged(GamePhase _, GamePhase next)
        {
            pendingBuilding = null;
            if (BuildingInfoPanelPresenter.AllowsUpgrades(next)) return;
            if (informationPanel != null
                && !(informationPanel.IsInspectingLiveWave && BuildingInfoPanelPresenter.IsLiveWave(next)))
                informationPanel.Close();
        }

        private void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Keyboard.current?.f8Key.wasPressedThisFrame == true)
            {
                inspectLiveWaveBuildings = !inspectLiveWaveBuildings;
                CancelPendingTap();
                if (!inspectLiveWaveBuildings && informationPanel != null && informationPanel.IsInspectingLiveWave)
                    informationPanel.Close();
            }
#endif

            if (InputBlocked())
            {
                CancelPendingTap();
                if (DetailIsOpen) informationPanel.Close();
                return;
            }

            if (DetailIsOpen) return;

            var touch = Touchscreen.current?.primaryTouch;
            var pointerHeld = touch?.press.isPressed == true || Mouse.current?.leftButton.isPressed == true;
            if (pendingBuilding.HasValue && Time.unscaledTime > pendingUntil && !pointerHeld)
            {
                var building = pendingBuilding.Value;
                pendingBuilding = null;
                if (gameplay.CurrentPhase == GamePhase.AWAITING_WAVE
                    || BuildingInfoPanelPresenter.IsLiveWave(gameplay.CurrentPhase))
                    navigation?.OpenWorkerAllocationForService(building);
            }

        }

        internal void CancelPendingTap()
        {
            pendingBuilding = null;
            if (DetailIsOpen) informationPanel.CancelUpgradePress();
        }

        internal bool TryTapAt(Vector2 start, Vector2 end)
        {
            var hit = TargetAt(end, out var endOverUi);
            var origin = TargetAt(start, out var startOverUi);
            if (startOverUi || endOverUi || InputBlocked()) return false;
            if (hit != null && hit == origin) return TapBuilding(hit.Building);
            if (hit == null && origin == null)
            {
                CancelPendingTap();
                if (DetailIsOpen)
                {
                    informationPanel.Close();
                    return true;
                }
            }
            return false;
        }

        internal bool TapBuilding(BuildingId building)
        {
            if (!isActiveAndEnabled || gameplay == null || navigation == null || InputBlocked()
                || gameplay.IsAwaitingWaveResume || !IsOwned(building))
                return false;

            if (DetailIsOpen && informationPanel.CanOpen)
            {
                pendingBuilding = null;
                informationPanel.Open(building);
                return true;
            }

            var phase = gameplay.CurrentPhase;
            var liveWave = BuildingInfoPanelPresenter.IsLiveWave(phase);
            if (!liveWave && !BuildingInfoPanelPresenter.AllowsUpgrades(phase)) return false;
            if (informationPanel == null || tutorial != null && !tutorial.AllowsBuildingDoubleTap(building)
                || liveWave && !inspectLiveWaveBuildings)
                return navigation.OpenWorkerAllocationForService(building);

            if (pendingBuilding == building && Time.unscaledTime <= pendingUntil)
            {
                pendingBuilding = null;
                if (liveWave) informationPanel.OpenForWaveInspection(building);
                else informationPanel.Open(building);
                return true;
            }

            pendingBuilding = building;
            pendingUntil = Time.unscaledTime + DoubleTapWindow;
            return true;
        }

        private bool DetailIsOpen => informationPanel != null && informationPanel.gameObject.activeInHierarchy;

        private bool InputBlocked() => DebugModalState.BlocksInput
            || (tutorial != null && tutorial.FocusesIntroduction) || (pauseMenu != null && pauseMenu.IsPaused)
            || (navigation != null && (navigation.IsPreviewOverrideActive || navigation.IsAreaRevealPlaying || navigation.IsAreaUnlockOpen
                || navigation.IsWorkerAllocationOpen || navigation.IsWaveForecastOpen || navigation.IsUpgradeSuggestionOpen));

        private BuildingTarget TargetAt(Vector2 screenPosition, out bool pointerOverBlockingUi)
        {
            pointerOverBlockingUi = false;
            if (EventSystem.current == null || targets == null) return null;
            raycasts.Clear();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = screenPosition }, raycasts);
            foreach (var raycast in raycasts)
            {
                foreach (var target in targets)
                    if (target != null && target.Root != null && IsOwned(target.Building)
                        && raycast.gameObject.transform.IsChildOf(target.Root))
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
            if (DetailIsOpen && gameObject.transform.IsChildOf(informationPanel.transform)) return true;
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

        private void PrepareTargets()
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
                    if (outline != null) outline.enabled = false;
                }
            }
        }

        internal Image IntroductionBuildingVisual(BuildingId id)
        {
            var target = FindTarget(id);
            if (target?.OutlineImages == null) return null;
            foreach (var image in target.OutlineImages)
                if (image != null && image.isActiveAndEnabled && image.sprite != null) return image;
            return null;
        }

        private BuildingTarget FindTarget(BuildingId? building)
        {
            foreach (var target in Targets)
                if (target != null && target.Building == building) return target;
            return null;
        }
    }
}
