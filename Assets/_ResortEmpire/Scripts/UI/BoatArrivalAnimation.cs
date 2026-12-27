using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using UnityEngine;

namespace ResortEmpire.UI
{
    /// <summary>
    /// Presentation-only arrival movement for the guest boat.
    /// The boat sails in once per wave when it starts. Pausing the wave, the pause menu or
    /// minimizing the app only freezes a boat that is still sailing; a docked boat stays docked.
    /// A wave that is already running when the island appears (a restored save) shows the boat
    /// at the dock without replaying the arrival. Uses BoatIdleAnimation for water effects.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class BoatArrivalAnimation : MonoBehaviour
    {
        // One long frame (returning from the background, a hitch) must not skip the arrival.
        private const float MaxFrameStep = 0.1f;

        [SerializeField]
        private RectTransform boatRoot;

        [SerializeField]
        private BoatIdleAnimation boatIdleAnimation;

        [SerializeField]
        private BoatArrivalSignal arrivalSignal;

        [SerializeField]
        private CanvasGroup boatVisibility;

        [SerializeField, Min(0.1f)]
        private float arrivalDuration = 2.5f;

        [SerializeField]
        private Vector2 startMargin = new Vector2(220f, 180f);

        private readonly BoatArrivalStateMachine state = new BoatArrivalStateMachine();
        private IResortGameplayUiFacade gameplayFacade;
        private bool subscribed;
        private bool poseCaptured;
        private float elapsed;
        private Vector2 dockPosition;
        private Quaternion dockRotation;
        private Vector2 startPosition;

        public bool IsMoving => state.Presence == BoatPresence.Sailing && !state.Frozen;

        /// <summary>Where the boat is for the current wave.</summary>
        public BoatPresence Presence => state.Presence;

        private void Awake()
        {
            CacheReferences();
            CaptureDockPose();
        }

        private void OnEnable()
        {
            CacheReferences();
            if (arrivalSignal != null)
                arrivalSignal.ManualSimulationStep += AdvanceArrival;
            BindToGameplay();
            SynchronizeImmediately();
        }

        private void OnDisable()
        {
            if (arrivalSignal != null)
                arrivalSignal.ManualSimulationStep -= AdvanceArrival;
            UnbindFromGameplay();
            ApplyCommand(state.Apply(GamePhase.AWAITING_WAVE));
            ShowHidden();
        }

        private void OnDestroy()
        {
            UnbindFromGameplay();
        }

        private void Update() => AdvanceArrival(Time.unscaledDeltaTime);

        private void AdvanceArrival(float deltaTime)
        {
            if (!IsMoving || boatRoot == null
                || gameplayFacade is ResortGameplayBootstrap gameplay && !gameplay.CanAnimateTourists)
                return;

            elapsed += Mathf.Min(deltaTime, MaxFrameStep);
            var normalizedTime = Mathf.Clamp01(elapsed / Mathf.Max(0.1f, arrivalDuration));
            var easedTime = Mathf.SmoothStep(0f, 1f, normalizedTime);
            boatRoot.anchoredPosition = Vector2.LerpUnclamped(startPosition, dockPosition, easedTime);

            // SmoothStep's relative speed rises and falls as 4t(1-t).
            // Finish fading the wake before docking, while the boat is still moving.
            float speed = 4f * normalizedTime * (1f - normalizedTime);
            float braking = Mathf.InverseLerp(0.60f, 0.86f, normalizedTime);
            float wakeFade = 1f - Mathf.SmoothStep(0f, 1f, braking);
            boatIdleAnimation?.SetSplashIntensity(speed * speed * wakeFade);

            if (normalizedTime >= 1f && state.CompleteArrival())
            {
                PlaceAtDock();
                arrivalSignal?.NotifyArrived(true);
            }
        }

        private void CacheReferences()
        {
            if (boatRoot == null)
                boatRoot = GetComponent<RectTransform>();
            if (boatIdleAnimation == null)
                boatIdleAnimation = GetComponentInChildren<BoatIdleAnimation>();
            if (arrivalSignal == null)
                arrivalSignal = GetComponent<BoatArrivalSignal>();
            if (boatVisibility == null)
                boatVisibility = GetComponent<CanvasGroup>();
        }

        private void CaptureDockPose()
        {
            // The authored scene position is the dock. Capture it once, while the boat is still there.
            if (boatRoot == null || poseCaptured)
                return;

            dockPosition = boatRoot.anchoredPosition;
            dockRotation = boatRoot.localRotation;
            poseCaptured = true;
        }

        private void BindToGameplay()
        {
            if (subscribed)
                return;

            gameplayFacade = FindAnyObjectByType<ResortGameplayBootstrap>();
            if (gameplayFacade == null)
                return;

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

        private void SynchronizeImmediately()
        {
            var phase = gameplayFacade == null ? GamePhase.AWAITING_WAVE : gameplayFacade.CurrentPhase;
            ApplyCommand(state.Apply(phase));
            if (state.Presence == BoatPresence.Hidden)
                ShowHidden();
        }

        private void HandleStateChanged(GamePhase previousState, GamePhase nextState)
        {
            ApplyCommand(state.Apply(nextState));
            boatIdleAnimation?.SetMoving(IsMoving);
        }

        private void ApplyCommand(BoatCommand command)
        {
            switch (command)
            {
                case BoatCommand.StartSailing:
                    StartSailing();
                    break;
                case BoatCommand.DockImmediately:
                    PlaceAtDock();
                    // Guests of a running wave are already ashore; the arrival is not replayed.
                    arrivalSignal?.NotifyArrived(false);
                    break;
                case BoatCommand.Hide:
                    ShowHidden();
                    break;
            }
        }

        private void StartSailing()
        {
            if (boatRoot == null)
                return;

            CaptureDockPose();
            startPosition = CalculateStartPosition();
            arrivalSignal?.BeginArrival();
            SetBoatVisible(true);
            boatRoot.anchoredPosition = startPosition;
            boatRoot.localRotation = dockRotation;
            elapsed = 0f;
            boatIdleAnimation?.SetSplashIntensity(0f);
            boatIdleAnimation?.SetMoving(true);
        }

        private void PlaceAtDock()
        {
            if (boatRoot != null)
            {
                boatRoot.anchoredPosition = dockPosition;
                boatRoot.localRotation = dockRotation;
            }

            elapsed = 0f;
            SetBoatVisible(true);
            boatIdleAnimation?.SetMoving(false);
        }

        private void ShowHidden()
        {
            if (boatRoot != null && poseCaptured)
            {
                boatRoot.anchoredPosition = dockPosition;
                boatRoot.localRotation = dockRotation;
            }

            elapsed = 0f;
            SetBoatVisible(false);
            boatIdleAnimation?.SetMoving(false);
            arrivalSignal?.ResetArrival();
        }

        private Vector2 CalculateStartPosition()
        {
            var parent = boatRoot == null ? null : boatRoot.parent as RectTransform;
            if (parent == null)
                return dockPosition + new Vector2(900f, -700f);

            var bounds = parent.rect;
            var halfBoatSize = boatRoot.rect.size * 0.5f;
            return new Vector2(
                bounds.xMax + startMargin.x + halfBoatSize.x,
                bounds.yMin - startMargin.y - halfBoatSize.y);
        }

        private void SetBoatVisible(bool visible)
        {
            if (boatVisibility == null)
                return;

            boatVisibility.alpha = visible ? 1f : 0f;
            boatVisibility.interactable = visible;
            boatVisibility.blocksRaycasts = visible;
        }
    }
}
