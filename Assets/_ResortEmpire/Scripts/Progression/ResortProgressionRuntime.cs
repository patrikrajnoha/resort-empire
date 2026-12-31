using System;
using System.Collections.Generic;
using System.IO;
using ResortEmpire.Gameplay.Staff;
using ResortEmpire.Gameplay.Vip;
using ResortEmpire.Gameplay.Waves;

namespace ResortEmpire.Gameplay.Progression
{
    /// <summary>
    /// Composes the real simulation and between-wave transactions. Candidate save data is detached;
    /// the wallet, building provider, Workers and phase are published only after durable replacement.
    /// </summary>
    public sealed partial class ResortProgressionRuntime : IDisposable
    {
        private readonly ProgressionConfig config;
        private bool practicedDuringWave;
        private readonly IProgressionPersistence persistence;
        private readonly ResourceManager resources;
        private readonly WaveRewardCalculator calculator;
        private readonly WaveRewardService rewards = new WaveRewardService();
        private ProgressionSaveData checkpoint;
        private ProgressionSaveData pendingCompletion;
        private TutorialMilestone? pendingTutorial;
        private IslandTutorialTip pendingIslandTips;
        private bool pendingTutorialTabletStarted;
        private WaveDefinition activeDefinition;
        private bool executing;
        private Guid energyRewardAttempt;
        private double energyVideoRemaining;

        /// <param name="vipContent">VIP guest content. VIP visits are disabled when this or <paramref name="vipRules"/> is null.</param>
        public ResortProgressionRuntime(ProgressionConfig config, IProgressionPersistence persistence,
            VipContentConfig vipContent = null, VipVisitRules vipRules = null)
        {
            this.config = (config ?? throw new ArgumentNullException(nameof(config))).Copy();
            this.persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
            var loaded = persistence.Load();
            checkpoint = loaded ?? CreateNewGame(this.config);
            ValidateSave(checkpoint, this.config);
            var savedOffer = checkpoint.Result?.OfferedUpgradeLevel;
            var savedTutorial = checkpoint.Tutorial;
            var savedPractice = checkpoint.TutorialWorkerPracticed;
            // Closing the game with the optional offer open has the same effect as Later.
            if (checkpoint.Result != null) checkpoint.Result.OfferedUpgradeLevel = 0;
            if (!Enum.IsDefined(typeof(TutorialMilestone), checkpoint.Tutorial))
                checkpoint.Tutorial = TutorialMilestone.Welcome;
            if (checkpoint.ClaimedWaves > 0 && checkpoint.Tutorial != TutorialMilestone.Skipped)
                checkpoint.Tutorial = TutorialMilestone.Completed;
            else if (checkpoint.Tutorial < TutorialMilestone.ReadyToStart
                && (checkpoint.ActiveWave != null || checkpoint.Result != null))
                checkpoint.Tutorial = TutorialMilestone.ReadyToStart;
            if (checkpoint.Tutorial == TutorialMilestone.ReadyToStart || checkpoint.Tutorial == TutorialMilestone.Queues)
            {
                // Earlier SCRUM-40 saves used the same milestone for a Worker move and a wave start.
                foreach (var worker in checkpoint.Workers)
                {
                    var index = worker.WorkerId - 1;
                    if (index >= 0 && index < this.config.InitialWorkers.Length && worker.BuildingId != this.config.InitialWorkers[index])
                        checkpoint.TutorialWorkerPracticed = true;
                }
            }
            State = new GameState(checkpoint.Phase);
            Clock = new SimulationClock(checkpoint.ActiveWave?.ClockTime ?? 0d);
            Buildings = new BuildingManager(this.config, checkpoint);
            resources = new ResourceManager(new ResourceSnapshot(checkpoint.Coins, checkpoint.Energy,
                checkpoint.ResortValue, checkpoint.Reputation));
            calculator = new WaveRewardCalculator(this.config);
            var assignments = ReadWorkers(checkpoint);
            Workers = new WorkerManager(Buildings, State, Array.ConvertAll(checkpoint.Workers, w => w.BuildingId), this.config.WorkerRecruitmentCapRatio);
            Workers.RestoreAssignments(assignments);
            Waves = new WaveManager(State, Clock, Buildings, Workers, this.config.SimulationConfig);
            if (checkpoint.ActiveWave != null)
            {
                activeDefinition = GetNextWave(checkpoint.ActiveWave.UsesScriptedProgression);
                Waves.RestoreActiveWave(activeDefinition, checkpoint.ActiveWave);
            }
            InitializeVip(vipContent, vipRules);
            // Validate and restore the whole checkpoint before publishing a migration or a repaired profile.
            if (loaded == null || checkpoint.Version == ProgressionSaveData.LegacyVersion
                || savedOffer != checkpoint.Result?.OfferedUpgradeLevel || savedTutorial != checkpoint.Tutorial
                || savedPractice != checkpoint.TutorialWorkerPracticed
                || persistence is ILegacyProgressionSource source && source.LoadedFromLegacyLocation)
            {
                checkpoint.Version = ProgressionSaveData.CurrentVersion;
                persistence.Save(checkpoint.Copy());
            }
            rewards.Apply(checkpoint.Result);
            Waves.WaveCompleted += HandleWaveCompleted;
        }

        public GameState State { get; }
        public SimulationClock Clock { get; }
        public WorkerManager Workers { get; }
        public WaveManager Waves { get; }
        public BuildingManager Buildings { get; }
        public ResourceSnapshot Resources => resources.Resources;
        public ReputationMilestone? NextReputationMilestone
        {
            get
            {
                if (config.ReputationMilestones != null)
                    foreach (var milestone in config.ReputationMilestones)
                        if (milestone.Threshold > Resources.Reputation) return milestone;
                return null;
            }
        }

        public bool HasReachedReputationMilestone(string milestoneId) =>
            config.FindMilestone(milestoneId) is ReputationMilestone milestone && Resources.Reputation >= milestone.Threshold;

