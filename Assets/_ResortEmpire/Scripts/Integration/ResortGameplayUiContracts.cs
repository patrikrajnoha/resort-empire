using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Staff;
using ResortEmpire.Gameplay.Waves;
using ResortEmpire.Gameplay.Progression;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>
    /// Simulation-only injection boundary retained for custom providers and existing tests.
    /// The production scene uses IResortProgressionDependencySource for economy and persistence.
    /// </summary>
    public interface IResortGameplayDependencySource
    {
        IBuildingSnapshotProvider BuildingProvider { get; }
        IWaveDefinitionProvider WaveDefinitionProvider { get; }
        WaveSimulationConfig SimulationConfig { get; }
        IReadOnlyList<BuildingId> InitialWorkerAssignments { get; }
    }

    /// <summary>Production composition input. Legacy simulation-only dependency sources remain supported.</summary>
    public interface IResortProgressionDependencySource
    {
        ProgressionConfig ProgressionConfig { get; }
        IProgressionPersistence CreatePersistence();
    }

    /// <summary>Optional VIP content. Without it, VIP visits are disabled and any saved VIP state is kept unchanged.</summary>
    public interface IResortVipDependencySource
    {
        /// <summary>Null when no VIP configuration is assigned.</summary>
        ResortVipConfig VipConfiguration { get; }
    }

    /// <summary>Supplies scripted waves without making the UI own wave data.</summary>
    public interface IWaveDefinitionProvider
    {
        WaveDefinition GetNextWave();
    }

    public enum ResortGameplayCommandStatus
    {
        Succeeded = 0,
        Rejected = 1,
        Unavailable = 2
    }

    public readonly struct ResortGameplayCommandResult
    {
        private ResortGameplayCommandResult(ResortGameplayCommandStatus status, string message)
        {
            Status = status;
            Message = message ?? string.Empty;
        }

        public ResortGameplayCommandStatus Status { get; }
        public string Message { get; }
        public bool Succeeded => Status == ResortGameplayCommandStatus.Succeeded;

        public static ResortGameplayCommandResult Success(string message = null)
        {
            return new ResortGameplayCommandResult(ResortGameplayCommandStatus.Succeeded, message);
        }

        public static ResortGameplayCommandResult Rejected(string message)
        {
            return new ResortGameplayCommandResult(ResortGameplayCommandStatus.Rejected, message);
        }

        public static ResortGameplayCommandResult Unavailable(string message)
        {
            return new ResortGameplayCommandResult(ResortGameplayCommandStatus.Unavailable, message);
        }
    }

    /// <summary>Expected base demand for the need served by one owned building.</summary>
    public readonly struct WaveForecastDemand
    {
        internal WaveForecastDemand(NeedDemandDefinition demand)
        {
            NeedType = demand.NeedType;
            BuildingId = demand.BuildingId;
            DemandTotal = demand.DemandTotal;
        }

        public NeedType NeedType { get; }
        public BuildingId BuildingId { get; }
        public int DemandTotal { get; }
    }

    /// <summary>Next-wave forecast for S1. WaveId is 0 when no scripted wave remains.</summary>
    public readonly struct WaveForecast
    {
        private readonly IReadOnlyList<WaveForecastDemand> demand;

        internal WaveForecast(WaveDefinition wave)
        {
            WaveId = wave.WaveId;
            GuestCount = wave.VisualGuestCount;
            var services = new WaveForecastDemand[wave.Demand.Count];
            var total = 0;
            for (var i = 0; i < services.Length; i++)
            {
                services[i] = new WaveForecastDemand(wave.Demand[i]);
                total += services[i].DemandTotal;
            }
            demand = Array.AsReadOnly(services);
            DemandTotal = total;
        }

        public int WaveId { get; }
        public int GuestCount { get; }
        public int DemandTotal { get; }
        public IReadOnlyList<WaveForecastDemand> Demand => demand ?? Array.Empty<WaveForecastDemand>();
        public bool HasWave => WaveId > 0;
    }

    /// <summary>
    /// Presentation-facing boundary over the canonical gameplay runtime.
    /// It exposes immutable observations and validated commands only.
    /// </summary>
    public interface IResortGameplayUiFacade
    {
        bool IsConfigured { get; }
        string ConfigurationDiagnostic { get; }
        GamePhase CurrentPhase { get; }
        double SimulationTime { get; }
        double ArrivalWindowElapsed { get; }
        WaveSnapshot CurrentWaveSnapshot { get; }
        IReadOnlyList<WorkerAssignmentSnapshot> CurrentWorkerAssignments { get; }
        ResourceSnapshot Resources { get; }
        IReadOnlyList<BuildingStateSnapshot> Buildings { get; }
        WaveResult CurrentWaveResult { get; }
        string PersistenceDiagnostic { get; }
        int CompletedWaves { get; }
        int TotalWaves { get; }
        /// <summary>Read-only forecast of the next scripted wave. Reading it never consumes a debut.</summary>
        WaveForecast NextWaveForecast { get; }

        event Action<GamePhase, GamePhase> StateChanged;
        event Action<NeedCompletionRecord> NeedCompleted;
        event Action<WaveSnapshot> WaveCompleted;
        event Action<WorkerAssignmentChange> WorkerAssignmentChanged;
        event Action<ResourceSnapshot> ResourcesChanged;
        event Action<IReadOnlyList<BuildingStateSnapshot>> BuildingsChanged;
        event Action<WaveResult> WaveResultReady;

        ResortGameplayCommandResult TryStartWave();
        ResortGameplayCommandResult TryPauseWave();
        ResortGameplayCommandResult TryResumeWave();
        ResortGameplayCommandResult TryReassignWorker(BuildingId sourceBuildingId, BuildingId destinationBuildingId);
        ResortGameplayCommandResult TryClaimWaveReward(string rewardId);
        ResortGameplayCommandResult TryContinueAfterResults();
        ResortGameplayCommandResult TryPurchaseBuilding(BuildingId buildingId);
        ResortGameplayCommandResult TryUpgradeBuilding(BuildingId buildingId);
        ResortGameplayCommandResult TrySaveProgress();
    }
}
