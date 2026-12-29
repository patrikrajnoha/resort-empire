using System;
using System.Collections.Generic;
using ResortEmpire.Gameplay.Vip;
using ResortEmpire.Gameplay.Waves;

namespace ResortEmpire.Gameplay.Progression
{
    /// <summary>Progression checkpoint, with an active wave when Energy has been spent.</summary>
    [Serializable]
    public sealed class ProgressionSaveData
    {
        public const int LegacyVersion = 1;
        public const int CurrentVersion = 2;
        public int Version = CurrentVersion;
        public string ProfileId;
        public int Coins;
        public int Energy;
        public int Materials;
        public int Gems;
        public int ResortValue;
        public int Reputation;
        public int ClaimedWaves;
        public int PendingFirstWaveCoinAdvance;
        public GamePhase Phase;
        public BuildingSaveData[] Buildings;
        public WorkerSaveData[] Workers;
        public List<string> ClaimedRewardIds = new List<string>();
        public WaveResultData Result;
        public ActiveWaveCheckpoint ActiveWave;
        public TutorialMilestone Tutorial;
        public bool TutorialTabletStarted;
        public bool TutorialWorkerPracticed;
        public bool TutorialUpgradeConsumed;
        public IslandTutorialTip SeenIslandTutorialTips;
        /// <summary>Optional VIP visit lifecycle. Older saves load it as a fresh, empty VIP state.</summary>
        public VipVisitSaveData Vip;

        public ProgressionSaveData Copy()
        {
            var copy = (ProgressionSaveData)MemberwiseClone();
            copy.Buildings = Array.ConvertAll(Buildings, x => x.Copy());
            copy.Workers = Array.ConvertAll(Workers, x => x.Copy());
            copy.ClaimedRewardIds = new List<string>(ClaimedRewardIds);
            copy.Result = Result?.Copy();
            copy.ActiveWave = ActiveWave?.Copy();
            copy.Vip = Vip?.Copy();
            return copy;
        }
    }

    [Serializable]
    public sealed class BuildingSaveData
    {
        public BuildingId BuildingId;
        public int Level; // 0 = not owned
        public int LastOfferedUpgradeLevel;
        public bool HasDebuted;
        public int LastBaseDemand;
        public BuildingSaveData Copy() => (BuildingSaveData)MemberwiseClone();
    }

    [Serializable]
    public sealed class WorkerSaveData
    {
        public int WorkerId;
        public BuildingId BuildingId;
        public WorkerSaveData Copy() => (WorkerSaveData)MemberwiseClone();
    }

    [Serializable]
    public sealed class WaveResultData
    {
        public string RewardId;
        public int WaveId;
        public int ServedUnits;
        public double Satisfaction;
        public int Stars;
        public bool Perfect;
        public bool Claimed;
        public int Coins;
        public int Energy;
        public int ResortValue;
        public int Reputation;
        public BuildingId OfferedBuilding;
        public int OfferedUpgradeLevel; // 0 = no automatic offer
        public BuildingWaitData[] Waiting;
        public WaveResultData Copy()
        {
            var copy = (WaveResultData)MemberwiseClone();
            copy.Waiting = Array.ConvertAll(Waiting, x => x.Copy());
            return copy;
        }
    }

    [Serializable]
    public sealed class BuildingWaitData
    {
        public BuildingId BuildingId;
        public int ServedUnits;
        public double TotalWait;
        public double MaxWait;
        public double CapacityWait;
        public double UnstaffedWait;
        public BuildingWaitData Copy() => (BuildingWaitData)MemberwiseClone();
    }

    public interface IProgressionPersistence
    {
        /// <returns>Null only when no save exists. Invalid/unreadable saves must throw.</returns>
        ProgressionSaveData Load();
        /// <summary>Atomically replaces the checkpoint or throws without replacing it.</summary>
        void Save(ProgressionSaveData data);
    }

    /// <summary>A checkpoint read from the pre-slot location must be published even at the current schema version.</summary>
    public interface ILegacyProgressionSource
    {
        bool LoadedFromLegacyLocation { get; }
    }
}