        public WaveResult CurrentWaveResult => rewards.CurrentResult;
        public BuildingStateSnapshot? PendingUpgradeOffer
        {
            get
            {
                var result = checkpoint.Result;
                if (State.CurrentState != GamePhase.UPGRADE || result == null || result.OfferedUpgradeLevel == 0)
                    return null;
                foreach (var building in Buildings.States)
                    if (building.BuildingId == result.OfferedBuilding && building.Level + 1 == result.OfferedUpgradeLevel
                        && building.UpgradeCost.HasValue && resources.CanAffordCoins(building.UpgradeCost.Value))
                        return building;
                return null;
            }
        }
        public int ClaimedWaves => checkpoint.ClaimedWaves;
        public string ProfileId => checkpoint.ProfileId;
        public TutorialMilestone Tutorial => pendingTutorial ?? checkpoint.Tutorial;
        public bool TutorialTabletStarted => checkpoint.TutorialTabletStarted || pendingTutorialTabletStarted;
        public bool TutorialWorkerPracticed => checkpoint.TutorialWorkerPracticed || practicedDuringWave;
        public IslandTutorialTip SeenIslandTutorialTips => checkpoint.SeenIslandTutorialTips | pendingIslandTips;
        public bool HasPendingTutorialSave => pendingTutorial.HasValue || pendingTutorialTabletStarted
            || pendingIslandTips != IslandTutorialTip.None;
        public int TotalWaves => config.BaseDemand.Length;
        public int NextRegularWaveId => ClaimedWaves < TotalWaves ? ClaimedWaves + 1 : 0;
        public int EnergyBoostCost => config.EnergyBoostCost;
        public int OptionalEnergyReward => config.OptionalEnergyReward;
        public double OptionalEnergyVideoSeconds => config.OptionalEnergyVideoSeconds;
        public bool IsEnergyVideoOpen => energyRewardAttempt != Guid.Empty;
        public string LastCommandError { get; private set; }
        public string PersistenceDiagnostic { get; private set; }
        public string NotificationDiagnostic { get; private set; }
        public bool LastFailureWasPersistence { get; private set; }
        public event Action<ResourceSnapshot> ResourcesChanged;
        public event Action<IReadOnlyList<BuildingStateSnapshot>> BuildingsChanged;
        public event Action<WaveResult> WaveResultReady;
        public event Action<ProgressionTransaction> TransactionCommitted;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public bool TryDebugAddResources(int coins, int energy) => Execute(() =>
        {
            if (coins < 0 || energy < 0 || (coins == 0 && energy == 0)) return Reject("Amount must be positive.");
            if (!ResourceManager.TryCalculate(Resources, coins, energy, 0, out var next)) return Reject("Resource limit exceeded.");
            // ClaimedWaves excludes the current reward until the claim is committed.
            var reserved = calculator.MaximumRemainingRewards(TotalWaves - ClaimedWaves);
            if (coins > 0 && next.Coins > int.MaxValue - reserved.Coins)
                return Reject($"Reserve space for remaining wave rewards. Add at most {Math.Max(0, int.MaxValue - reserved.Coins - Resources.Coins)} Coins.");
            if (energy > 0 && next.Energy > int.MaxValue - reserved.Energy)
                return Reject($"Reserve space for remaining wave rewards. Add at most {Math.Max(0, int.MaxValue - reserved.Energy - Resources.Energy)} Energy.");

            var phase = State.CurrentState;
            // The incoming phase resumes from the checkpoint immediately before wave start.
            var save = phase == GamePhase.WAVE_INCOMING ? checkpoint.Copy() : CaptureCheckpoint();
            save.Coins = next.Coins;
            save.Energy = next.Energy;
            if (IsCheckpointPhase(phase)) return Commit(save);

            if (phase == GamePhase.WAVE_INCOMING)
            {
                if (!WriteCheckpoint(save)) return false;
                checkpoint = save;
            }
            else
            {
                if (!IsActiveWavePhase) return Reject("Resources cannot change during this wave transition.");
                if (!Waves.IsConfigurationStable) return Reject(Waves.ConfigurationDiagnostic);
                if (!SaveActiveWave(save, Waves.CaptureActiveWave())) return false;
            }

            resources.Apply(next);
            Publish(ResourcesChanged, next);
            return true;
        });

        public bool TryDebugAddReputation(int amount) => Execute(() =>
        {
            if (State.CurrentState != GamePhase.AWAITING_WAVE) return Reject("Grant test Reputation between waves.");
            if (amount <= 0) return Reject("Enter a positive integer amount.");
            if (amount > int.MaxValue - Resources.Reputation) return Reject("Reputation limit exceeded.");
            var next = CaptureCheckpoint();
            next.Reputation += amount;
            return Commit(next);
        });
#endif

        public WaveDefinition GetNextWave() => GetNextWave(true);

        private WaveDefinition GetNextWave(bool useScriptedProgression)
        {
            var waveId = NextRegularWaveId;
            if (waveId == 0) return null;
            var baseline = config.BaseDemand[waveId - 1];
            var scripted = useScriptedProgression && config.ScriptedWaves?.Length == config.BaseDemand.Length
                ? (ScriptedWaveProgression?)config.ScriptedWaves[waveId - 1]
                : null;
            var debut = false;
            foreach (var building in checkpoint.Buildings)
                debut |= building.Level > 0 && !building.HasDebuted;
            var demands = new List<NeedDemandDefinition>();
            foreach (var building in checkpoint.Buildings)
            {
                if (building.Level == 0) continue;
                var need = BuildingNeedMapping.GetNeedType(building.BuildingId);
                var demand = scripted?.DemandFor(need) ?? (!building.HasDebuted
                    ? (int)Math.Ceiling(baseline * config.DebutDemandFactor)
                    : debut && building.LastBaseDemand > 0 ? building.LastBaseDemand : baseline);
                if (demand > 0)
                    demands.Add(new NeedDemandDefinition(need, demand));
            }
            var events = new List<ScheduledDemandEvent>();
            if (waveId == 2)
                events.Add(new ScheduledDemandEvent("sudden-rush", ScheduledDemandEventKind.SuddenRush,
                    config.RushStart, config.RushDuration, config.RushUnits));
            return new WaveDefinition(waveId, config.ArrivalDuration, demands, events, scripted?.Guests ?? 0);
        }

        public bool TryStartWave() => Execute(() =>
        {
            if (State.CurrentState != GamePhase.AWAITING_WAVE || CurrentWaveResult != null)
                return Reject("Claim the previous reward and continue before starting a wave.");
            var definition = GetNextWave();
            if (definition == null) return Reject("All eight Prototype waves are complete.");
            var next = CaptureCheckpoint();
            if (next.Tutorial < TutorialMilestone.ReadyToStart) next.Tutorial = TutorialMilestone.ReadyToStart;
            if (!Commit(next)) return false;
            activeDefinition = definition;
            return Waves.StartWave(definition);
        });

