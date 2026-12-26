using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

namespace ResortEmpire
{
    /// <summary>
    /// Touch-first camera navigation for the resort island.
    /// The island sprites stay fixed in world space; only the camera moves and zooms.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class ResortTouchCameraController : MonoBehaviour
    {
        [Header("World bounds")]
        [SerializeField] private RectTransform boundsSource;
        [SerializeField] private bool calculateBoundsFromGraphics = true;
        [SerializeField] private Bounds fallbackWorldBounds = new Bounds(Vector3.zero, new Vector3(14.48f, 10.86f, 0.1f));

        [Header("Orthographic zoom")]
        [SerializeField, Min(0.01f)] private float minOrthographicSize = 2.5f;
        [SerializeField, Min(0.01f)] private float maxOrthographicSize = 6.5f;
        [SerializeField, Min(0.001f)] private float zoomSensitivity = 1.35f;
        [SerializeField, Min(0f)] private float zoomSmoothTime = 0.18f;
        [SerializeField, Min(0.001f)] private float pinchZoomSensitivity = 1.1f;

        [Header("Pan")]
        [SerializeField, Min(0f)] private float panSensitivity = 1.45f;
        [SerializeField, Min(0f)] private float panSmoothTime = 0.14f;
        [SerializeField, Min(0f)] private float panInertiaDamping = 8f;
        [SerializeField, Min(0f)] private float maxPanInertiaSpeed = 10f;
        [SerializeField, Min(0.001f)] private float panVelocitySmoothingTime = 0.05f;
        [SerializeField, Min(0f)] private float touchDragDeadzonePixels = 6f;

        [Header("Edge resistance")]
        [SerializeField, Min(0f)] private float edgeRubberBandDistance = 0.4f;
        [SerializeField, Range(0.01f, 1f)] private float edgeRubberBandStrength = 0.35f;
        [SerializeField, Min(0.01f)] private float edgeReturnSmoothTime = 0.12f;
        [SerializeField, Min(0f)] private float viewportSafetyPixels = 4f;

        [Header("Focus gestures")]
        [SerializeField, Range(0.1f, 0.95f)] private float doubleTapZoomScale = 0.65f;
        [SerializeField, Min(0.05f)] private float doubleTapMaxDelay = 0.3f;
        [SerializeField, Min(1f)] private float doubleTapMaxDistancePixels = 48f;

        [Header("Perspective fallback")]
        [SerializeField, Min(0.01f)] private float minPerspectiveDistance = 5f;
        [SerializeField, Min(0.01f)] private float maxPerspectiveDistance = 30f;

        [Header("Editor fallback")]
        [SerializeField] private bool enableMouseFallback = true;
        [SerializeField, Min(0.001f)] private float mouseScrollSensitivity = 1.25f;
        [SerializeField] private bool enableKeyboardFallback = true;
        [SerializeField, Min(1.001f)] private float keyboardZoomStep = 1.15f;

        [Header("Wave presentation")]
        [SerializeField] private ResortGameplayBootstrap gameplayBootstrap;
        [SerializeField] private Vector2 activeWaveCameraOffset = new Vector2(2.8f, 0f);
        [SerializeField, Min(0.01f)] private float activeWaveOrthographicSize = 4.5f;

        private readonly List<RaycastResult> raycastResults = new List<RaycastResult>(8);
        private Camera targetCamera;
        private int appliedFrameRate = -1;
        private Bounds worldBounds;
        private bool hasWorldBounds;
        private Transform worldCanvasTransform;
        private float configuredMaxOrthographicSize;
        private Vector3 targetCameraPosition;
        private Vector3 cameraPositionVelocity;
        private Vector3 edgeReturnVelocity;
        private Vector3 panVelocity;
        private float targetZoomValue;
        private float zoomValueVelocity;
        private bool gestureBlocked;
        private bool zoomInHeld;
        private bool zoomOutHeld;
        private bool panInputThisFrame;
        private int previousTouchCount;
        private int previousFirstTouchId = -1;
        private int previousSecondTouchId = -1;
        private TouchControl previousSingleTouch;
        private bool singleTouchDragging;
        private Vector2 singleTouchStartPosition;
        private Vector2 previousSingleTouchPosition;
        private Vector2 pinchPivot;
        private float previousPinchDistance;
        private bool mousePressActive;
        private bool mouseDragging;
        private bool mouseDragStarted;
        private bool mouseTapEligible;
        private Vector2 mouseDragStartPosition;
        private Vector2 previousMousePosition;
        private UI.BuildingSelectionController buildingSelection;
        private bool touchTapEligible;
        private float lastTapTime = -1f;
        private Vector2 lastTapPosition;
        private float zoomBeforeDoubleTap = -1f;
        private float lastCameraAspect = -1f;
        private IResortGameplayUiFacade gameplayFacade;
        private Vector2 presentationOffset;
        private float zoomBeforeWavePresentation = -1f;
        private bool wavePresentationZoomActive;
        private enum CameraSequence { None, Tutorial, AreaReveal }
        private CameraSequence cameraSequence;
        private bool cameraShotControlsCamera;
        private Vector3 sequenceOverviewPosition;
        private float sequenceOverviewZoom;
        private Vector3 cameraShotFrom;
        private Vector3 cameraShotTo;
        private float cameraZoomFrom;
        private float cameraZoomTo;
        private float cameraShotAt;
        private float cameraShotDuration;
        private bool subscribed;

        internal float OrthographicZoomFraction => targetCamera != null && targetCamera.orthographic
            ? Mathf.InverseLerp(minOrthographicSize, maxOrthographicSize, targetCamera.orthographicSize)
            : 0f;

        private void Awake()
        {
            targetCamera = GetComponent<Camera>();
            if (targetCamera == null || boundsSource == null)
            {
                enabled = false;
                Debug.LogError("ResortTouchCameraController needs a Camera and a world-space bounds source.", this);
                return;
            }

            ApplyDefaultFrameRate();
            configuredMaxOrthographicSize = maxOrthographicSize;
            Canvas worldCanvas = boundsSource.GetComponentInParent<Canvas>();
            worldCanvasTransform = worldCanvas != null ? worldCanvas.transform : boundsSource.transform;

            targetCameraPosition = targetCamera.transform.position;
            targetZoomValue = targetCamera.orthographic
                ? Mathf.Clamp(targetCamera.orthographicSize, minOrthographicSize, maxOrthographicSize)
                : Mathf.Clamp(GetPerspectiveDistance(), minPerspectiveDistance, maxPerspectiveDistance);

            RefreshWorldBounds();
            if (targetCamera.orthographic && IsViewportReady())
            {
                // Landscape editor/Game views can be narrower than the phone
                // stream. Fit the complete background to the current aspect
                // before applying the camera bounds, otherwise its sides are
                // cropped on startup.
                UpdateOrthographicZoomLimit();
                targetCameraPosition = new Vector3(
                    worldBounds.center.x,
                    worldBounds.center.y,
                    targetCameraPosition.z);
                lastCameraAspect = targetCamera.aspect;
            }
            else if (targetCamera.orthographic)
            {
                // The Device Simulator may not have a valid viewport during
                // Awake. Let Update perform the first fit once it is ready.
                lastCameraAspect = -1f;
            }

            if (IsViewportReady())
                targetCameraPosition = ClampCameraPosition(targetCameraPosition, targetZoomValue);
            targetCamera.transform.position = targetCameraPosition;
            if (targetCamera.orthographic)
                targetCamera.orthographicSize = targetZoomValue;
        }

        private void OnEnable()
        {
            buildingSelection = FindAnyObjectByType<UI.BuildingSelectionController>();
            ResetGestureState();
            mousePressActive = false;
            mouseDragging = false;
            mouseDragStarted = false;
            mouseTapEligible = false;
            panVelocity = Vector3.zero;
            cameraPositionVelocity = Vector3.zero;
            edgeReturnVelocity = Vector3.zero;
            zoomValueVelocity = 0f;
            BindToGameplay();
            SynchronizeWavePresentation();
        }

        private void OnDisable()
        {
            EndCameraSequence();
            UnbindFromGameplay();
            SetWavePresentation(false);
        }

        private void OnDestroy()
        {
            UnbindFromGameplay();
            if (appliedFrameRate > 0 && Application.targetFrameRate == appliedFrameRate)
                Application.targetFrameRate = -1;
        }

        private void ApplyDefaultFrameRate()
        {
            if (Application.targetFrameRate != -1)
                return;

            if (Application.isMobilePlatform)
                appliedFrameRate = 60;
#if UNITY_EDITOR
            else if (!Application.isBatchMode && QualitySettings.vSyncCount == 0)
                appliedFrameRate = 120;
#endif

            if (appliedFrameRate > 0)
                Application.targetFrameRate = appliedFrameRate;
        }

        private void BindToGameplay()
        {
            if (subscribed)
                return;

            if (gameplayBootstrap == null)
                gameplayBootstrap = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (gameplayBootstrap == null)
                return;

            gameplayFacade = gameplayBootstrap;
            gameplayFacade.StateChanged += HandleStateChanged;
            subscribed = true;
        }

        private void UnbindFromGameplay()
        {
            if (!subscribed || gameplayFacade == null)
                return;

            gameplayFacade.StateChanged -= HandleStateChanged;
            gameplayFacade = null;
            subscribed = false;
        }

        private void SynchronizeWavePresentation()
        {
            SetWavePresentation(gameplayFacade != null && IsWaveFocusPhase(gameplayFacade.CurrentPhase));
        }

        private void HandleStateChanged(GamePhase previousState, GamePhase nextState)
        {
            if (nextState != GamePhase.AWAITING_WAVE) EndCameraSequence();
            SetWavePresentation(IsWaveFocusPhase(nextState));
        }

        internal bool BeginTutorialTour()
        {
            return cameraSequence == CameraSequence.Tutorial || BeginCameraSequence(CameraSequence.Tutorial);
        }

        internal void FocusTutorialTour(Vector3 worldPoint, float duration)
        {
            if (cameraSequence != CameraSequence.Tutorial) return;
            FocusCameraShot(worldPoint, duration, .20f);
        }

        internal bool BeginAreaReveal(Vector3 worldPoint, float duration)
        {
            if (!BeginCameraSequence(CameraSequence.AreaReveal)) return false;
            FocusCameraShot(worldPoint, duration, 0f);
            return true;
        }

        internal void ReturnFromAreaReveal(float duration)
        {
            if (cameraSequence == CameraSequence.AreaReveal)
                SetCameraShot(sequenceOverviewPosition, sequenceOverviewZoom, duration);
        }

        internal void EndAreaReveal()
        {
            if (cameraSequence == CameraSequence.AreaReveal) EndCameraSequence();
        }

        private bool BeginCameraSequence(CameraSequence sequence)
        {
            if (cameraSequence != CameraSequence.None || !isActiveAndEnabled || targetCamera == null
                || !targetCamera.orthographic || !IsViewportReady())
                return false;
            sequenceOverviewPosition = targetCamera.transform.position;
            sequenceOverviewZoom = targetCamera.orthographicSize;
            cameraSequence = sequence;
            SetCameraShot(sequenceOverviewPosition, sequenceOverviewZoom, 0f);
            ClearShotGesture();
            return true;
        }

        private void FocusCameraShot(Vector3 worldPoint, float duration, float verticalOffset)
        {
            var zoom = Mathf.Clamp(sequenceOverviewZoom * .52f, minOrthographicSize, maxOrthographicSize);
            var cameraTransform = targetCamera.transform;
            var offset = worldPoint - cameraTransform.position;
            var framed = cameraTransform.position
                + cameraTransform.right * Vector3.Dot(offset, cameraTransform.right)
                + cameraTransform.up * (Vector3.Dot(offset, cameraTransform.up) - zoom * verticalOffset);
            SetCameraShot(framed, zoom, duration);
        }

        internal void ReleaseTutorialFocus()
        {
            if (cameraSequence != CameraSequence.Tutorial) return;
            UpdateCameraShot();
            targetCameraPosition = targetCamera.transform.position;
            targetZoomValue = targetCamera.orthographicSize;
            cameraShotControlsCamera = false;
            ClearShotGesture();
        }

        internal void ReturnTutorialTour(float duration)
        {
            if (cameraSequence != CameraSequence.Tutorial) return;
            SetCameraShot(sequenceOverviewPosition, sequenceOverviewZoom, duration);
        }

        internal void EndTutorialTour()
        {
            if (cameraSequence == CameraSequence.Tutorial) EndCameraSequence();
        }

        private void EndCameraSequence()
        {
            if (cameraSequence == CameraSequence.None) return;
            cameraSequence = CameraSequence.None;
            targetZoomValue = Mathf.Clamp(sequenceOverviewZoom, minOrthographicSize, maxOrthographicSize);
            targetCameraPosition = ClampCameraPosition(sequenceOverviewPosition, targetZoomValue);
            targetCamera.transform.position = targetCameraPosition;
            targetCamera.orthographicSize = targetZoomValue;
            ClearShotGesture();
        }

        private void SetCameraShot(Vector3 position, float zoom, float duration)
        {
            cameraShotControlsCamera = true;
            cameraShotFrom = targetCamera.transform.position;
            cameraZoomFrom = targetCamera.orthographicSize;
            cameraShotTo = ClampCameraPosition(position, zoom);
            cameraZoomTo = zoom;
            cameraShotAt = Time.unscaledTime;
            cameraShotDuration = duration;
        }

        private void UpdateCameraShot()
        {
            var elapsed = Time.unscaledTime - cameraShotAt;
            var progress = cameraShotDuration <= 0f ? 1f : Mathf.Clamp01(elapsed / cameraShotDuration);
            var eased = Mathf.SmoothStep(0f, 1f, progress);
            var zoom = Mathf.Lerp(cameraZoomFrom, cameraZoomTo, eased);
            var position = Vector3.LerpUnclamped(cameraShotFrom, cameraShotTo, eased);
            targetCamera.orthographicSize = zoom;
            targetCamera.transform.position = ClampCameraPosition(position, zoom);
        }

        private void ClearShotGesture()
        {
            ResetGestureState();
            mousePressActive = false;
            mouseDragging = mouseDragStarted = mouseTapEligible = false;
            lastTapTime = -1f;
            panVelocity = cameraPositionVelocity = Vector3.zero;
            zoomValueVelocity = 0f;
        }

        private void SetWavePresentation(bool active)
        {
            SetPresentationOffset(active ? activeWaveCameraOffset : Vector2.zero);

            if (targetCamera == null || !targetCamera.orthographic)
                return;

            if (active)
            {
                if (wavePresentationZoomActive)
                    return;

                zoomBeforeWavePresentation = targetZoomValue;
                wavePresentationZoomActive = true;
                targetZoomValue = Mathf.Clamp(
                    activeWaveOrthographicSize,
                    minOrthographicSize,
                    maxOrthographicSize);
                return;
            }

            if (!wavePresentationZoomActive)
                return;

            targetZoomValue = Mathf.Clamp(
                zoomBeforeWavePresentation,
                minOrthographicSize,
                maxOrthographicSize);
            zoomBeforeWavePresentation = -1f;
            wavePresentationZoomActive = false;
        }

        private void SetPresentationOffset(Vector2 offset)
        {
            var delta = offset - presentationOffset;
            presentationOffset = offset;
            if (targetCamera == null || delta.sqrMagnitude <= 0.000001f)
                return;

            targetCameraPosition = ClampCameraPosition(
                targetCameraPosition + new Vector3(delta.x, delta.y, 0f),
                targetZoomValue);
            panVelocity = Vector3.zero;
            edgeReturnVelocity = Vector3.zero;
            cameraPositionVelocity = Vector3.zero;
        }

        private static bool IsWaveFocusPhase(GamePhase phase)
        {
            return phase == GamePhase.WAVE_INCOMING
                || phase == GamePhase.WAVE_ACTIVE
                || phase == GamePhase.WAVE_PAUSED
                || phase == GamePhase.WAVE_RESOLVING;
        }

        private void Update()
        {
            if (DebugModalState.BlocksInput)
            {
                gestureBlocked = true;
                touchTapEligible = false;
                lastTapTime = -1f;
                var mouse = Mouse.current;
                mousePressActive = mouse != null && (mouse.leftButton.isPressed || mouse.middleButton.isPressed);
                mouseDragging = mouseDragStarted = mouseTapEligible = false;
                panVelocity = Vector3.zero;
                return;
            }
            if (targetCamera == null || boundsSource == null)
                return;

            // Device Simulator can briefly report a zero/invalid viewport while
            // its simulated device is being initialized or resized. Do not feed
            // that aspect ratio into the camera bounds math: it would poison the
            // target position/zoom with NaN and disable all later gestures.
            if (!IsViewportReady())
                return;

            RestoreFiniteCameraState();

            panInputThisFrame = false;

            if (!hasWorldBounds)
                RefreshWorldBounds();

            if (targetCamera.orthographic && !Mathf.Approximately(lastCameraAspect, targetCamera.aspect))
            {
                // Re-fit only when the viewport aspect changes. This keeps the
                // full background visible after a Game View/remote resize,
                // while preserving normal manual zooming during gameplay.
                UpdateOrthographicZoomLimit();
                lastCameraAspect = targetCamera.aspect;
            }

            if (cameraSequence != CameraSequence.None && cameraShotControlsCamera)
            {
                UpdateCameraShot();
                return;
            }

            if (!UpdateTouchInput())
            {
                if (enableMouseFallback)
                    UpdateMouseInput();
                if (enableKeyboardFallback)
                    UpdateKeyboardInput();
            }

            ApplyPanInertia();
            if (!panInputThisFrame)
                ApplyEdgeReturn();

            targetCamera.transform.position = Vector3.SmoothDamp(
                targetCamera.transform.position,
                targetCameraPosition,
                ref cameraPositionVelocity,
                panSmoothTime,
                Mathf.Infinity,
                Time.unscaledDeltaTime);

            if (targetCamera.orthographic)
            {
                targetCamera.orthographicSize = Mathf.SmoothDamp(
                    targetCamera.orthographicSize,
                    targetZoomValue,
                    ref zoomValueVelocity,
                    zoomSmoothTime,
                    Mathf.Infinity,
                    Time.unscaledDeltaTime);

                // The in-flight position must fit the rendered zoom even when
                // the target position only fits at the final zoom.
                targetCamera.transform.position = ClampCameraPosition(
                    targetCamera.transform.position,
                    targetCamera.orthographicSize);
            }
            else
            {
                ApplyPerspectiveZoom();
            }
        }

        public void RefreshWorldBounds()
        {
            if (!calculateBoundsFromGraphics || boundsSource == null)
            {
                worldBounds = fallbackWorldBounds;
                hasWorldBounds = worldBounds.size.x > 0f && worldBounds.size.y > 0f;
                return;
            }

            Canvas.ForceUpdateCanvases();
            var graphics = boundsSource.GetComponentsInChildren<Graphic>(true);
            bool hasBounds = false;
            var calculatedBounds = new Bounds();

            foreach (var graphic in graphics)
            {
                if (graphic == null || !graphic.gameObject.activeInHierarchy)
                    continue;

                // OceanVideo intentionally extends beyond the original
                // background rect to fill aspect-ratio corners. It is visual
                // padding, not additional playable world space, so it must
                // not change the camera's original bounds or zoom limits.
                bool isOceanVideoExtension = graphic.transform != boundsSource &&
                    graphic.transform.GetComponentInParent<ResortEmpire.UI.OceanVideoBackground>() != null;
                if (isOceanVideoExtension)
                    continue;

                var corners = new Vector3[4];
                graphic.rectTransform.GetWorldCorners(corners);
                foreach (var corner in corners)
                {
                    if (!hasBounds)
                    {
                        calculatedBounds = new Bounds(corner, Vector3.zero);
                        hasBounds = true;
                    }
                    else
                    {
                        calculatedBounds.Encapsulate(corner);
                    }
                }
            }

            worldBounds = hasBounds && calculatedBounds.size.x > 0f && calculatedBounds.size.y > 0f
                ? calculatedBounds
                : fallbackWorldBounds;
            hasWorldBounds = worldBounds.size.x > 0f && worldBounds.size.y > 0f;
        }

        private float GetMinimumOrthographicSizeToFitBounds()
        {
            if (!hasWorldBounds || targetCamera == null)
                return minOrthographicSize;

            float safeAspect = Mathf.Max(targetCamera.aspect, 0.01f);
            float requiredHalfHeight = worldBounds.extents.y;
            float requiredHalfWidth = worldBounds.extents.x / safeAspect;
            float fitZoom = Mathf.Max(minOrthographicSize, requiredHalfHeight, requiredHalfWidth);

            // Leave a small coverage margin so raster rounding, aspect changes
            // and edge panning can never expose the camera's black clear color.
            float viewportHeight = Mathf.Max(targetCamera.pixelHeight, 1f);
            float coverageScale = 1f + (2f * viewportSafetyPixels / viewportHeight);
            return fitZoom / coverageScale;
        }

        private void UpdateOrthographicZoomLimit()
        {
            if (!targetCamera.orthographic || !hasWorldBounds || !IsViewportReady())
                return;

            float fitZoom = GetMinimumOrthographicSizeToFitBounds();
            if (!IsFinite(fitZoom))
                return;

            // A larger orthographic size zooms farther out. Never allow the
            // camera to zoom beyond the size where the complete background
            // still fills the viewport; that would reveal black outside the
            // finite island bounds.
            maxOrthographicSize = Mathf.Max(
                minOrthographicSize,
                Mathf.Min(configuredMaxOrthographicSize, fitZoom));
            targetZoomValue = Mathf.Clamp(
                targetZoomValue,
                minOrthographicSize,
                maxOrthographicSize);
        }

        private bool UpdateTouchInput()
        {
            int touchCount = 0;
            Vector2 firstPosition = Vector2.zero;
            Vector2 secondPosition = Vector2.zero;
            int firstPointerId = -1;
            int secondPointerId = -1;
            TouchControl firstTouch = null;
            Vector2 releasePosition = previousSingleTouchPosition;
            bool touchEnded = false;
            bool touchCanceled = false;

            var touchscreen = Touchscreen.current;
            if (touchscreen != null)
            {
                for (int i = 0; i < touchscreen.touches.Count; i++)
                {
                    var touch = touchscreen.touches[i];
                    int pointerId = touch.touchId.ReadValue();
                    if (!touch.press.isPressed)
                    {
                        if (touch == previousSingleTouch && pointerId == previousFirstTouchId)
                        {
                            var phase = touch.phase.ReadValue();
                            if (phase == UnityEngine.InputSystem.TouchPhase.Ended)
                            {
                                touchEnded = true;
                                releasePosition = touch.position.ReadValue();
                            }
                            else if (phase == UnityEngine.InputSystem.TouchPhase.Canceled)
                            {
                                touchCanceled = true;
                            }
                        }

                        continue;
                    }

                    if (touchCount == 0)
                    {
                        firstPosition = touch.position.ReadValue();
                        firstPointerId = pointerId;
                        firstTouch = touch;
                    }
                    else if (touchCount == 1)
                    {
                        secondPosition = touch.position.ReadValue();
                        secondPointerId = pointerId;
                    }

                    touchCount++;
                }
            }

#if ENABLE_LEGACY_INPUT_MANAGER
            // Unity Remote 5 may populate the legacy touch API even when the
            // new Input System has a Touchscreen device but no active touches.
            if (touchCount == 0 && !touchEnded && !touchCanceled && Input.touchCount > 0)
            {
                for (int i = 0; i < Input.touchCount; i++)
                {
                    Touch touch = Input.GetTouch(i);
                    if (touch.phase == UnityEngine.TouchPhase.Ended || touch.phase == UnityEngine.TouchPhase.Canceled)
                    {
                        if (previousTouchCount == 1 && previousSingleTouch == null && touch.fingerId == previousFirstTouchId)
                        {
                            touchEnded = touch.phase == UnityEngine.TouchPhase.Ended;
                            releasePosition = touch.position;
                        }

                        continue;
                    }

                    if (touchCount == 0)
                    {
                        firstPosition = touch.position;
                        firstPointerId = touch.fingerId;
                    }
                    else if (touchCount == 1)
                    {
                        secondPosition = touch.position;
                        secondPointerId = touch.fingerId;
                    }

                    touchCount++;
                }
            }
#endif

            if (touchCount == 0)
            {
                bool hadTouch = previousTouchCount > 0;
                if (touchEnded && !touchCanceled && previousTouchCount == 1
                    && touchTapEligible && !gestureBlocked && !singleTouchDragging)
                    RegisterTap(singleTouchStartPosition, releasePosition);

                ResetGestureState();
                return hadTouch;
            }

            bool firstWasTracked = WasTouchTracked(firstPointerId);
            bool secondWasTracked = WasTouchTracked(secondPointerId);
            if (touchCount != previousTouchCount || !firstWasTracked || (touchCount == 2 && !secondWasTracked))
            {
                // Keep UI ownership when fingers move off a panel or are lifted.
                gestureBlocked = gestureBlocked || touchCount > 2
                    || (!firstWasTracked && IsPointerBlocked(firstPosition, firstPointerId))
                    || (touchCount == 2 && !secondWasTracked && IsPointerBlocked(secondPosition, secondPointerId));
                touchTapEligible = previousTouchCount == 0 && touchCount == 1 && !gestureBlocked;
                if (!touchTapEligible)
                {
                    lastTapTime = -1f;
                    buildingSelection?.CancelPendingTap();
                }

                singleTouchDragging = touchCount == 1 && previousTouchCount == 2 && firstWasTracked;
                previousTouchCount = touchCount;
                previousFirstTouchId = firstPointerId;
                previousSecondTouchId = secondPointerId;
                previousSingleTouch = touchCount == 1 ? firstTouch : null;
                mousePressActive = mouseDragging = mouseDragStarted = mouseTapEligible = false;
                panVelocity = Vector3.zero;

                if (!gestureBlocked)
                {
                    if (touchCount == 1)
                    {
                        singleTouchStartPosition = firstPosition;
                        previousSingleTouchPosition = firstPosition;
                    }
                    else
                    {
                        pinchPivot = (firstPosition + secondPosition) * 0.5f;
                        previousPinchDistance = Vector2.Distance(firstPosition, secondPosition);
                    }
                }

                return true;
            }

            if (gestureBlocked)
                return true;

            if (touchCount == 1)
            {
                Vector2 previousPosition = previousSingleTouchPosition;
                if (!singleTouchDragging)
                {
                    Vector2 drag = firstPosition - singleTouchStartPosition;
                    if (drag.sqrMagnitude <= touchDragDeadzonePixels * touchDragDeadzonePixels)
                        return true;

                    previousPosition = singleTouchStartPosition + drag.normalized * touchDragDeadzonePixels;
                    singleTouchDragging = true;
                    lastTapTime = -1f;
                    buildingSelection?.CancelPendingTap();
                }

                PanWithPointer(previousPosition, firstPosition);
                previousSingleTouchPosition = firstPosition;
            }
            else
            {
                float distance = Vector2.Distance(firstPosition, secondPosition);
                float normalizedDelta = (distance - previousPinchDistance) / Mathf.Max(targetCamera.pixelHeight, 1);
                previousPinchDistance = distance;
                float factor = Mathf.Exp(-normalizedDelta * pinchZoomSensitivity);
                if (targetCamera.orthographic)
                    ZoomOrthographicAt(pinchPivot, factor);
                else
                    ZoomAroundScreenPoint(1f / factor, pinchPivot);
            }

            return true;
        }

        private bool WasTouchTracked(int pointerId)
        {
            return (previousTouchCount > 0 && pointerId == previousFirstTouchId)
                || (previousTouchCount > 1 && pointerId == previousSecondTouchId);
        }

        private void PanWithPointer(Vector2 previousPoint, Vector2 currentPoint)
        {
            if (!IsFinite(previousPoint) || !IsFinite(currentPoint) || previousPoint == currentPoint)
                return;

            if (!targetCamera.orthographic)
            {
                PanByScreenDelta(currentPoint - previousPoint);
                panVelocity = Vector3.zero;
                return;
            }

            float zoom = targetCamera.orthographicSize;
            Vector3 worldDelta = GetOrthographicScreenOffset(previousPoint, zoom)
                - GetOrthographicScreenOffset(currentPoint, zoom);
            SetPointerPose(targetCamera.transform.position + worldDelta, zoom);
        }

        private void ZoomOrthographicAt(Vector2 pivot, float factor)
        {
            float oldZoom = targetCamera.orthographicSize;
            float newZoom = Mathf.Clamp(oldZoom * factor, minOrthographicSize, maxOrthographicSize);
            if (!IsFinite(pivot) || !IsFinite(newZoom) || Mathf.Approximately(oldZoom, newZoom))
                return;

            Vector3 worldDelta = GetOrthographicScreenOffset(pivot, oldZoom)
                - GetOrthographicScreenOffset(pivot, newZoom);
            SetPointerPose(targetCamera.transform.position + worldDelta, newZoom);
        }

        private void SetPointerPose(Vector3 position, float size)
        {
            targetZoomValue = size;
            targetCameraPosition = ClampCameraPosition(position, size);
            targetCamera.orthographicSize = size;
            targetCamera.transform.position = targetCameraPosition;
            cameraPositionVelocity = edgeReturnVelocity = panVelocity = Vector3.zero;
            zoomValueVelocity = 0f;
            panInputThisFrame = true;
        }

        private void UpdateMouseInput()
        {
            var mouse = Mouse.current;
            if (mouse == null)
                return;

            Vector2 position = mouse.position.ReadValue();
            bool leftPressed = mouse.leftButton.isPressed;
            bool middlePressed = mouse.middleButton.isPressed;
            bool pressed = leftPressed || middlePressed;

            if (pressed && !mousePressActive)
            {
                mousePressActive = true;
                mouseDragging = !IsPointerBlocked(position, -1);
                mouseDragStarted = false;
                mouseTapEligible = leftPressed;
                mouseDragStartPosition = position;
                previousMousePosition = position;
                panVelocity = Vector3.zero;
            }
            else if (!pressed)
            {
                if (mouseDragging && mouseTapEligible && !mouseDragStarted)
                    RegisterTap(mouseDragStartPosition, position);

                mousePressActive = false;
                mouseDragging = false;
                mouseDragStarted = false;
                mouseTapEligible = false;
            }

            if (mouseDragging && pressed)
            {
                if (!mouseDragStarted)
                {
                    Vector2 drag = position - mouseDragStartPosition;
                    if (drag.sqrMagnitude <= touchDragDeadzonePixels * touchDragDeadzonePixels)
                        return;

                    previousMousePosition = mouseDragStartPosition + drag.normalized * touchDragDeadzonePixels;
                    mouseDragStarted = true;
                    lastTapTime = -1f;
                    buildingSelection?.CancelPendingTap();
                }

                PanWithPointer(previousMousePosition, position);
                previousMousePosition = position;
            }

            float scroll = mouse.scroll.ReadValue().y;
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Mathf.Abs(scroll) <= 0.001f)
            {
                // Device Simulator and older Unity editor input backends can expose
                // the wheel/trackpad delta only through the legacy input API.
                try { scroll = Input.mouseScrollDelta.y; }
                catch (System.InvalidOperationException) { /* The legacy input backend may be disabled. */ }
                catch (UnityException) { /* The legacy input backend may be disabled. */ }

                if (Mathf.Abs(scroll) <= 0.001f)
                {
                    try { scroll = Input.GetAxisRaw("Mouse ScrollWheel"); }
                    catch (System.InvalidOperationException) { /* The legacy input backend may be disabled. */ }
                    catch (UnityException) { /* The legacy input backend may be disabled. */ }
                }
            }
#endif
            if (Mathf.Abs(scroll) > 0.001f && !IsPointerBlocked(position, -1))
            {
                buildingSelection?.CancelPendingTap();
                float scrollSteps = Mathf.Abs(scroll) > 10f ? scroll / 120f : scroll;
                if (targetCamera.orthographic)
                    ZoomOrthographicAt(position, Mathf.Pow(1.1f, -scrollSteps * mouseScrollSensitivity));
                else
                    ZoomAroundScreenPoint(Mathf.Pow(1.15f, scrollSteps * mouseScrollSensitivity), position);
            }
        }

