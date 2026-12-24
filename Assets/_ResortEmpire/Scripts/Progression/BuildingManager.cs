using System;
using System.Collections.Generic;

namespace ResortEmpire.Gameplay.Progression
{
    public readonly struct BuildingStateSnapshot
    {
        internal BuildingStateSnapshot(BuildingSaveData state, ProgressionConfig config, int completedWaves, bool freeTutorialUpgrade, int reputation)
        {
            BuildingId = state.BuildingId;
            Level = state.Level;
            UnlockWave = config.UnlockWaves[(int)BuildingId];
            PurchaseReputationRequired = config.BuildingReputationRequired(BuildingId);
            IsEligible = Level > 0 || (completedWaves >= UnlockWave && reputation >= PurchaseReputationRequired);
            Capacity = config.CapacityAtLevel(Level);
            WorkerSlotCount = config.WorkerSlots(BuildingId, Level);
            ServiceDuration = config.ServiceDurations[(int)BuildingId];
            PurchaseCost = config.PurchaseCosts[(int)BuildingId];
            var canUpgrade = Level > 0 && Level < config.Capacities.Length;
            IsTutorialUpgradeFree = canUpgrade && freeTutorialUpgrade;
            RegularUpgradeCost = canUpgrade ? (int?)config.UpgradeCosts[Level - 1] : null;
            NextCapacity = canUpgrade ? (int?)config.Capacities[Level] : null;
            UpgradeReputationRequired = canUpgrade ? config.UpgradeReputationRequired(Level) : 0;
            IsUpgradeEligible = canUpgrade && reputation >= UpgradeReputationRequired;
        }
        public BuildingId BuildingId { get; }
        public NeedType NeedType => BuildingNeedMapping.GetNeedType(BuildingId);
        public int Level { get; }
        public bool IsOwned => Level > 0;
        public bool IsEligible { get; }
        public int UnlockWave { get; }
        public int PurchaseReputationRequired { get; }
        public int Capacity { get; }
        public int WorkerSlotCount { get; }
        public double ServiceDuration { get; }
        public int PurchaseCost { get; }
        public int? UpgradeCost => IsTutorialUpgradeFree ? 0 : RegularUpgradeCost;
        public int? RegularUpgradeCost { get; }
        public bool IsTutorialUpgradeFree { get; }
        public int? NextCapacity { get; }
        public int UpgradeReputationRequired { get; }
        public bool IsUpgradeEligible { get; }
    }

    public sealed class BuildingManager : IBuildingSnapshotProvider
    {
        private readonly ProgressionConfig config;
        public BuildingManager(ProgressionConfig config, ProgressionSaveData initial)
        {
            this.config = config.Copy();
            Apply(initial);
        }
        public IReadOnlyList<BuildingSnapshot> Buildings { get; private set; }
        public IReadOnlyList<BuildingStateSnapshot> States { get; private set; }

        internal void Apply(ProgressionSaveData state)
        {
            var buildings = new List<BuildingSnapshot>();
            var states = new List<BuildingStateSnapshot>();
            var completed = state.ClaimedWaves + (state.Result != null && !state.Result.Claimed ? 1 : 0);
            var freeTutorialUpgrade = state.Phase == GamePhase.AWAITING_WAVE && state.ClaimedWaves == 1
                && state.Tutorial == TutorialMilestone.Completed && !state.TutorialUpgradeConsumed;
            foreach (var data in state.Buildings)
            {
                var item = new BuildingStateSnapshot(data, config, completed, freeTutorialUpgrade, state.Reputation);
                states.Add(item);
                buildings.Add(new BuildingSnapshot(item.BuildingId, item.IsOwned, item.Capacity, item.ServiceDuration, item.WorkerSlotCount));
            }
            Buildings = buildings.AsReadOnly();
            States = states.AsReadOnly();
        }
    }
}