        public bool TryClaimWaveReward(string rewardId) => Execute(() =>
        {
            if (State.CurrentState != GamePhase.WAVE_COMPLETE) return Reject("No unclaimed wave result is available.");
            var next = CaptureCheckpoint();
            string error;
            var before = Resources;
            if (!rewards.TryPrepareClaim(next, rewardId, before, out error)) return Reject(error);
            if (next.ClaimedWaves == 1 && next.Tutorial != TutorialMilestone.Skipped)
                next.Tutorial = TutorialMilestone.Completed;
            PrepareUpgradeOffer(next);
            var vipBefore = PrepareVipAvailability(next, out var vipChanged);
            if (!Commit(next))
            {
                if (vipBefore != null) vip.Restore(vipBefore);
                return false;
            }
            PublishTransaction(ProgressionTransactionKind.WaveRewardClaimed, next.ClaimedWaves, null, before);
            Publish(WaveResultReady, CurrentWaveResult);
            if (vipChanged) Publish(VipVisitChanged, CurrentVipVisit);
            return true;
        });

        /// <summary>Claims the configured award for a confirmed VIP outcome using its persistent visit ID.</summary>
        public bool TryClaimVipReward(string profileId, Guid visitId, bool succeeded) => Execute(() =>
        {
            if (profileId != ProfileId || visitId == Guid.Empty || !succeeded)
                return Reject("A successful VIP visit on this profile is required.");
            if (config.SuccessfulVipReputationReward == 0) return Reject("No VIP Reputation reward is configured.");
            if (State.CurrentState != GamePhase.AWAITING_WAVE && State.CurrentState != GamePhase.UPGRADE)
                return Reject("Claim VIP rewards between waves.");

            var before = Resources;
            var next = CaptureCheckpoint();
            if (!WaveRewardService.TryPrepareReward(next, VipRewardPrefix(profileId) + visitId.ToString("N"),
                before, 0, 0, 0, config.SuccessfulVipReputationReward, out var error)) return Reject(error);
            if (!Commit(next)) return false;
            PublishTransaction(ProgressionTransactionKind.VipRewardClaimed, 0, null, before);
            return true;
        });

        private void PrepareUpgradeOffer(ProgressionSaveData next)
        {
            if (next.ClaimedWaves < 2) return;
            var queue = CurrentWaveResult?.MainQueue;
            if (!queue.HasValue || queue.Value.CapacityWait <= queue.Value.UnstaffedWait) return;

            var building = next.Buildings[(int)queue.Value.BuildingId];
            var targetLevel = building.Level + 1;
            if (building.Level == 0 || targetLevel > config.Capacities.Length
                || targetLevel <= building.LastOfferedUpgradeLevel
                || next.Reputation < config.UpgradeReputationRequired(building.Level)
                || next.Coins < config.UpgradeCosts[building.Level - 1]) return;

            building.LastOfferedUpgradeLevel = targetLevel;
            next.Result.OfferedBuilding = building.BuildingId;
            next.Result.OfferedUpgradeLevel = targetLevel;
        }

        public bool TryContinueAfterResults() => Execute(() =>
        {
            if (State.CurrentState != GamePhase.UPGRADE || CurrentWaveResult == null || !CurrentWaveResult.Claimed)
                return Reject("Claim the wave reward first.");
            var next = CaptureCheckpoint();
            next.Result = null;
            next.Phase = GamePhase.AWAITING_WAVE;
            return Commit(next);
        });

        public bool TrySaveProgress() => Execute(() =>
        {
            if (IsActiveWavePhase)
            {
                if (!Waves.IsConfigurationStable) return Reject(Waves.ConfigurationDiagnostic);
                return SaveActiveWave(CaptureCheckpoint(), Waves.CaptureActiveWave());
            }
            if (!IsCheckpointPhase(State.CurrentState)) return Reject("Progress cannot be saved during this wave transition.");
            return Commit(CaptureCheckpoint());
        });

        public bool CanSaveActiveWave => IsActiveWavePhase && Waves.IsConfigurationStable;
        private bool IsActiveWavePhase =>
            State.CurrentState == GamePhase.WAVE_ACTIVE || State.CurrentState == GamePhase.WAVE_PAUSED;

        /// <summary>Checks live state without writing or mutating the simulation.</summary>
        public bool HasUnsavedProgress => pendingCompletion != null || HasPendingTutorialSave
            || Resources.Coins != checkpoint.Coins || Resources.Energy != checkpoint.Energy
            || Resources.ResortValue != checkpoint.ResortValue || Resources.Reputation != checkpoint.Reputation
            || WorkerAssignmentsChangedSinceCheckpoint()
            || TutorialWorkerPracticed != checkpoint.TutorialWorkerPracticed || vipUnsaved
            || (IsActiveWavePhase
                && (checkpoint.ActiveWave == null || checkpoint.ActiveWave.ClockTime != Clock.CurrentTime));

        private bool WorkerAssignmentsChangedSinceCheckpoint()
        {
            var current = Workers.Assignments;
            if (current.Count != checkpoint.Workers.Length) return true;
            foreach (var assignment in current)
            {
                var found = false;
                foreach (var saved in checkpoint.Workers)
                {
                    if (saved.WorkerId != assignment.WorkerId) continue;
                    if (saved.BuildingId != assignment.BuildingId) return true;
                    found = true;
                    break;
                }
                if (!found) return true;
            }
            return false;
        }

        public bool TryAdvanceTutorial(TutorialMilestone milestone) => Execute(() =>
        {
            var current = Tutorial;
            if (milestone == current) return FlushTutorial();
            var phase = State.CurrentState;
            if (current >= TutorialMilestone.Completed || !(milestone == TutorialMilestone.Skipped
                || milestone == TutorialMilestone.Forecast && current == TutorialMilestone.Welcome && phase == GamePhase.AWAITING_WAVE
                || milestone == TutorialMilestone.Workers && current == TutorialMilestone.Forecast && phase == GamePhase.AWAITING_WAVE
                || milestone == TutorialMilestone.Queues && current == TutorialMilestone.ReadyToStart && phase == GamePhase.WAVE_ACTIVE))
                return Reject("That tutorial lesson is no longer available.");

            pendingTutorial = milestone;
            return FlushTutorial();
        });

