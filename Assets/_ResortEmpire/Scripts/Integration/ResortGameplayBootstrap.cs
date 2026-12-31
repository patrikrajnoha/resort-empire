using UnityEngine.InputSystem;
using System;
using System.Collections.Generic;
using System.IO;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Staff;
using ResortEmpire.Gameplay.Waves;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>
    /// Scene-level owner for the one canonical Resort gameplay runtime.
    /// Without an injected dependency source it remains safely unconfigured.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class ResortGameplayBootstrap : MonoBehaviour, IResortGameplayUiFacade, ISuddenRushUiFacade
    {
        private const double ActiveWaveAutosaveInterval = 10d;
        private const double ActiveWaveAutosaveRetryInterval = 1d;
        private static ResortGameplayBootstrap activeInstance;

        [SerializeField]
        private MonoBehaviour dependencySourceBehaviour;

        [SerializeField]
        private bool advanceSimulation = true;

        [Tooltip("Optional override implementing IEnergyBoostService. The progression runtime provides the default.")]
        [SerializeField] private MonoBehaviour energyBoostBehaviour;

        private GameState gameState;
        private SimulationClock simulationClock;
        private WorkerManager workerManager;
        private WaveManager waveManager;
        private IWaveDefinitionProvider waveDefinitionProvider;
        private ProgressionConfig progressionConfig;
        private string configurationDiagnostic;
        private bool runtimeInitialized;
        private ResortProgressionRuntime progression;
        private GameplayAnalytics analytics;
        private IProgressionPersistence progressionPersistence;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private int debugPresetWave;
        private int debugSimulationSpeed = 1;
        private bool debugCompleteOnResume;
        private DebugWaveReport.StartSnapshot debugWaveStart;
        internal DebugWaveReport DebugLastWaveReport { get; private set; }
#endif
        [Tooltip("Seconds between automatic progression checkpoints. Uses unscaled time.")]
        [SerializeField, Min(1f)] private float autosaveIntervalSeconds = 60f;
        private float nextAutosaveAt;
        private bool autosaveInProgress;
        private bool applicationSuspended;
        private bool pausedByApplication;
        private double nextActiveWaveAutosaveTime;
        private bool activeWaveAutosaveFailed;

        public bool IsConfigured => waveManager != null && workerManager != null;
        public bool IsAwaitingWaveResume { get; private set; }
        public string ConfigurationDiagnostic => configurationDiagnostic;
        public GamePhase CurrentPhase => gameState == null ? GamePhase.AWAITING_WAVE : gameState.CurrentState;
        public double SimulationTime => simulationClock == null ? 0d : simulationClock.CurrentTime;
        public double ArrivalWindowElapsed => waveManager == null ? 0d : waveManager.ArrivalWindowElapsed;
        public double ActiveWaveElapsed => waveManager?.ArrivalElapsed ?? 0d;
        public int CurrentWaveId => waveManager?.CurrentWaveId ?? 0;
        public WaveSnapshot CurrentWaveSnapshot => waveManager == null ? null : waveManager.CaptureSnapshot();
        internal WaveSnapshot ReadTouristWaveSnapshot() =>
            waveManager?.CaptureSnapshot(includeCompletionRecords: false, includeLiveUnits: true);
        internal WaveManager TouristWave => waveManager;
        internal TouristVisualSpawner TouristPresentation { get; set; }
        public bool CanAnimateTourists => !applicationSuspended && Time.timeScale > 0f
            && progression?.IsEnergyVideoOpen != true;
        public (int Served, int Total) ReadWaveServiceProgress()
        {
            var wave = CurrentWaveSnapshot;
            return wave == null ? (0, 0) : (wave.CompletedUnits, wave.DemandTotal);
        }
        public IReadOnlyList<(BuildingId Building, int Occupied, int Capacity)> ReadWaveOccupancy()
        {
            var wave = waveManager?.CaptureSnapshot(includeCompletionRecords: false);
            if (wave == null) return Array.Empty<(BuildingId, int, int)>();
            var occupancy = new (BuildingId, int, int)[wave.Needs.Count];
            for (var i = 0; i < occupancy.Length; i++)
            {
                var need = wave.Needs[i];
                occupancy[i] = (need.BuildingId, need.ActiveServiceCount, need.Capacity);
            }
            return occupancy;
        }

        public IReadOnlyList<WorkerAssignmentSnapshot> CurrentWorkerAssignments =>
            workerManager == null ? EmptyWorkerAssignments : workerManager.Assignments;
        public ResourceSnapshot Resources => progression == null ? default : progression.Resources;
        public ReputationMilestone? NextReputationMilestone => progression?.NextReputationMilestone;
        public bool HasReachedReputationMilestone(string milestoneId) =>
            progression?.HasReachedReputationMilestone(milestoneId) == true;
        public IReadOnlyList<BuildingStateSnapshot> Buildings => progression == null
            ? Array.Empty<BuildingStateSnapshot>() : progression.Buildings.States;
        public WaveResult CurrentWaveResult => progression?.CurrentWaveResult;
        public string PersistenceDiagnostic => progression?.PersistenceDiagnostic;
        public int CompletedWaves => progression?.ClaimedWaves ?? 0;
        /// <summary>Changes whenever a progression runtime is bound, including same-profile reloads.</summary>
        public int ProgressionRevision { get; private set; }
        public string ProfileId => progression?.ProfileId;
        public TutorialMilestone Tutorial => progression?.Tutorial ?? TutorialMilestone.Welcome;
        public bool TutorialTabletStarted => progression?.TutorialTabletStarted == true;
        public bool TutorialWorkerPracticed => progression?.TutorialWorkerPracticed == true;
        public IslandTutorialTip SeenIslandTutorialTips => progression?.SeenIslandTutorialTips ?? IslandTutorialTip.None;
        public bool HasPendingTutorialSave => progression?.HasPendingTutorialSave == true;
        public bool HasUnsavedProgressForCloudRestore() => progression == null || progression.HasUnsavedProgress;
        public bool IsUsingLocalSaveSlot(string root, int slot) =>
            progressionPersistence is JsonFileProgressionPersistence file &&
            string.Equals(file.FilePath, Path.GetFullPath(SaveSlotStorage.GetSlotPath(root, slot)), StringComparison.OrdinalIgnoreCase);
        public int TotalWaves => progression?.TotalWaves ?? 0;
        public ProgressionConfig ProgressionConfiguration => progressionConfig?.Copy();
        public int EnergyBoostCost => progression?.EnergyBoostCost ?? 0;
        public int OptionalEnergyReward => progression?.OptionalEnergyReward ?? 0;
        public double OptionalEnergyVideoSeconds => progression?.OptionalEnergyVideoSeconds ?? 0d;
        public bool HasUsedEnergyBoost(BuildingId buildingId) => waveManager?.HasUsedServiceBoost(buildingId) ?? false;
        public double EnergyBoostRemaining(BuildingId buildingId) => waveManager?.ServiceBoostRemaining(buildingId) ?? 0d;

        public SuddenRushNotice CurrentSuddenRush
        {
            get
            {
                if (CurrentPhase != GamePhase.WAVE_ACTIVE && CurrentPhase != GamePhase.WAVE_PAUSED)
                    return default;
                var rush = waveManager?.CaptureSuddenRush();
                return rush == null || rush.NotificationDismissed ? default
                    : new SuddenRushNotice(rush.EventId, rush.BuildingId, rush.DemandUnits, rush.Duration);
            }
        }

        public ResortGameplayCommandResult TryDismissSuddenRush(string eventId) =>
            waveManager != null && waveManager.TryDismissSuddenRush(eventId)
                ? ResortGameplayCommandResult.Success()
                : ResortGameplayCommandResult.Rejected("This Sudden Rush notification is no longer available.");

        public ResortGameplayCommandResult GetEnergyBoostAvailability(BuildingId buildingId)
        {
            if (!IsConfigured || CurrentPhase != GamePhase.WAVE_ACTIVE)
                return ResortGameplayCommandResult.Rejected("Energy boosts are available while the wave is running.");
            var restriction = waveManager.ServiceBoostRestriction(buildingId);
            if (restriction != null) return ResortGameplayCommandResult.Rejected(restriction);
            if (energyBoostBehaviour is IEnergyBoostService boost) return boost.GetAvailability(buildingId);
            if (progression == null) return ResortGameplayCommandResult.Unavailable("Energy boost unavailable.");
            restriction = progression.EnergyBoostRestriction(buildingId);
            return restriction == null ? ResortGameplayCommandResult.Success() : ResortGameplayCommandResult.Rejected(restriction);
        }

        public bool CanEarnEnergyForBoost(BuildingId buildingId) =>
            IsConfigured && CurrentPhase == GamePhase.WAVE_ACTIVE && !applicationSuspended
            && energyBoostBehaviour is not IEnergyBoostService && progression != null
            && progression.OptionalEnergyRestriction(buildingId) == null;

        public ResortGameplayCommandResult TryStartEnergyVideo(BuildingId buildingId, out Guid attempt)
        {
            var started = Guid.Empty;
            var result = !CanEarnEnergyForBoost(buildingId)
                ? ResortGameplayCommandResult.Rejected("The optional Energy video is unavailable.")
                : ProgressionCommand(() => progression.TryStartEnergyVideo(buildingId, out started));
            attempt = started;
            return result;
        }

        public double? EnergyVideoRemaining(Guid attempt) => progression?.EnergyVideoRemaining(attempt);
        public void CancelEnergyVideo(Guid attempt) => progression?.CancelEnergyVideo(attempt);
        public ResortGameplayCommandResult TryClaimEnergyVideo(Guid attempt) =>
            ProgressionCommand(() => progression.TryClaimEnergyVideo(attempt));

        public ResortGameplayCommandResult TryUseEnergyBoost(BuildingId buildingId) =>
            TryUseEnergyBoost(buildingId, null);

        public ResortGameplayCommandResult TryUseEnergyBoost(BuildingId buildingId, string dismissRushId)
        {
            var availability = GetEnergyBoostAvailability(buildingId);
            if (!availability.Succeeded) return availability;
            if (!(energyBoostBehaviour is IEnergyBoostService boost))
                return ProgressionCommand(() => progression.TryUseEnergyBoost(buildingId, dismissRushId));
            var result = boost.TryUseBoost(buildingId);
            if (result.Succeeded && dismissRushId != null) TryDismissSuddenRush(dismissRushId);
            return result;
        }

        public WaveForecast NextWaveForecast
        {
            get
            {
                var next = progression?.GetNextWave();
                return next == null ? default : new WaveForecast(next);
            }
        }

        public event Action<GamePhase, GamePhase> StateChanged;
        public event Action<NeedCompletionRecord> NeedCompleted;
        public event Action<WaveSnapshot> WaveCompleted;
        public event Action<WorkerAssignmentChange> WorkerAssignmentChanged;
        public event Action<ResourceSnapshot> ResourcesChanged;
        public event Action<IReadOnlyList<BuildingStateSnapshot>> BuildingsChanged;
        public event Action<WaveResult> WaveResultReady;
        /// <summary>A committed economy action (purchase, upgrade, Energy Boost, reward claim). Raised once per commit.</summary>
        public event Action<ProgressionTransaction> TransactionCommitted;

        private static IReadOnlyList<WorkerAssignmentSnapshot> EmptyWorkerAssignments { get; } =
            new WorkerAssignmentSnapshot[0];

        private void Awake()
        {
            if (!ClaimRuntimeOwnership())
                return;

            EnsureBaseRuntime();
            if (dependencySourceBehaviour == null)
            {
                SetUnconfigured("No IResortGameplayDependencySource is assigned; gameplay runtime is not configured.");
                return;
            }

            ReadVipDependencies(dependencySourceBehaviour as IResortVipDependencySource);
            var productionSource = dependencySourceBehaviour as IResortProgressionDependencySource;
            if (productionSource != null)
            {
                try { TryConfigureProgression(productionSource.ProgressionConfig, productionSource.CreatePersistence()); }
                catch (Exception exception) when (IsConfigurationFailure(exception))
                { SetUnconfigured("Gameplay configuration failed: " + exception.Message); }
                return;
            }
            var dependencySource = dependencySourceBehaviour as IResortGameplayDependencySource;
            if (dependencySource == null)
            {
                SetUnconfigured("Assigned dependency source does not implement IResortGameplayDependencySource.");
                return;
            }

            TryConfigure(dependencySource);
        }

        private void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!DebugModalState.BlocksInput && (Keyboard.current?.rKey.wasPressedThisFrame == true))
            {
                var result = TryDebugSelectWave(1, reset: true);
                if (!result.Succeeded) Debug.LogWarning(result.Message, this);
                return;
            }
