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
    }

    /// <summary>A completed economy action, including the actual wallet change.</summary>
    public readonly struct ProgressionTransaction
    {
        internal ProgressionTransaction(ProgressionTransactionKind kind, int waveId, BuildingId? buildingId,
            ResourceSnapshot before, ResourceSnapshot after)
        {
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
    }
}