        public bool TryMarkTutorialTabletStarted() => Execute(() =>
        {
            if (Tutorial != TutorialMilestone.Forecast || State.CurrentState != GamePhase.AWAITING_WAVE)
                return Reject("The tablet startup is only available during the Forecast lesson.");
            if (!checkpoint.TutorialTabletStarted) pendingTutorialTabletStarted = true;
            return FlushTutorial();
        });

        public bool TryMarkIslandTutorialTip(IslandTutorialTip tip) => Execute(() =>
        {
            if (tip == IslandTutorialTip.None || !Enum.IsDefined(typeof(IslandTutorialTip), tip))
                return Reject("Unknown island tutorial tip.");
            if (State.CurrentState != GamePhase.AWAITING_WAVE || Tutorial == TutorialMilestone.Skipped)
                return Reject("This tip is only available between waves.");
            if ((SeenIslandTutorialTips & tip) == 0) pendingIslandTips |= tip;
            return FlushTutorial();
        });

        // Write metadata onto the last durable checkpoint. Active-wave save eligibility and
        // a pending reward transaction remain owned by the existing gameplay commands.
        private bool FlushTutorial()
        {
            if (!HasPendingTutorialSave) return true;
            var next = checkpoint.Copy();
            next.Tutorial = Tutorial;
            next.TutorialTabletStarted = TutorialTabletStarted;
            next.TutorialWorkerPracticed = TutorialWorkerPracticed;
            next.SeenIslandTutorialTips = SeenIslandTutorialTips;
            if (!WriteCheckpoint(next)) return false;
            checkpoint = next;
            if (pendingCompletion != null)
            {
                pendingCompletion.Tutorial = next.Tutorial;
                pendingCompletion.TutorialTabletStarted = next.TutorialTabletStarted;
                pendingCompletion.SeenIslandTutorialTips = next.SeenIslandTutorialTips;
            }
            pendingTutorial = null;
            pendingTutorialTabletStarted = false;
            pendingIslandTips = IslandTutorialTip.None;
            return true;
        }

        public string EnergyBoostRestriction(BuildingId buildingId)
        {
            var restriction = Waves.ServiceBoostRestriction(buildingId);
            if (restriction != null) return restriction;
            return Resources.Energy < config.EnergyBoostCost
                ? "Speed Up needs " + config.EnergyBoostCost + " Energy."
                : null;
        }

        public string OptionalEnergyRestriction(BuildingId buildingId)
        {
            if (Resources.Energy >= config.EnergyBoostCost) return "You already have enough Energy for a boost.";
            return Waves.ServiceBoostRestriction(buildingId);
        }

        public bool TryStartEnergyVideo(BuildingId buildingId, out Guid attempt)
        {
            attempt = Guid.Empty;
            if (!Execute(() =>
            {
                if (IsEnergyVideoOpen) return Reject("An Energy video is already open.");
                var restriction = OptionalEnergyRestriction(buildingId);
                if (restriction != null) return Reject(restriction);
                energyRewardAttempt = Guid.NewGuid();
                energyVideoRemaining = config.OptionalEnergyVideoSeconds;
                return true;
            })) return false;

            attempt = energyRewardAttempt;
            return true;
        }

        public double? EnergyVideoRemaining(Guid attempt) =>
            attempt != Guid.Empty && attempt == energyRewardAttempt ? energyVideoRemaining : (double?)null;

        public void AdvanceEnergyVideo(double elapsedSeconds)
        {
            if (IsEnergyVideoOpen && ProgressionConfig.Finite(elapsedSeconds) && elapsedSeconds > 0d)
                energyVideoRemaining = Math.Max(0d, energyVideoRemaining - elapsedSeconds);
        }

        public void CancelEnergyVideo(Guid attempt)
        {
            if (attempt == energyRewardAttempt) CancelEnergyVideo();
        }

        public void CancelEnergyVideo()
        {
            energyRewardAttempt = Guid.Empty;
            energyVideoRemaining = 0d;
        }

        public bool TryClaimEnergyVideo(Guid attempt) => Execute(() =>
        {
            if (!EnergyVideoRemaining(attempt).HasValue || State.CurrentState != GamePhase.WAVE_ACTIVE)
                return Reject("This Energy video is no longer available.");
            if (energyVideoRemaining > 0d) return Reject("Finish the video before claiming Energy.");
            if (Resources.Energy >= config.EnergyBoostCost)
                return Reject("You already have enough Energy for a boost.");
            if (!Waves.IsConfigurationStable) return Reject(Waves.ConfigurationDiagnostic);

            var before = Resources;
            var reserved = calculator.MaximumRemainingRewards(TotalWaves - ClaimedWaves);
            if (!ResourceManager.TryCalculate(before, 0, config.OptionalEnergyReward, 0, out var updated)
                || updated.Energy > int.MaxValue - reserved.Energy)
                return Reject("The Energy balance is full.");

            var next = CaptureCheckpoint();
            next.Energy = updated.Energy;
            if (!SaveActiveWave(next, Waves.CaptureActiveWave())) return false;

            CancelEnergyVideo();
            resources.Apply(updated);
            Publish(ResourcesChanged, updated);
            PublishTransaction(ProgressionTransactionKind.OptionalEnergyEarned, Waves.CurrentWaveId, null, before);
            return true;
        });

        public bool TryUseEnergyBoost(BuildingId buildingId, string dismissRushId = null) => Execute(() =>
        {
            var restriction = EnergyBoostRestriction(buildingId);
            if (restriction != null) return Reject(restriction);
            if (!Waves.IsConfigurationStable) return Reject(Waves.ConfigurationDiagnostic);
            if (dismissRushId != null)
            {
                var rush = Waves.CaptureSuddenRush();
                if (rush == null || rush.NotificationDismissed || rush.EventId != dismissRushId || rush.BuildingId != buildingId)
                    return Reject("This Sudden Rush notification is no longer available.");
            }
            var expiresAt = Clock.CurrentTime + config.EnergyBoostDuration;
            if (!ProgressionConfig.Finite(expiresAt) || expiresAt <= Clock.CurrentTime)
                return Reject("Speed Up duration is outside the supported simulation time.");

            var boost = new ServiceBoostCheckpoint
            {
                Building = buildingId, ExpiresAt = expiresAt,
                SpeedMultiplier = 1d / (1d - config.EnergyBoostTimeReduction)
            };
            var next = CaptureCheckpoint();
            next.Energy -= config.EnergyBoostCost;
            if (!SaveActiveWave(next, Waves.CaptureActiveWave(boost, dismissRushId))) return false;

            Waves.ApplyServiceBoost(boost);
            if (dismissRushId != null) Waves.TryDismissSuddenRush(dismissRushId);
            var before = Resources;
            resources.Apply(new ResourceSnapshot(next.Coins, next.Energy, next.ResortValue, next.Reputation));
            Publish(ResourcesChanged, Resources);
            PublishTransaction(ProgressionTransactionKind.EnergyBoostUsed, Waves.CurrentWaveId, buildingId, before);
            return true;
        });