#endif
            if (progression?.IsEnergyVideoOpen == true)
            {
                if (!applicationSuspended && Time.timeScale > 0f)
                    progression.AdvanceEnergyVideo(Time.unscaledDeltaTime);
                return;
            }
            AdvanceVipVisit(Time.deltaTime);
            RunPeriodicAutosave();
            AdvanceFrame(Time.deltaTime);
        }

        private void AdvanceFrame(float deltaSeconds)
        {
            if (!IsConfigured || !advanceSimulation || applicationSuspended)
                return;

            if (CurrentPhase != GamePhase.WAVE_INCOMING && CurrentPhase != GamePhase.WAVE_ACTIVE)
                return;

            if (deltaSeconds <= 0f)
                return;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (debugCompleteOnResume)
            {
                if (GameSessionNavigator.IsTransitioning || Time.timeScale <= 0f) return;
                var result = TryDebugCompleteWave();
                if (!result.Succeeded) Debug.LogWarning(result.Message, this);
                return;
            }
            AdvanceWaveSimulation((double)deltaSeconds * debugSimulationSpeed);
#else
            AdvanceWaveSimulation(deltaSeconds);
#endif
            SaveActiveWaveIfDue();
        }

        private void SaveActiveWaveIfDue()
        {
            if (progression == null || CurrentPhase != GamePhase.WAVE_ACTIVE
                || simulationClock.CurrentTime < nextActiveWaveAutosaveTime)
                return;

            var saved = progression.TrySaveProgress();
            nextActiveWaveAutosaveTime = simulationClock.CurrentTime
                + (saved ? ActiveWaveAutosaveInterval : ActiveWaveAutosaveRetryInterval);
            if (!saved && !activeWaveAutosaveFailed)
                Debug.LogWarning("[Wave Autosave] " + progression.LastCommandError, this);
            activeWaveAutosaveFailed = !saved;
        }

        private void RunPeriodicAutosave()
        {
            if (autosaveInProgress || !IsConfigured || progression == null || applicationSuspended
                || CurrentPhase == GamePhase.WAVE_ACTIVE
                || Time.realtimeSinceStartup < nextAutosaveAt) return;
            nextAutosaveAt = Time.realtimeSinceStartup + Mathf.Max(1f, autosaveIntervalSeconds);
            if (!(progressionPersistence is JsonFileProgressionPersistence local)) return;
            var activeSlot = SaveSlotStorage.GetActiveSlot(ResortSaveLocation.Root);
            var activePath = Path.GetFullPath(SaveSlotStorage.GetSlotPath(ResortSaveLocation.Root, activeSlot));
            if (!string.Equals(local.FilePath, activePath, StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogWarning("[AutoSave] Deferred until safe checkpoint: active slot does not match the loaded save.", this);
                return;
            }
            if (CurrentPhase == GamePhase.WAVE_INCOMING
                || (CurrentPhase == GamePhase.WAVE_PAUSED && !progression.CanSaveActiveWave))
            {
                Debug.Log("[AutoSave] Deferred until safe checkpoint", this);
                return;
            }
            if (!progression.HasUnsavedProgress)
            {
                Debug.Log("[AutoSave] No changes detected", this);
                return;
            }
            autosaveInProgress = true;
            try
            {
                Debug.Log("[AutoSave] Saving active slot " + activeSlot, this);
                if (progression.TrySaveProgress())
                {
                    Debug.Log("[AutoSave] Save successful", this);
                }
                else Debug.LogWarning("[AutoSave] Deferred until safe checkpoint: " + progression.LastCommandError, this);
            }
            finally { autosaveInProgress = false; }
        }
        /// <summary>Also supports deterministic manual stepping in integration tests.</summary>
        public void AdvanceSimulation(double deltaSeconds)
        {
            if (!IsConfigured || applicationSuspended || progression?.IsEnergyVideoOpen == true) return;
            if (Application.isPlaying && waveManager.HasIndividualTourists && TouristPresentation != null
                && double.IsFinite(deltaSeconds) && deltaSeconds > 0d && CanAnimateTourists)
            {
                // Manual scene stepping (including Developer Mode) must advance the
                // same physical arrivals and service transitions as rendered frames.
                while (deltaSeconds > 0d && (CurrentPhase == GamePhase.WAVE_INCOMING || CurrentPhase == GamePhase.WAVE_ACTIVE))
                {
                    var step = Math.Min(0.1d, deltaSeconds);
                    AdvanceWaveSimulation(step);
                    TouristPresentation.StepManualWave((float)step);
                    deltaSeconds -= step;
                }
                return;
            }
            AdvanceWaveSimulation(deltaSeconds);
        }

        private void AdvanceWaveSimulation(double deltaSeconds)
        {
            waveManager.Advance(deltaSeconds);
            analytics?.Sample();
        }

        private void OnApplicationPause(bool paused)
        {
            if (applicationSuspended == paused) return;
            applicationSuspended = paused;
            if (!IsConfigured) return;
            if (paused)
            {
                progression?.CancelEnergyVideo();
                pausedByApplication = waveManager.TryPauseWave();
                if (CurrentPhase == GamePhase.AWAITING_WAVE || CurrentPhase == GamePhase.WAVE_COMPLETE
                    || CurrentPhase == GamePhase.UPGRADE || progression?.CanSaveActiveWave == true)
                {
                    if (progression != null && !progression.TrySaveProgress())
                        Debug.LogWarning("[Suspend Save] " + progression.LastCommandError, this);
                }
                else if (HasPendingTutorialSave)
                    progression.TryAdvanceTutorial(Tutorial);
            }
            else if (pausedByApplication)
            {
                waveManager.TryResumeWave();
                pausedByApplication = false;
            }
        }

        private void OnApplicationQuit()
        {
            if (progression?.CanSaveActiveWave == true)
                progression.TrySaveProgress();
            else if (HasPendingTutorialSave)
                progression.TryAdvanceTutorial(Tutorial);
        }

        private void OnDestroy()
        {
            DisposeRuntimeSubscriptions();
            if (ReferenceEquals(activeInstance, this))
                activeInstance = null;
        }

        public bool TryConfigureProgression(ProgressionConfig config, IProgressionPersistence persistence)
        {
            if (!ClaimRuntimeOwnership() || IsConfigured) return false;
            try
            {
                var next = new ResortProgressionRuntime(config, persistence, vipContent, vipRules);
                BindProgression(config, persistence, next);
                return true;
            }
            catch (Exception exception) when (IsConfigurationFailure(exception))
            {
                SetUnconfigured("Gameplay configuration failed: " + exception.Message);
                return false;
            }
        }

        private void BindProgression(ProgressionConfig config, IProgressionPersistence persistence, ResortProgressionRuntime next)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            debugPresetWave = 0;
            debugSimulationSpeed = 1;
            debugCompleteOnResume = false;
            debugWaveStart = null;
            DebugLastWaveReport = next.CurrentWaveResult is { } savedResult
                ? new DebugWaveReport(null, savedResult)
                : null;
#endif
            progressionPersistence = persistence;
            progressionConfig = config.Copy();
            progression = next;
            ProgressionRevision++;
            gameState = next.State;
            simulationClock = next.Clock;
            nextActiveWaveAutosaveTime = simulationClock.CurrentTime + ActiveWaveAutosaveInterval;
            activeWaveAutosaveFailed = false;
            workerManager = next.Workers;
            waveManager = next.Waves;
            // A restored active checkpoint waits for the player to resume it.
            IsAwaitingWaveResume = gameState.CurrentState == GamePhase.WAVE_ACTIVE && waveManager.TryPauseWave();
            runtimeInitialized = true;
            configurationDiagnostic = null;
            gameState.StateChanged += HandleStateChanged;
            workerManager.AssignmentChanged += HandleWorkerAssignmentChanged;
            waveManager.NeedCompleted += HandleNeedCompleted;
            waveManager.WaveCompleted += HandleWaveCompleted;
            progression.ResourcesChanged += HandleResourcesChanged;
            progression.TransactionCommitted += HandleTransactionCommitted;
            progression.BuildingsChanged += HandleBuildingsChanged;
            progression.WaveResultReady += HandleWaveResultReady;
            progression.WorkerAssignmentChanged += HandleWorkerAssignmentChanged;
            progression.VipVisitChanged += HandleVipVisitChanged;
            progression.VipVisitCompleted += HandleVipVisitCompleted;
            progression.VipRequestCompleted += HandleVipRequestCompleted;
            var debugSession = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            debugSession = IsDebugSession;
#endif
            if (persistence is JsonFileProgressionPersistence || debugSession)
                analytics = new GameplayAnalytics(next, ResortSaveLocation.Root, debugSession);
        }

        /// <summary>Rebinds the canonical runtime to a selected persistence slot between gameplay sessions.</summary>
        public bool TryReloadProgression(IProgressionPersistence persistence)
        {
            if (persistence == null || progressionConfig == null)
                return false;

            var previousPhase = CurrentPhase;
            DisposeRuntimeSubscriptions();
            workerManager = null;
            waveManager = null;
            waveDefinitionProvider = null;
            gameState = null;
            simulationClock = null;
            runtimeInitialized = false;
            if (!TryConfigureProgression(progressionConfig, persistence))
                return false;

            if (previousPhase != CurrentPhase)
                HandleStateChanged(previousPhase, CurrentPhase);
            Notify(ResourcesChanged, Resources);
            Notify(BuildingsChanged, Buildings);
            return true;
        }

        // InvalidDataException (malformed or inconsistent save) is not an IOException.
        private static bool IsConfigurationFailure(Exception exception) =>
            exception is ArgumentException || exception is InvalidOperationException || exception is IOException
            || exception is InvalidDataException || exception is UnauthorizedAccessException;

        /// <summary>
        /// Injects the real composition dependencies. No production defaults are fabricated.
        /// </summary>
        public bool TryConfigure(IResortGameplayDependencySource dependencies)
        {
            if (!ClaimRuntimeOwnership())
                return false;
            if (IsConfigured)
            {
                configurationDiagnostic = "Gameplay runtime has already been configured and cannot be rebound.";
                return false;
            }

            EnsureBaseRuntime();
            if (dependencies == null)
            {
                SetUnconfigured("Gameplay dependency source is null.");
                return false;
            }

            if (dependencies.BuildingProvider == null
                || dependencies.WaveDefinitionProvider == null
                || dependencies.SimulationConfig == null
                || dependencies.InitialWorkerAssignments == null)
            {
                SetUnconfigured("Gameplay dependencies are incomplete; no partial runtime was created.");
                return false;
            }

            try
            {
                var nextState = new GameState();
                var nextClock = new SimulationClock();
                var nextWorkers = new WorkerManager(
                    dependencies.BuildingProvider,
                    nextState,
                    dependencies.InitialWorkerAssignments);
                var nextWaves = new WaveManager(
                    nextState,
                    nextClock,
                    dependencies.BuildingProvider,
                    nextWorkers,
                    dependencies.SimulationConfig);

                gameState = nextState;
                simulationClock = nextClock;
                workerManager = nextWorkers;
                waveManager = nextWaves;
                waveDefinitionProvider = dependencies.WaveDefinitionProvider;
                configurationDiagnostic = null;
                runtimeInitialized = true;

                gameState.StateChanged += HandleStateChanged;
                workerManager.AssignmentChanged += HandleWorkerAssignmentChanged;
                waveManager.NeedCompleted += HandleNeedCompleted;
                waveManager.WaveCompleted += HandleWaveCompleted;
                return true;
            }
            catch (ArgumentException exception)
            {
                SetUnconfigured("Gameplay dependencies are invalid: " + exception.Message);
                return false;
            }
            catch (InvalidOperationException exception)
            {
                SetUnconfigured("Gameplay dependencies are invalid: " + exception.Message);
                return false;
            }
        }

        public ResortGameplayCommandResult TryStartWave()
        {
            if (waveManager != null)
                waveManager.UseIndividualTourists = TouristPresentation?.DrivesIndividualTourists == true;
            if (progression != null) return ProgressionCommand(progression.TryStartWave);
            if (!IsConfigured)
                return ResortGameplayCommandResult.Unavailable(GetUnavailableMessage());

            var definition = waveDefinitionProvider.GetNextWave();
            if (definition == null)
                return ResortGameplayCommandResult.Unavailable("No wave definition is available.");

            return waveManager.StartWave(definition)
                ? ResortGameplayCommandResult.Success()
                : ResortGameplayCommandResult.Rejected("The current gameplay phase does not allow starting a wave.");
        }

        public ResortGameplayCommandResult TryPauseWave()
        {
            if (!IsConfigured)
                return ResortGameplayCommandResult.Unavailable(GetUnavailableMessage());

            return waveManager.TryPauseWave()
                ? ResortGameplayCommandResult.Success()
                : ResortGameplayCommandResult.Rejected("The current gameplay phase does not allow pausing the wave.");
        }

        public ResortGameplayCommandResult TryResumeWave()
        {
            if (!IsConfigured)
                return ResortGameplayCommandResult.Unavailable(GetUnavailableMessage());

            return waveManager.TryResumeWave()
                ? ResortGameplayCommandResult.Success()
                : ResortGameplayCommandResult.Rejected(
                    waveManager.ConfigurationDiagnostic ?? "The current gameplay phase does not allow resuming the wave.");
        }

        public ResortGameplayCommandResult TryReassignWorker(
            BuildingId sourceBuildingId,
            BuildingId destinationBuildingId)
        {
            if (progression != null) return ProgressionCommand(() => progression.TryReassignWorker(sourceBuildingId, destinationBuildingId));
            if (!IsConfigured)
                return ResortGameplayCommandResult.Unavailable(GetUnavailableMessage());

            return waveManager.TryReassignWorker(sourceBuildingId, destinationBuildingId)
                ? ResortGameplayCommandResult.Success()
                : ResortGameplayCommandResult.Rejected("The Worker reassignment was rejected by gameplay rules.");
        }

        public ResortGameplayCommandResult TryClaimWaveReward(string rewardId) =>
            ProgressionCommand(() => progression.TryClaimWaveReward(rewardId));
        public ResortGameplayCommandResult TryClaimVipReward(string profileId, Guid visitId, bool succeeded) =>
            ProgressionCommand(() => progression.TryClaimVipReward(profileId, visitId, succeeded));
        public ResortGameplayCommandResult TryContinueAfterResults() => ProgressionCommand(() => progression.TryContinueAfterResults());
        public BuildingStateSnapshot? PendingUpgradeOffer => progression?.PendingUpgradeOffer;
        public ResortGameplayCommandResult TryAcceptUpgradeOffer() => ProgressionCommand(() => progression.TryAcceptUpgradeOffer());
        public ResortGameplayCommandResult TryPurchaseBuilding(BuildingId buildingId) => ProgressionCommand(() => progression.TryPurchaseBuilding(buildingId));
        public ResortGameplayCommandResult TryUpgradeBuilding(BuildingId buildingId) => ProgressionCommand(() => progression.TryUpgradeBuilding(buildingId));
        public ResortGameplayCommandResult TrySaveProgress() => ProgressionCommand(() => progression.TrySaveProgress());
        public ResortGameplayCommandResult TryAdvanceTutorial(TutorialMilestone milestone) =>
            ProgressionCommand(() => progression.TryAdvanceTutorial(milestone));
        public ResortGameplayCommandResult TryMarkTutorialTabletStarted() =>
            ProgressionCommand(() => progression.TryMarkTutorialTabletStarted());
        public ResortGameplayCommandResult TryMarkIslandTutorialTip(IslandTutorialTip tip) =>
            ProgressionCommand(() => progression.TryMarkIslandTutorialTip(tip));

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public bool IsDebugSession => progressionPersistence is DebugSessionPersistence;
        public int DebugSimulationSpeed => debugSimulationSpeed;
        internal bool DebugWaveFinishQueued => debugCompleteOnResume;
        internal bool IsWorkerDebugPreset => progressionPersistence is DebugSessionPersistence session && session.WorkerPreset;
        internal bool DebugPresetWouldReplace(int wave) =>
            progressionPersistence is DebugSessionPersistence session
                && (session.OverrideConfig != null || debugPresetWave != wave || CompletedWaves != wave - 1);
        public bool DebugTutorialEnabled { get; internal set; } = true;

        public ResortGameplayCommandResult TryDebugAddResources(int coins, int energy) =>
            ProgressionCommand(() => progression.TryDebugAddResources(coins, energy));

        internal ResortGameplayCommandResult TryDebugAddReputation(int amount) =>
            IsDebugSession ? ProgressionCommand(() => progression.TryDebugAddReputation(amount)) : DebugSessionRequired();

        private static ResortGameplayCommandResult DebugSessionRequired() =>
            ResortGameplayCommandResult.Rejected("Select a wave to start an isolated QA session.");

        internal ResortGameplayCommandResult TryDebugSetBuildingLevel(BuildingId? building, int level) =>
            ProgressionCommand(() => progression.TryDebugSetBuildingLevel(building, level, IsWorkerDebugPreset));
        internal ResortGameplayCommandResult TryDebugUnlockAvailableBuildings() =>
            ProgressionCommand(() => progression.TryDebugUnlockAvailableBuildings());
        internal ResortGameplayCommandResult TryDebugResetWorkers() =>
            ProgressionCommand(() => progression.TryDebugResetWorkers());

        internal ResortGameplayCommandResult TryDebugSelectWave(int wave, bool reset = false, int? reputationThreshold = null,
            bool workerPreset = false)
        {
            if (!IsConfigured || progression == null)
                return ResortGameplayCommandResult.Unavailable("No active gameplay session.");
            if (wave < 1 || wave > TotalWaves)
                return ResortGameplayCommandResult.Rejected($"Wave must be between 1 and {TotalWaves}.");
            if (reputationThreshold <= 0)
                return ResortGameplayCommandResult.Rejected("Enter a positive integer threshold.");
            if (CurrentPhase != GamePhase.AWAITING_WAVE || applicationSuspended
                || GameSessionNavigator.IsTransitioning || DebugModalState.SaveSlotsOpen)
                return ResortGameplayCommandResult.Rejected("Select a wave while awaiting the next wave. Close Save Manager first.");
            if (!IsDebugSession && progression.HasUnsavedProgress)
                return ResortGameplayCommandResult.Rejected("Save the current resort before starting a QA session.");
            if (!reset && !workerPreset && !reputationThreshold.HasValue && IsDebugSession && !DebugPresetWouldReplace(wave))
                return ResortGameplayCommandResult.Success($"QA Wave {wave} is already selected.");

            var config = progressionConfig;
            ProgressionConfig overrideConfig = null;
            if (reputationThreshold.HasValue)
            {
                overrideConfig = config.Copy();
                overrideConfig.InitialReputation = 0;
                overrideConfig.ReputationMilestones = new[]
                {
                    new ReputationMilestone { Id = "qa_pool", Label = "QA Pool", Threshold = reputationThreshold.Value }
                };
                overrideConfig.BuildingReputationGates = new string[config.UnlockWaves.Length];
                overrideConfig.BuildingReputationGates[(int)BuildingId.Pool] = "qa_pool";
                overrideConfig.UpgradeReputationGates = null;
            }
            if (workerPreset)
            {
                overrideConfig = config.Copy();
                overrideConfig.WorkerSlotsByLevel = null;
                overrideConfig.WorkerRecruitmentCapRatio = .8d;
                overrideConfig.InitialWorkers = new[] { BuildingId.Reception, BuildingId.Restaurant };
                overrideConfig.UnlockWaves[(int)BuildingId.Pool] = Math.Min(wave - 1, config.UnlockWaves[(int)BuildingId.Pool]);
                overrideConfig.UnlockWaves[(int)BuildingId.Bungalows] = Math.Min(wave - 1, config.UnlockWaves[(int)BuildingId.Bungalows]);
                overrideConfig.UtilizationStaffed = 1d;
                overrideConfig.UtilizationEmpty = .33d;
                overrideConfig.SecondWorkerUtilizationGain = .30d;
                overrideConfig.ThirdWorkerUtilizationGain = .15d;
            }
            var effectiveConfig = overrideConfig ?? config;
            var preset = workerPreset ? ResortProgressionRuntime.CreateDebugWorkerPreset(effectiveConfig, wave)
                : ResortProgressionRuntime.CreateDebugWavePreset(effectiveConfig, wave);
            var persistence = new DebugSessionPersistence(preset, overrideConfig, workerPreset);
            var next = new ResortProgressionRuntime(effectiveConfig, persistence, vipContent, vipRules);
            DisposeRuntimeSubscriptions();
            BindProgression(config, persistence, next);
            debugPresetWave = wave;
            Notify(ResourcesChanged, Resources);
            Notify(BuildingsChanged, Buildings);
            if (workerPreset)
                return ResortGameplayCommandResult.Success("Worker QA preset ready. Reception is Level 5 and Restaurant is Level 4.");
            return ResortGameplayCommandResult.Success(
                $"QA Wave {wave} is ready. This temporary resort starts with the default buildings, Workers and balances. Skipped rewards were not paid.");
        }

        internal ResortGameplayCommandResult TryDebugReloadReputation() => TryDebugReloadCheckpoint(false);

        internal ResortGameplayCommandResult TryDebugReloadWorkers() => TryDebugReloadCheckpoint(true);

        private ResortGameplayCommandResult TryDebugReloadCheckpoint(bool workerPreset)
        {
            if (!(progressionPersistence is DebugSessionPersistence session)) return DebugSessionRequired();
            if (workerPreset && !session.WorkerPreset)
                return ResortGameplayCommandResult.Rejected("Run worker_preset before reloading Worker assignments.");
            var activeWorkerWave = workerPreset && CurrentPhase == GamePhase.WAVE_ACTIVE;
            if ((!activeWorkerWave && CurrentPhase != GamePhase.AWAITING_WAVE)
                || (!activeWorkerWave && progression.HasUnsavedProgress)
                || GameSessionNavigator.IsTransitioning || DebugModalState.SaveSlotsOpen)
                return ResortGameplayCommandResult.Rejected("Save QA progress and close Save Manager before reloading.");
            if (activeWorkerWave && !progression.TrySaveProgress())
                return ResortGameplayCommandResult.Rejected(progression.LastCommandError);

            var path = Path.Combine(Application.temporaryCachePath, $"resort-qa-checkpoint-{Guid.NewGuid():N}.json");
            try
            {
                var disk = new JsonFileProgressionPersistence(path);
                disk.Save(session.Load());
                var restored = new DebugSessionPersistence(disk.Load(), session.OverrideConfig, session.WorkerPreset);
                var next = new ResortProgressionRuntime(session.OverrideConfig ?? progressionConfig, restored, vipContent, vipRules);
                var wave = debugPresetWave;
                var previous = CurrentPhase;
                DisposeRuntimeSubscriptions();
                BindProgression(progressionConfig, restored, next);
                debugPresetWave = wave;
                Notify(ResourcesChanged, Resources);
                Notify(BuildingsChanged, Buildings);
                if (previous != CurrentPhase) HandleStateChanged(previous, CurrentPhase);
                return ResortGameplayCommandResult.Success(workerPreset
                    ? "Restored Worker assignments and wave checkpoint from disk."
                    : $"Restored QA checkpoint from disk. Reputation: {Resources.Reputation}.");
            }
            catch (Exception exception) when (IsConfigurationFailure(exception))
            {
                return ResortGameplayCommandResult.Unavailable("Could not reload the QA checkpoint: " + exception.Message);
            }
            finally
            {
                try { File.Delete(path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal ResortGameplayCommandResult TryDebugStartNextWave()
        {
            if (!IsConfigured || progression == null)
                return ResortGameplayCommandResult.Unavailable("No active gameplay session.");
            if (applicationSuspended || Time.timeScale <= 0f)
                return ResortGameplayCommandResult.Rejected("Resume gameplay before starting the wave.");
            if (CurrentPhase == GamePhase.UPGRADE)
            {
                var advance = TryContinueAfterResults();
                if (!advance.Succeeded) return advance;
            }
            return TryStartWave();
        }

        private sealed class DebugSessionPersistence : IProgressionPersistence
        {
            private ProgressionSaveData checkpoint;

            public DebugSessionPersistence(ProgressionSaveData preset, ProgressionConfig overrideConfig = null, bool workerPreset = false)
            {
                OverrideConfig = overrideConfig;
                WorkerPreset = workerPreset;
                Save(preset);
            }
            public ProgressionConfig OverrideConfig { get; }
            public bool WorkerPreset { get; }
            public ProgressionSaveData Load() => checkpoint.Copy();
            public void Save(ProgressionSaveData data) => checkpoint = data.Copy();
        }

        internal string DebugCheckpointStatus => progression?.DebugCheckpointStatus ?? "Unavailable";
        internal int? DebugActiveSlot
        {
            get
            {
                if (!(progressionPersistence is JsonFileProgressionPersistence file)) return null;
                var root = ResortSaveLocation.Root;
                var slot = SaveSlotStorage.GetActiveSlot(root);
                var path = Path.GetFullPath(SaveSlotStorage.GetSlotPath(root, slot));
                return string.Equals(file.FilePath, path, StringComparison.Ordinal) ? slot : (int?)null;
            }
        }

        internal ResortGameplayCommandResult TryDebugSetSimulationSpeed(int multiplier)
        {
            if (!IsConfigured || progression == null)
                return ResortGameplayCommandResult.Unavailable("No active gameplay session.");
            if (multiplier < 1 || multiplier > 3)
                return ResortGameplayCommandResult.Rejected("Speed must be 1, 2 or 3.");
            debugSimulationSpeed = multiplier;
            return ResortGameplayCommandResult.Success();
        }

        internal ResortGameplayCommandResult TryDebugCompleteWave(bool onResume = false)
        {
            if (!IsConfigured || progression == null)
                return ResortGameplayCommandResult.Unavailable("No active gameplay session.");
            var waveRunning = CurrentPhase == GamePhase.WAVE_INCOMING || CurrentPhase == GamePhase.WAVE_ACTIVE;
            if (applicationSuspended || (!waveRunning && CurrentPhase != GamePhase.WAVE_PAUSED))
                return ResortGameplayCommandResult.Rejected("Start or resume a wave first.");
            if (!waveRunning || Time.timeScale <= 0f)
            {
                if (!onResume) return ResortGameplayCommandResult.Rejected("Start or resume a wave first.");
                if (!advanceSimulation)
                    return ResortGameplayCommandResult.Rejected("Automatic simulation is disabled.");
                debugCompleteOnResume = true;
                return ResortGameplayCommandResult.Success("Wave finish queued. Close Developer Mode and tap Resume.");
            }

            debugCompleteOnResume = false;
            // Use the same deterministic arrival, service and completion path as normal play.
            AdvanceSimulation(10000d);
            if (CurrentPhase != GamePhase.WAVE_COMPLETE)
                return ResortGameplayCommandResult.Rejected(waveManager.ConfigurationDiagnostic
                    ?? "The wave did not finish within the simulation step.");
            return progression.PersistenceDiagnostic == null
                ? ResortGameplayCommandResult.Success("Wave complete. Claim its reward normally.")
                : ResortGameplayCommandResult.Unavailable(progression.PersistenceDiagnostic);
        }
#endif

#if UNITY_EDITOR
        // Inspector actions exercise the real runtime while the presentation team wires buttons.
        [ContextMenu("Gameplay/Start Next Wave")]
        private void StartWaveFromInspector() => LogInspectorCommand(TryStartWave());
        [ContextMenu("Gameplay/Claim Wave Reward")]
        private void ClaimRewardFromInspector() => LogInspectorCommand(TryClaimWaveReward(CurrentWaveResult?.RewardId));
        [ContextMenu("Gameplay/Continue After Results")]
        private void ContinueFromInspector() => LogInspectorCommand(TryContinueAfterResults());
        private static void LogInspectorCommand(ResortGameplayCommandResult result)
        {
            if (result.Succeeded) Debug.Log("Gameplay command succeeded.");
            else Debug.LogWarning(result.Message);
        }
#endif

        private ResortGameplayCommandResult ProgressionCommand(Func<bool> command)
        {
            if (progression == null) return ResortGameplayCommandResult.Unavailable("The economy runtime is not configured.");
            if (command()) return ResortGameplayCommandResult.Success();
            return progression.LastFailureWasPersistence
                ? ResortGameplayCommandResult.Unavailable(progression.LastCommandError)
                : ResortGameplayCommandResult.Rejected(progression.LastCommandError);
        }

        private bool ClaimRuntimeOwnership()
        {
            if (activeInstance != null && !ReferenceEquals(activeInstance, this))
            {
                configurationDiagnostic = "Another ResortGameplayBootstrap already owns the active scene runtime.";
                enabled = false;
                return false;
            }

            activeInstance = this;
            return true;
        }

        private void EnsureBaseRuntime()
        {
            if (runtimeInitialized)
                return;

            gameState = new GameState();
            simulationClock = new SimulationClock();
            runtimeInitialized = true;
        }

        private void SetUnconfigured(string diagnostic)
        {
            DisposeRuntimeSubscriptions();
            workerManager = null;
            waveManager = null;
            waveDefinitionProvider = null;
            configurationDiagnostic = diagnostic;
            EnsureBaseRuntime();
            Debug.LogWarning(diagnostic, this);
        }

        private string GetUnavailableMessage()
        {
            return string.IsNullOrEmpty(configurationDiagnostic)
                ? "Gameplay runtime is not configured."
                : configurationDiagnostic;
        }

        private void DisposeRuntimeSubscriptions()
        {
            IsAwaitingWaveResume = false;
            pausedByApplication = false;
            progressionPersistence = null;
            analytics?.Dispose();
            analytics = null;
            if (progression != null)
            {
                progression.ResourcesChanged -= HandleResourcesChanged;
                progression.BuildingsChanged -= HandleBuildingsChanged;
                progression.WaveResultReady -= HandleWaveResultReady;
                progression.TransactionCommitted -= HandleTransactionCommitted;
                progression.WorkerAssignmentChanged -= HandleWorkerAssignmentChanged;
                progression.VipVisitChanged -= HandleVipVisitChanged;
                progression.VipVisitCompleted -= HandleVipVisitCompleted;
                progression.VipRequestCompleted -= HandleVipRequestCompleted;
                progression.Dispose();
                progression = null;
            }
            if (gameState != null)
                gameState.StateChanged -= HandleStateChanged;
            if (workerManager != null)
                workerManager.AssignmentChanged -= HandleWorkerAssignmentChanged;
            if (waveManager != null)
            {
                waveManager.NeedCompleted -= HandleNeedCompleted;
                waveManager.WaveCompleted -= HandleWaveCompleted;
            }
        }

        private void HandleStateChanged(GamePhase previousState, GamePhase nextState)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (progression != null && nextState == GamePhase.WAVE_INCOMING)
                debugWaveStart = new DebugWaveReport.StartSnapshot(CurrentWaveId, Buildings, CurrentWorkerAssignments);
#endif
            if (nextState != GamePhase.WAVE_ACTIVE)
                progression?.CancelEnergyVideo();
            if (nextState != GamePhase.WAVE_PAUSED)
                IsAwaitingWaveResume = false;
            if (previousState == GamePhase.WAVE_INCOMING && nextState == GamePhase.WAVE_ACTIVE)
            {
                nextActiveWaveAutosaveTime = simulationClock.CurrentTime;
                activeWaveAutosaveFailed = false;
            }

            if (StateChanged == null) return;
            foreach (Action<GamePhase, GamePhase> handler in StateChanged.GetInvocationList())
                try { handler(previousState, nextState); }
                catch (Exception exception) { Debug.LogException(exception); }
        }

        private void HandleNeedCompleted(NeedCompletionRecord record)
        {
            Notify(NeedCompleted, record);
        }

        private void HandleWaveCompleted(WaveSnapshot snapshot)
        {
            Notify(WaveCompleted, snapshot);
        }

        private void HandleWorkerAssignmentChanged(WorkerAssignmentChange change)
        {
            Notify(WorkerAssignmentChanged, change);
        }

        private void HandleResourcesChanged(ResourceSnapshot snapshot) => Notify(ResourcesChanged, snapshot);
        private void HandleTransactionCommitted(ProgressionTransaction transaction) => Notify(TransactionCommitted, transaction);
        private void HandleBuildingsChanged(IReadOnlyList<BuildingStateSnapshot> snapshot) => Notify(BuildingsChanged, snapshot);
        private void HandleWaveResultReady(WaveResult result)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (result != null)
            {
                debugCompleteOnResume = false;
                if (!result.Claimed)
                {
                    DebugLastWaveReport = new DebugWaveReport(debugWaveStart, result);
                    debugWaveStart = null;
                }
            }
#endif
            Notify(WaveResultReady, result);
        }
        private static void Notify<T>(Action<T> handlers, T value)
        {
            if (handlers == null) return;
            foreach (Action<T> handler in handlers.GetInvocationList())
                try { handler(value); }
                catch (Exception exception) { Debug.LogException(exception); }
        }
    }
}
