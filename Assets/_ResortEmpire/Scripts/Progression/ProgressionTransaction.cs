namespace ResortEmpire.Gameplay.Progression
{
    public enum ProgressionTransactionKind
    {
        BuildingPurchased,
        BuildingUpgraded,
        EnergyBoostUsed,
        WaveRewardClaimed,
        OptionalEnergyEarned,
        VipRewardClaimed,
        VipRequestFixed,
        VipRequestSpedUp,
    }

    /// <summary>A completed economy action, including the actual wallet change.</summary>
    public readonly struct ProgressionTransaction
    {
        internal ProgressionTransaction(ProgressionTransactionKind kind, int waveId, BuildingId? buildingId,
            ResourceSnapshot before, ResourceSnapshot after, int materialsBefore = 0, int materialsAfter = 0)
        {
            MaterialsBefore = materialsBefore;
            MaterialsAfter = materialsAfter;
            Kind = kind;
            WaveId = waveId;
            BuildingId = buildingId;
            Before = before;
            After = after;
        }

        public ProgressionTransactionKind Kind { get; }
        public int WaveId { get; }
        public BuildingId? BuildingId { get; }
        public ResourceSnapshot Before { get; }
        public ResourceSnapshot After { get; }
        /// <summary>Materials are saved outside <see cref="ResourceSnapshot"/>, so their change is reported here.</summary>
        public int MaterialsBefore { get; }
        public int MaterialsAfter { get; }
    }
}