        private bool SaveActiveWave(ProgressionSaveData next, ActiveWaveCheckpoint activeWave)
        {
            next.ActiveWave = activeWave;
            if (!WriteCheckpoint(next)) return false;
            checkpoint = next;
            pendingTutorial = null;
            pendingTutorialTabletStarted = false;
            pendingIslandTips = IslandTutorialTip.None;
            return true;
        }

        public bool TryPurchaseBuilding(BuildingId id) => Execute(() =>
        {
            if (!ValidId(id) || State.CurrentState != GamePhase.AWAITING_WAVE)
                return Reject("Buildings can only be purchased while awaiting a wave.");
            var next = CaptureCheckpoint();
            var building = next.Buildings[(int)id];
            if (building.Level > 0) return Reject("This building is already owned.");
            if (!Buildings.States[(int)id].IsEligible) return Reject("This building is still locked.");
            var cost = config.PurchaseCosts[(int)id];
            if (!resources.CanAffordCoins(cost)) return Reject("Not enough Coins.");
            next.Coins -= cost;
            AddPurchasedBuilding(next, building);
            if (!WorkerCountFits(next, config)) return Reject("The bundled Worker would exceed the recruitment cap.");
            return CommitBuildingTransaction(next, id, ProgressionTransactionKind.BuildingPurchased);
        });

        private static void AddPurchasedBuilding(ProgressionSaveData next, BuildingSaveData building)
        {
            building.Level = 1;
            var workers = new List<WorkerSaveData>(next.Workers);
            var nextId = 1;
            foreach (var worker in workers) nextId = Math.Max(nextId, worker.WorkerId + 1);
            workers.Add(new WorkerSaveData { WorkerId = nextId, BuildingId = building.BuildingId });
            next.Workers = workers.ToArray();
        }

        public bool TryUpgradeBuilding(BuildingId id) => Execute(() =>
        {
            if (!ValidId(id) || (State.CurrentState != GamePhase.AWAITING_WAVE && State.CurrentState != GamePhase.UPGRADE))
                return Reject("Upgrades are only available between waves after claiming rewards.");
            var next = CaptureCheckpoint();
            return TryPrepareUpgrade(next, id) && CommitBuildingTransaction(next, id, ProgressionTransactionKind.BuildingUpgraded);
        });

        public bool TryAcceptUpgradeOffer() => Execute(() =>
        {
            var offer = PendingUpgradeOffer;
            if (!offer.HasValue) return Reject("This upgrade offer is no longer available.");
            var next = CaptureCheckpoint();
            if (!TryPrepareUpgrade(next, offer.Value.BuildingId)) return false;
            next.Result = null;
            next.Phase = GamePhase.AWAITING_WAVE;
            return CommitBuildingTransaction(next, offer.Value.BuildingId, ProgressionTransactionKind.BuildingUpgraded);
        });

        private bool CommitBuildingTransaction(ProgressionSaveData next, BuildingId id, ProgressionTransactionKind kind)
        {
            var waveId = CurrentWaveResult?.WaveId ?? NextRegularWaveId;
            var before = Resources;
            if (!Commit(next)) return false;
            PublishTransaction(kind, waveId, id, before);
            return true;
        }

        private void PublishTransaction(ProgressionTransactionKind kind, int waveId, BuildingId? id, ResourceSnapshot before,
            int? materialsBefore = null) =>
            Publish(TransactionCommitted, new ProgressionTransaction(kind, waveId, id, before, Resources,
                materialsBefore ?? Materials, Materials));

        private bool TryPrepareUpgrade(ProgressionSaveData next, BuildingId id)
        {
            var building = next.Buildings[(int)id];
            if (building.Level == 0) return Reject("Purchase this building first.");
            if (building.Level >= config.Capacities.Length) return Reject("This building is already at level 3.");
            var quote = Buildings.States[(int)id];
            if (!quote.IsUpgradeEligible) return Reject("More Reputation is required for this upgrade.");
            var cost = quote.UpgradeCost.Value;
            if (!resources.CanAffordCoins(cost)) return Reject("Not enough Coins.");
            next.Coins -= cost;
            building.Level++;
            next.TutorialUpgradeConsumed |= quote.IsTutorialUpgradeFree;
            return true;
        }

        public bool TryReassignWorker(BuildingId source, BuildingId destination) => Execute(() =>
        {
            if (!Workers.TryPlanReassignment(source, destination, out var change))
                return Reject("Choose a staffed source and an owned destination with a free Worker slot.");

            var active = State.CurrentState == GamePhase.WAVE_ACTIVE;
            if (active && Buildings.States[(int)source].WorkerSlotCount == 1
                && Buildings.States[(int)destination].WorkerSlotCount == 1)
            {
                // The Prototype pair keeps its existing checkpoint cadence.
                if (!Waves.TryReassignWorker(source, destination)) return Reject("Worker reassignment is not allowed.");
                if (Tutorial < TutorialMilestone.Completed) practicedDuringWave = true;
                return true;
            }

            var next = CaptureCheckpoint();
            Array.Find(next.Workers, worker => worker.WorkerId == change.WorkerId).BuildingId = destination;
            if (next.Tutorial < TutorialMilestone.Completed) next.TutorialWorkerPracticed = true;
            if (active)
            {
                // Capture remaining work at the current clock before applying the new staffing rate.
                if (!Workers.TryReassignWorker(source, destination,
                    _ => SaveActiveWave(next, Waves.CaptureActiveWave()), notify: false)) return false;
                Waves.RefreshWorkerUtilization();
                Publish(WorkerAssignmentChanged, change);
                return true;
            }
            if (next.Tutorial < TutorialMilestone.ReadyToStart) next.Tutorial = TutorialMilestone.ReadyToStart;
            return Commit(next);
        });

