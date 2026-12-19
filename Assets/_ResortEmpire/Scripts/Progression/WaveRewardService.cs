namespace ResortEmpire.Gameplay.Progression
{
    /// <summary>Owns the immutable result view and validates a claim against the durable reward ledger.</summary>
    public sealed class WaveRewardService
    {
        public WaveResult CurrentResult { get; private set; }
        internal void Apply(WaveResultData data) { CurrentResult = data == null ? null : new WaveResult(data); }

        internal bool TryPrepareClaim(ProgressionSaveData next, string rewardId, ResourceSnapshot resources, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(rewardId) || next.Result == null || next.Result.RewardId != rewardId)
                error = "No matching reward is available.";
            else if (next.Result.Claimed)
                error = "This reward has already been claimed.";
            else if (next.Phase != GamePhase.WAVE_COMPLETE)
                error = "Rewards can only be claimed after a completed wave.";
            if (error != null) return false;
            var result = next.Result;
            if (!TryPrepareReward(next, rewardId, resources, result.Coins, result.Energy, result.ResortValue,
                result.Reputation, out error)) return false;
            result.Claimed = true;
            next.ClaimedWaves = result.WaveId;
            next.Phase = GamePhase.UPGRADE;
            return true;
        }

        internal static bool TryPrepareReward(ProgressionSaveData next, string rewardId, ResourceSnapshot resources,
            int coins, int energy, int resortValue, int reputation, out string error)
        {
            error = null;
            if (next.ClaimedRewardIds.Contains(rewardId))
            {
                error = "This reward has already been claimed.";
                return false;
            }
            if (!ResourceManager.TryCalculate(resources, coins, energy, resortValue, out var updated, reputation))
            {
                error = "The reward would exceed the resource balance limit.";
                return false;
            }
            next.Coins = updated.Coins;
            next.Energy = updated.Energy;
            next.ResortValue = updated.ResortValue;
            next.Reputation = updated.Reputation;
            next.ClaimedRewardIds.Add(rewardId);
            return true;
        }
    }
}