        private void UpdateKeyboardInput()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null)
            {
                zoomInHeld = false;
                zoomOutHeld = false;
                return;
            }

            Vector2 screenCenter = new Vector2(
                targetCamera.pixelRect.x + targetCamera.pixelRect.width * 0.5f,
                targetCamera.pixelRect.y + targetCamera.pixelRect.height * 0.5f);
            float step = Mathf.Max(keyboardZoomStep, 1.001f);
            bool zoomInPressed = keyboard.numpadPlusKey.isPressed || keyboard.equalsKey.isPressed;
            bool zoomOutPressed = keyboard.numpadMinusKey.isPressed || keyboard.minusKey.isPressed;

            // The editor can report a held key without reporting a press in the current frame.
            if (keyboard.numpadPlusKey.wasPressedThisFrame || keyboard.equalsKey.wasPressedThisFrame
                || (zoomInPressed && !zoomInHeld))
                ZoomAroundScreenPoint(step, screenCenter);
            if (keyboard.numpadMinusKey.wasPressedThisFrame || keyboard.minusKey.wasPressedThisFrame
                || (zoomOutPressed && !zoomOutHeld))
                ZoomAroundScreenPoint(1f / step, screenCenter);

            zoomInHeld = zoomInPressed;
            zoomOutHeld = zoomOutPressed;
        }

        public void PanByScreenDelta(Vector2 screenDelta)
        {
            if (targetCamera == null || !IsViewportReady() || !IsFinite(screenDelta)
                || screenDelta.sqrMagnitude <= 0.000001f)
                return;

            Vector2 screenCenter = new Vector2(
                targetCamera.pixelRect.x + targetCamera.pixelRect.width * 0.5f,
                targetCamera.pixelRect.y + targetCamera.pixelRect.height * 0.5f);
            Vector3 before = GetWorldPointOnContentPlane(screenCenter);
            Vector3 after = GetWorldPointOnContentPlane(screenCenter + screenDelta);
            Vector3 previousPosition = targetCameraPosition;
            targetCameraPosition = ApplyRubberBandPosition(
                targetCameraPosition - (after - before) * panSensitivity,
                targetZoomValue);

            float deltaTime = Time.unscaledDeltaTime;
            if (deltaTime > 0.000001f)
            {
                Vector3 appliedDelta = targetCameraPosition - previousPosition;
                Vector3 measuredVelocity = appliedDelta / deltaTime;
                float blend = 1f - Mathf.Exp(-deltaTime / Mathf.Max(panVelocitySmoothingTime, 0.001f));
                panVelocity = Vector3.Lerp(panVelocity, measuredVelocity, blend);
                if (appliedDelta.sqrMagnitude <= 0.000001f)
                    panVelocity = Vector3.zero;
            }

            panInputThisFrame = true;
        }

        private void ApplyPanInertia()
        {
            if (panInputThisFrame || panVelocity.sqrMagnitude <= 0.000001f)
                return;

            float deltaTime = Time.unscaledDeltaTime;
            if (deltaTime <= 0.000001f)
                return;

            Vector3 previousPosition = targetCameraPosition;
            Vector3 velocity = Vector3.ClampMagnitude(panVelocity, maxPanInertiaSpeed);
            targetCameraPosition = ApplyRubberBandPosition(
                targetCameraPosition + velocity * deltaTime,
                targetZoomValue);

            if ((targetCameraPosition - previousPosition).sqrMagnitude <= 0.000001f)
            {
                panVelocity = Vector3.zero;
                return;
            }

            panVelocity *= Mathf.Exp(-panInertiaDamping * deltaTime);
        }

        public void ZoomAroundScreenPoint(float ratio, Vector2 screenPoint)
        {
            if (targetCamera == null || !IsViewportReady() || ratio <= 0f || !IsFinite(ratio)
                || !IsFinite(screenPoint))
                return;

            if (targetCamera.orthographic)
            {
                ZoomOrthographicAt(screenPoint, Mathf.Pow(ratio, -zoomSensitivity));
            }
            else
            {
                float oldDistance = targetZoomValue;
                float newDistance = Mathf.Clamp(
                    oldDistance / Mathf.Pow(ratio, zoomSensitivity),
                    minPerspectiveDistance,
                    maxPerspectiveDistance);
                targetZoomValue = newDistance;
            }
        }

        /// <summary>
        /// Smoothly centers the camera on a world point. This is useful for
        /// double-tap focus and for future bottleneck/building notifications.
        /// </summary>
        public void FocusOnWorldPoint(Vector3 worldPoint, float zoomValue = -1f)
        {
            if (targetCamera == null)
                return;

            Vector3 right = targetCamera.transform.right;
            Vector3 up = targetCamera.transform.up;
            float currentCameraX = Vector3.Dot(targetCameraPosition, right);
            float currentCameraY = Vector3.Dot(targetCameraPosition, up);
            float targetWorldX = Vector3.Dot(worldPoint, right);
            float targetWorldY = Vector3.Dot(worldPoint, up);

            Vector3 focusedPosition = targetCameraPosition
                + right * (targetWorldX - currentCameraX)
                + up * (targetWorldY - currentCameraY);

            if (zoomValue > 0f)
            {
                targetZoomValue = targetCamera.orthographic
                    ? Mathf.Clamp(zoomValue, minOrthographicSize, maxOrthographicSize)
                    : Mathf.Clamp(zoomValue, minPerspectiveDistance, maxPerspectiveDistance);
            }

            targetCameraPosition = ClampCameraPosition(focusedPosition, targetZoomValue);
            panVelocity = Vector3.zero;
            edgeReturnVelocity = Vector3.zero;
            cameraPositionVelocity = Vector3.zero;
            zoomValueVelocity = 0f;
        }

        private void FocusOnScreenPoint(Vector2 screenPoint)
        {
            Vector3 worldPoint = GetWorldPointOnContentPlane(screenPoint);
            float focusedZoom = targetZoomValue;

            if (targetCamera.orthographic)
            {
                if (targetZoomValue > minOrthographicSize + 0.01f)
                {
                    zoomBeforeDoubleTap = targetZoomValue;
                    focusedZoom = targetZoomValue * doubleTapZoomScale;
                }
                else if (zoomBeforeDoubleTap > 0f)
                {
                    focusedZoom = zoomBeforeDoubleTap;
                    zoomBeforeDoubleTap = -1f;
                }
            }

            FocusOnWorldPoint(worldPoint, focusedZoom);
        }

        private void RegisterTap(Vector2 start, Vector2 screenPosition)
        {
            if (Vector2.Distance(start, screenPosition) > touchDragDeadzonePixels
                || IsPointerBlocked(screenPosition, -1))
            {
                lastTapTime = -1f;
                return;
            }

            if (buildingSelection == null) buildingSelection = FindAnyObjectByType<UI.BuildingSelectionController>();
            if (buildingSelection != null && buildingSelection.TryTapAt(start, screenPosition))
            {
                lastTapTime = -1f;
                return;
            }

            float now = Time.unscaledTime;
            bool isDoubleTap = lastTapTime >= 0f
                && now - lastTapTime <= doubleTapMaxDelay
                && Vector2.Distance(screenPosition, lastTapPosition) <= doubleTapMaxDistancePixels;

            if (isDoubleTap)
            {
                FocusOnScreenPoint(screenPosition);
                lastTapTime = -1f;
                return;
            }

            lastTapTime = now;
            lastTapPosition = screenPosition;
        }

        private void ApplyEdgeReturn()
        {
            if (!hasWorldBounds)
                return;

            Vector3 constrainedPosition = ClampCameraPosition(targetCameraPosition, targetZoomValue);
            if ((constrainedPosition - targetCameraPosition).sqrMagnitude <= 0.000001f)
            {
                targetCameraPosition = constrainedPosition;
                edgeReturnVelocity = Vector3.zero;
                return;
            }

            targetCameraPosition = Vector3.SmoothDamp(
                targetCameraPosition,
                constrainedPosition,
                ref edgeReturnVelocity,
                edgeReturnSmoothTime,
                Mathf.Infinity,
                Time.unscaledDeltaTime);
        }

        private Vector3 ApplyRubberBandPosition(Vector3 position, float zoomValue)
        {
            if (!hasWorldBounds || edgeRubberBandDistance <= 0f)
                return ClampCameraPosition(position, zoomValue);

            GetCameraPositionLimits(position, zoomValue, out Vector3 right, out Vector3 up,
                out float minX, out float maxX, out float minY, out float maxY);

            float cameraX = Vector3.Dot(position, right);
            float cameraY = Vector3.Dot(position, up);
            float rubberX = ApplyRubberBandAxis(cameraX, minX, maxX);
            float rubberY = ApplyRubberBandAxis(cameraY, minY, maxY);

            return position
                + right * (rubberX - cameraX)
                + up * (rubberY - cameraY);
        }

        private float ApplyRubberBandAxis(float value, float min, float max)
        {
            if (min > max)
                return (min + max) * 0.5f;

            // Keep the camera centre inside the valid limits at all times.
            // The resistance zone provides the elastic feel without ever
            // exposing pixels outside the background.
            if (value <= min)
                return min;

            if (value >= max)
                return max;

            float edgeZone = Mathf.Min(edgeRubberBandDistance, (max - min) * 0.25f);
            if (edgeZone <= 0.0001f)
                return value;

            if (value < min + edgeZone)
            {
                float normalized = (value - min) / edgeZone;
                float eased = Mathf.SmoothStep(0f, 1f, normalized);
                float resisted = Mathf.Lerp(normalized, eased, edgeRubberBandStrength);
                return min + resisted * edgeZone;
            }

            if (value > max - edgeZone)
            {
                float normalized = (max - value) / edgeZone;
                float eased = Mathf.SmoothStep(0f, 1f, normalized);
                float resisted = Mathf.Lerp(normalized, eased, edgeRubberBandStrength);
                return max - resisted * edgeZone;
            }

            return Mathf.Clamp(value, min, max);
        }

        private Vector3 ClampCameraPosition(Vector3 position, float zoomValue)
        {
            if (!hasWorldBounds)
                return position;

            GetCameraPositionLimits(position, zoomValue, out Vector3 right, out Vector3 up,
                out float minX, out float maxX, out float minY, out float maxY);
            float cameraX = Vector3.Dot(position, right);
            float cameraY = Vector3.Dot(position, up);
            float clampedX = ClampAxis(cameraX, minX, maxX);
            float clampedY = ClampAxis(cameraY, minY, maxY);

            return position + right * (clampedX - cameraX) + up * (clampedY - cameraY);
        }

        private void GetCameraPositionLimits(
            Vector3 position,
            float zoomValue,
            out Vector3 right,
            out Vector3 up,
            out float minX,
            out float maxX,
            out float minY,
            out float maxY)
        {
            right = targetCamera.transform.right;
            up = targetCamera.transform.up;
            float halfHeight;
            float halfWidth;

            if (targetCamera.orthographic)
            {
                halfHeight = zoomValue;
                halfWidth = zoomValue * targetCamera.aspect;
            }
            else
            {
                float depth = Mathf.Max(Vector3.Dot(worldBounds.center - position, targetCamera.transform.forward), 0.01f);
                halfHeight = depth * Mathf.Tan(targetCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
                halfWidth = halfHeight * targetCamera.aspect;
            }

            GetProjectedWorldBounds(right, up, out float worldMinX, out float worldMaxX,
                out float worldMinY, out float worldMaxY);
            minX = worldMinX + halfWidth;
            maxX = worldMaxX - halfWidth;
            minY = worldMinY + halfHeight;
            maxY = worldMaxY - halfHeight;
        }

        private void GetProjectedWorldBounds(Vector3 right, Vector3 up, out float minX, out float maxX, out float minY, out float maxY)
        {
            minX = float.PositiveInfinity;
            maxX = float.NegativeInfinity;
            minY = float.PositiveInfinity;
            maxY = float.NegativeInfinity;

            Vector3 min = worldBounds.min;
            Vector3 max = worldBounds.max;
            for (int x = 0; x <= 1; x++)
            {
                for (int y = 0; y <= 1; y++)
                {
                    for (int z = 0; z <= 1; z++)
                    {
                        Vector3 corner = new Vector3(
                            x == 0 ? min.x : max.x,
                            y == 0 ? min.y : max.y,
                            z == 0 ? min.z : max.z);
                        float projectedX = Vector3.Dot(corner, right);
                        float projectedY = Vector3.Dot(corner, up);
                        minX = Mathf.Min(minX, projectedX);
                        maxX = Mathf.Max(maxX, projectedX);
                        minY = Mathf.Min(minY, projectedY);
                        maxY = Mathf.Max(maxY, projectedY);
                    }
                }
            }
        }

        private static float ClampAxis(float value, float min, float max)
        {
            return min > max ? (min + max) * 0.5f : Mathf.Clamp(value, min, max);
        }

        private Vector3 GetWorldPointOnContentPlane(Vector2 screenPoint)
        {
            float depth = Vector3.Dot(worldBounds.center - targetCamera.transform.position, targetCamera.transform.forward);
            depth = Mathf.Max(depth, 0.01f);
            return targetCamera.ScreenToWorldPoint(new Vector3(screenPoint.x, screenPoint.y, depth));
        }

        private Vector3 GetOrthographicScreenOffset(Vector2 screenPoint, float orthographicSize)
        {
            Rect pixelRect = targetCamera.pixelRect;
            float normalizedX = ((screenPoint.x - pixelRect.xMin) / Mathf.Max(pixelRect.width, 1f) - 0.5f) * 2f;
            float normalizedY = ((screenPoint.y - pixelRect.yMin) / Mathf.Max(pixelRect.height, 1f) - 0.5f) * 2f;
            return targetCamera.transform.right * (normalizedX * orthographicSize * targetCamera.aspect)
                + targetCamera.transform.up * (normalizedY * orthographicSize);
        }

        private float GetPerspectiveDistance()
        {
            return Mathf.Max(Vector3.Distance(targetCamera.transform.position, worldBounds.center), 0.01f);
        }

        private void ApplyPerspectiveZoom()
        {
            Vector3 focus = hasWorldBounds ? worldBounds.center : targetCamera.transform.position + targetCamera.transform.forward * targetZoomValue;
            Vector3 direction = (targetCamera.transform.position - focus).normalized;
            if (direction.sqrMagnitude < 0.0001f)
                direction = -targetCamera.transform.forward;

            float currentDistance = Mathf.SmoothDamp(
                Vector3.Distance(targetCamera.transform.position, focus),
                targetZoomValue,
                ref zoomValueVelocity,
                zoomSmoothTime,
                Mathf.Infinity,
                Time.unscaledDeltaTime);
            targetCamera.transform.position = focus + direction * currentDistance;
        }

        private void ResetGestureState()
        {
            previousTouchCount = 0;
            previousSingleTouch = null;
            gestureBlocked = false;
            singleTouchDragging = false;
            touchTapEligible = false;
            edgeReturnVelocity = Vector3.zero;
        }

        private bool IsViewportReady()
        {
            if (targetCamera == null)
                return false;

            Rect pixelRect = targetCamera.pixelRect;
            return pixelRect.width > 0f
                && pixelRect.height > 0f
                && IsFinite(targetCamera.aspect)
                && targetCamera.aspect > 0f;
        }

        private void RestoreFiniteCameraState()
        {
            if (!IsFinite(configuredMaxOrthographicSize) || configuredMaxOrthographicSize <= 0f)
                configuredMaxOrthographicSize = Mathf.Max(maxOrthographicSize, minOrthographicSize);

            if (!IsFinite(maxOrthographicSize) || maxOrthographicSize < minOrthographicSize)
                maxOrthographicSize = Mathf.Max(configuredMaxOrthographicSize, minOrthographicSize);

            if (!IsFinite(targetCameraPosition))
                targetCameraPosition = targetCamera.transform.position;

            if (!IsFinite(targetZoomValue) || targetZoomValue <= 0f)
            {
                targetZoomValue = targetCamera.orthographic
                    ? Mathf.Clamp(targetCamera.orthographicSize, minOrthographicSize, maxOrthographicSize)
                    : Mathf.Clamp(GetPerspectiveDistance(), minPerspectiveDistance, maxPerspectiveDistance);
            }

            if (!IsFinite(cameraPositionVelocity))
                cameraPositionVelocity = Vector3.zero;
            if (!IsFinite(edgeReturnVelocity))
                edgeReturnVelocity = Vector3.zero;
            if (!IsFinite(panVelocity))
                panVelocity = Vector3.zero;
            if (!IsFinite(zoomValueVelocity))
                zoomValueVelocity = 0f;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(Vector2 value)
        {
            return IsFinite(value.x) && IsFinite(value.y);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private bool IsPointerBlocked(Vector2 screenPosition, int pointerId)
        {
            var eventSystem = EventSystem.current;
            if (eventSystem == null)
                return false;

            var pointerData = new PointerEventData(eventSystem)
            {
                position = screenPosition,
                pointerId = pointerId
            };

            raycastResults.Clear();
            eventSystem.RaycastAll(pointerData, raycastResults);

            foreach (var raycast in raycastResults)
            {
                if (raycast.gameObject == null)
                    continue;

                Transform raycastTransform = raycast.gameObject.transform;
                bool ownsUiGesture = raycastTransform.GetComponentInParent<ScrollRect>() != null
                    || ExecuteEvents.GetEventHandler<IDragHandler>(raycast.gameObject) != null;
                if (ownsUiGesture)
                    return true;

                bool isWorldCanvasGraphic = worldCanvasTransform != null
                    && (raycastTransform == worldCanvasTransform || raycastTransform.IsChildOf(worldCanvasTransform));

                if (isWorldCanvasGraphic)
                    continue;

                return true;
            }

            return false;
        }
    }
}