        private void HandleWaveCompleted(WaveSnapshot snapshot)
        {
            executing = true;
            try
            {
                var next = CaptureCheckpoint();
                next.Phase = GamePhase.WAVE_COMPLETE;
                next.Result = calculator.CalculateData(RewardId(next.ProfileId, snapshot.WaveId), snapshot.WaveId,
                    snapshot.CompletionRecords, next.PendingFirstWaveCoinAdvance, out var pendingCoinAdvance);
                next.PendingFirstWaveCoinAdvance = pendingCoinAdvance;
                foreach (var wait in next.Result.Waiting)
                {
                    var causes = Waves.GetQueueWait(wait.BuildingId);
                    wait.CapacityWait = causes.CapacityWait;
                    wait.UnstaffedWait = causes.UnstaffedWait;
                }
                foreach (var demand in activeDefinition.Demand)
                {
                    var building = next.Buildings[(int)demand.BuildingId];
                    building.HasDebuted = true;
                    building.LastBaseDemand = demand.DemandTotal;
                }
                if (!Commit(next))
                {
                    // Keep a claimable result in memory. A later Claim/Save retries the entire checkpoint.
                    pendingCompletion = next;
                    rewards.Apply(next.Result);
                }
                Publish(WaveResultReady, CurrentWaveResult);
            }
            finally { executing = false; }
        }

        private ProgressionSaveData CaptureCheckpoint()
        {
            var next = (pendingCompletion ?? checkpoint).Copy();
            next.Tutorial = Tutorial;
            next.TutorialTabletStarted = TutorialTabletStarted;
            next.TutorialWorkerPracticed = TutorialWorkerPracticed;
            next.SeenIslandTutorialTips = SeenIslandTutorialTips;
            next.ActiveWave = null;
            // Without VIP configuration (save slot previews, validation) the saved VIP state is kept unchanged.
            if (vip != null) next.Vip = vip.Capture();
            next.Coins = Resources.Coins;
            next.Energy = Resources.Energy;
            next.ResortValue = Resources.ResortValue;
            next.Reputation = Resources.Reputation;
            next.Workers = new WorkerSaveData[Workers.Assignments.Count];
            for (var i = 0; i < next.Workers.Length; i++)
                next.Workers[i] = new WorkerSaveData { WorkerId = Workers.Assignments[i].WorkerId, BuildingId = Workers.Assignments[i].BuildingId };
            return next;
        }

        private bool Commit(ProgressionSaveData next)
        {
            ValidateSave(next, config);
            // Validate the exact post-commit Worker state before touching disk or the live provider.
            var nextBuildings = new BuildingManager(config, next);
            var nextWorkers = new WorkerManager(nextBuildings, new GameState(next.Phase), Array.ConvertAll(next.Workers, w => w.BuildingId), config.WorkerRecruitmentCapRatio);
            var assignments = ReadWorkers(next);
            nextWorkers.RestoreAssignments(assignments);
            if (!WriteCheckpoint(next)) return false;
            var previousResources = Resources;
            var previousWorkers = Workers.Assignments;
            checkpoint = next;
            pendingTutorial = null;
            pendingTutorialTabletStarted = false;
            pendingIslandTips = IslandTutorialTip.None;
            pendingCompletion = null;
            resources.Apply(new ResourceSnapshot(next.Coins, next.Energy, next.ResortValue, next.Reputation));
            Buildings.Apply(next);
            rewards.Apply(next.Result);
            Workers.RestoreAssignments(assignments);
            if (State.CurrentState != next.Phase && !State.TryTransition(next.Phase))
                throw new InvalidOperationException("Committed an illegal lifecycle transition.");
            if (previousResources.Coins != Resources.Coins || previousResources.Energy != Resources.Energy
                || previousResources.ResortValue != Resources.ResortValue || previousResources.Reputation != Resources.Reputation)
                Publish(ResourcesChanged, Resources);
            Publish(BuildingsChanged, Buildings.States);
            for (var i = 0; i < previousWorkers.Count; i++)
                foreach (var worker in Workers.Assignments)
                    if (worker.WorkerId == previousWorkers[i].WorkerId && worker.BuildingId != previousWorkers[i].BuildingId)
                        Publish(WorkerAssignmentChanged, new WorkerAssignmentChange(worker.WorkerId, previousWorkers[i].BuildingId, worker.BuildingId));
            return true;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public static ProgressionSaveData CreateDebugWavePreset(ProgressionConfig config, int wave)
        {
            if (wave < 1 || wave > config.BaseDemand.Length)
                throw new ArgumentOutOfRangeException(nameof(wave));

            var preset = CreateNewGame(config);
            preset.Tutorial = TutorialMilestone.Skipped;
            preset.ClaimedWaves = wave - 1;
            // Close the reward ledger for skipped waves without crediting their rewards.
            for (var skippedWave = 1; skippedWave < wave; skippedWave++)
                preset.ClaimedRewardIds.Add(RewardId(preset.ProfileId, skippedWave));
            if (wave > 1)
                foreach (var building in preset.Buildings)
                    if (building.Level > 0) building.LastBaseDemand = config.BaseDemand[wave - 2];
            return preset;
        }

        public static ProgressionSaveData CreateDebugWorkerPreset(ProgressionConfig config, int wave)
        {
            var preset = CreateDebugWavePreset(config, wave);
            preset.Buildings[(int)BuildingId.Reception].Level = 5;
            preset.Buildings[(int)BuildingId.Restaurant].Level = 4;
            AddPurchasedBuilding(preset, preset.Buildings[(int)BuildingId.Pool]);
            AddPurchasedBuilding(preset, preset.Buildings[(int)BuildingId.Bungalows]);
            return preset;
        }

        public bool TryDebugSetBuildingLevel(BuildingId? id, int level, bool allowStaffingLevels = false) => Execute(() =>
        {
            var maximum = allowStaffingLevels ? ProgressionConfig.MaximumStaffingLevel : config.Capacities.Length;
            if (level < 1 || level > maximum)
                return Reject($"Building level must be between 1 and {maximum}.");
            if (State.CurrentState != GamePhase.AWAITING_WAVE && State.CurrentState != GamePhase.UPGRADE)
                return Reject("Building levels can only change between waves.");
            var next = CaptureCheckpoint();
            if (id.HasValue && (!ValidId(id.Value) || next.Buildings[(int)id.Value].Level == 0))
                return Reject("Choose a valid owned building.");
            foreach (var building in next.Buildings)
            {
                if (building.Level == 0 || (id.HasValue && building.BuildingId != id.Value)) continue;
                if (Workers.GetAssignedWorkerCount(building.BuildingId) > config.WorkerSlots(building.BuildingId, level))
                    return Reject("Move excess Workers before lowering this building's level.");
                building.Level = level;
            }
            return WorkerCountFits(next, config) ? Commit(next) : Reject("This level change would exceed the recruitment cap.");
        });

        public bool TryDebugUnlockAvailableBuildings() => Execute(() =>
        {
            if (State.CurrentState != GamePhase.AWAITING_WAVE)
                return Reject("Unlocks are available while awaiting a wave.");
            var next = CaptureCheckpoint();
            var unlocked = false;
            foreach (var building in next.Buildings)
            {
                if (building.Level != 0 || !Buildings.States[(int)building.BuildingId].IsEligible)
                    continue;
                AddPurchasedBuilding(next, building);
                unlocked = true;
            }
            if (!unlocked) return Reject("No eligible unowned buildings.");
            return WorkerCountFits(next, config) ? Commit(next) : Reject("The bundled Workers would exceed the recruitment cap.");
        });

        public bool TryDebugResetWorkers() => Execute(() =>
        {
            if (State.CurrentState != GamePhase.AWAITING_WAVE && State.CurrentState != GamePhase.UPGRADE)
                return Reject("Reset worker assignments between waves.");
            var next = CaptureCheckpoint();
            var destinations = new List<BuildingId>(config.InitialWorkers);
            foreach (var building in next.Buildings)
                if (building.Level > 0 && config.UnlockWaves[(int)building.BuildingId] > 0
                    && !destinations.Contains(building.BuildingId))
                    destinations.Add(building.BuildingId);
            if (destinations.Count != next.Workers.Length)
                return Reject("Default assignments do not match the owned buildings.");
            Array.Sort(next.Workers, (left, right) => left.WorkerId.CompareTo(right.WorkerId));
            for (var i = 0; i < destinations.Count; i++)
                next.Workers[i].BuildingId = destinations[i];
            return Commit(next);
        });

        public string DebugCheckpointStatus => PersistenceDiagnostic
            ?? (checkpoint.ActiveWave != null ? "Active wave saved"
                : checkpoint.Result != null ? "Wave result saved" : "Between-wave checkpoint");
#endif

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>Durably prepares a fresh profile for an immediate scene reload.</summary>
        public bool TryPrepareNewGame() => Execute(() => WriteCheckpoint(CreateNewGame(config)));
#endif

        private bool WriteCheckpoint(ProgressionSaveData next)
        {
            try { persistence.Save(next.Copy()); }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                PersistenceDiagnostic = "Progress could not be saved: " + exception.Message;
                LastFailureWasPersistence = true;
                return Reject(PersistenceDiagnostic);
            }
            PersistenceDiagnostic = null;
            vipUnsaved = false;
            return true;
        }

        public event Action<WorkerAssignmentChange> WorkerAssignmentChanged;

        private bool Execute(Func<bool> command)
        {
            if (executing) return Reject("Another gameplay command is being processed.");
            executing = true;
            LastCommandError = null;
            LastFailureWasPersistence = false;
            try
            {
                var succeeded = command();
                if (succeeded) LastCommandError = null;
                return succeeded;
            }
            finally { executing = false; }
        }

        private bool Reject(string message) { LastCommandError = message; return false; }
        private void Publish<T>(Action<T> handlers, T value)
        {
            if (handlers == null) return;
            foreach (Action<T> handler in handlers.GetInvocationList())
                try { handler(value); }
                catch (Exception exception) { NotificationDiagnostic = exception.Message; }
        }

        private static WorkerAssignmentSnapshot[] ReadWorkers(ProgressionSaveData state) =>
            Array.ConvertAll(state.Workers, w => new WorkerAssignmentSnapshot(w.WorkerId, w.BuildingId));
        internal static string RewardId(string profileId, int waveId) => profileId + ":wave:" + waveId;
        private static string VipRewardPrefix(string profileId) => profileId + ":vip:";
        private static bool ValidId(BuildingId id) => (int)id >= 0 && (int)id < 5;
        private static bool IsCheckpointPhase(GamePhase phase) => phase == GamePhase.AWAITING_WAVE || phase == GamePhase.WAVE_COMPLETE || phase == GamePhase.UPGRADE;

        private static ProgressionSaveData CreateNewGame(ProgressionConfig config)
        {
            var data = new ProgressionSaveData
            {
                ProfileId = Guid.NewGuid().ToString("N"), Coins = config.InitialCoins, Energy = config.InitialEnergy,
                ResortValue = config.InitialResortValue, Reputation = config.InitialReputation, Phase = GamePhase.AWAITING_WAVE,
                Buildings = new BuildingSaveData[5], Workers = new WorkerSaveData[config.InitialWorkers.Length]
            };
            for (var i = 0; i < 5; i++)
                data.Buildings[i] = new BuildingSaveData { BuildingId = (BuildingId)i, Level = i < 3 ? 1 : 0, HasDebuted = i < 3 };
            for (var i = 0; i < data.Workers.Length; i++)
                data.Workers[i] = new WorkerSaveData { WorkerId = i + 1, BuildingId = config.InitialWorkers[i] };
            return data;
        }

        private static bool WorkerCountFits(ProgressionSaveData data, ProgressionConfig config)
        {
            var owned = 0;
            var totalSlots = 0;
            foreach (var building in data.Buildings)
            {
                var slots = config.WorkerSlots(building.BuildingId, building.Level);
                if (slots > 0) owned++;
                totalSlots += slots;
            }
            return WorkerManager.IsValidWorkerCount(data.Workers.Length, owned, totalSlots, config.WorkerRecruitmentCapRatio);
        }

        public static void ValidateSave(ProgressionSaveData data, ProgressionConfig config)
        {
            if (data == null || (data.Version != ProgressionSaveData.LegacyVersion
                && data.Version != ProgressionSaveData.CurrentVersion))
                throw new InvalidDataException("Unsupported or missing save version.");
            Guid profile;
            Check(Guid.TryParseExact(data.ProfileId, "N", out profile), "Invalid profile ID.");
            Check(data.Coins >= 0 && data.Energy >= 0 && data.ResortValue >= 0 && data.Reputation >= 0, "Negative saved resources.");
            Check(data.Materials >= 0 && data.Gems >= 0, "Negative saved MVP resources.");
            Check(data.ClaimedWaves >= 0 && data.ClaimedWaves <= config.BaseDemand.Length && IsCheckpointPhase(data.Phase), "Invalid saved progress.");
            if (data.ActiveWave != null)
                Check(data.Phase == GamePhase.AWAITING_WAVE && data.Result == null
                    && data.ActiveWave.WaveId == data.ClaimedWaves + 1
                    && data.ActiveWave.WaveId <= config.BaseDemand.Length, "Active wave does not match saved progress.");
            Check(data.Buildings != null && data.Buildings.Length == 5 && data.Workers != null, "Missing buildings or Workers.");
            ValidateRewardLedger(data);
            var completed = data.ClaimedWaves + (data.Result != null && !data.Result.Claimed ? 1 : 0);
            Check(data.PendingFirstWaveCoinAdvance >= 0 && (data.PendingFirstWaveCoinAdvance == 0
                || completed >= 1 && completed < WaveRewardCalculator.CoinAdvanceRepaymentWave),
                "Invalid pending Wave 1 Coin advance.");
            for (var i = 0; i < 5; i++)
            {
                var b = data.Buildings[i];
                Check(b != null && b.BuildingId == (BuildingId)i && b.Level >= 0 && b.Level <= ProgressionConfig.MaximumStaffingLevel && b.LastBaseDemand >= 0, "Invalid saved building.");
                Check(b.LastOfferedUpgradeLevel == 0 || (b.Level > 0 && b.LastOfferedUpgradeLevel >= 2
                    && b.LastOfferedUpgradeLevel <= config.Capacities.Length), "Invalid saved upgrade offer history.");
                Check(i >= 3 || b.Level > 0, "A starting building is missing.");
                Check(b.Level > 0 || (!b.HasDebuted && b.LastBaseDemand == 0), "Unowned building has wave history.");
                Check(i < 3 || b.Level == 0 || completed >= config.UnlockWaves[i], "A building was purchased before its unlock.");
            }
            Check(WorkerCountFits(data, config), "Saved Worker count exceeds the staffing policy.");
            var ids = new HashSet<int>();
            var counts = new int[data.Buildings.Length];
            foreach (var worker in data.Workers)
            {
                Check(worker != null && worker.WorkerId > 0 && worker.WorkerId < int.MaxValue && ids.Add(worker.WorkerId)
                    && ValidId(worker.BuildingId), "Invalid saved Worker.");
                var building = (int)worker.BuildingId;
                Check(++counts[building] <= config.WorkerSlots(worker.BuildingId, data.Buildings[building].Level),
                    "Saved Workers exceed a building's slot count.");
            }
            if (data.Phase == GamePhase.AWAITING_WAVE) Check(data.Result == null, "Awaiting wave cannot contain an unconsumed result.");
            else
            {
                var r = data.Result;
                Check(r != null && r.Claimed == (data.Phase == GamePhase.UPGRADE), "Saved result and phase disagree.");
                Check(r.WaveId == (r.Claimed ? data.ClaimedWaves : data.ClaimedWaves + 1) && r.WaveId > 0
                    && r.WaveId <= config.BaseDemand.Length && r.RewardId == RewardId(data.ProfileId, r.WaveId), "Invalid result ID.");
                Check(r.OfferedUpgradeLevel == 0 || (r.Claimed && r.WaveId >= 2 && r.OfferedUpgradeLevel >= 2
                    && ValidId(r.OfferedBuilding)
                    && data.Buildings[(int)r.OfferedBuilding].LastOfferedUpgradeLevel == r.OfferedUpgradeLevel),
                    "Invalid saved upgrade offer.");
                Check(r.ServedUnits > 0 && r.Coins >= 0 && r.Energy >= 0 && r.ResortValue >= 0 && r.Reputation >= 0
                    && ProgressionConfig.Finite(r.Satisfaction) && r.Satisfaction >= 0 && r.Satisfaction <= 100
                    && r.Stars >= 1 && r.Stars <= 5 && (!r.Perfect || r.Satisfaction == 100), "Invalid saved result.");
                Check(r.Waiting != null && r.Waiting.Length > 0 && r.Waiting.Length <= 5, "Missing waiting statistics.");
                var buildings = new HashSet<BuildingId>();
                long served = 0;
                foreach (var wait in r.Waiting)
                {
                    Check(wait != null && ValidId(wait.BuildingId) && buildings.Add(wait.BuildingId)
                        && data.Buildings[(int)wait.BuildingId].Level > 0 && wait.ServedUnits > 0
                        && ProgressionConfig.Finite(wait.TotalWait) && ProgressionConfig.Finite(wait.MaxWait)
                        && wait.MaxWait >= 0 && wait.TotalWait >= wait.MaxWait
                        && ProgressionConfig.Finite(wait.CapacityWait) && wait.CapacityWait >= 0
                        && ProgressionConfig.Finite(wait.UnstaffedWait) && wait.UnstaffedWait >= 0, "Invalid waiting statistics.");
                    served += wait.ServedUnits;
                }
                Check(served == r.ServedUnits, "Result totals disagree.");
            }
        }

        private static void ValidateRewardLedger(ProgressionSaveData data)
        {
            Check(data.ClaimedRewardIds != null, "Missing reward ledger.");
            var wave = 0;
            var visits = new HashSet<Guid>();
            var vipPrefix = VipRewardPrefix(data.ProfileId);
            foreach (var id in data.ClaimedRewardIds)
            {
                if (id?.StartsWith(vipPrefix, StringComparison.Ordinal) == true)
                {
                    Check(Guid.TryParseExact(id.Substring(vipPrefix.Length), "N", out var visit) && visit != Guid.Empty
                        && id == vipPrefix + visit.ToString("N") && visits.Add(visit), "Invalid or duplicate VIP reward ID.");
                }
                else
                {
                    wave++;
                    Check(id == RewardId(data.ProfileId, wave), "Reward ledger does not match progression.");
                }
            }
            Check(wave == data.ClaimedWaves, "Reward ledger does not match progression.");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
        }

        public void Dispose() { Waves.WaveCompleted -= HandleWaveCompleted; }
    }
}
