using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class MobileDeveloperModeTests
    {
        private GameObject owner;
        private ResortGameplayBootstrap game;
        private DebugCommandManager commands;
        private ProgressionConfig config;
        private float originalTimeScale;

        [SetUp]
        public void SetUp()
        {
            originalTimeScale = Time.timeScale;
            Time.timeScale = 1f;
            owner = new GameObject("Mobile Developer Mode test");
            game = owner.AddComponent<ResortGameplayBootstrap>();
            commands = new DebugCommandManager(game);
            config = EconomyTestFixtures.Config();
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(owner);
            Time.timeScale = originalTimeScale;
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7)]
        [TestCase(8)]
        public void PresetSetsUpWaveWithItsNormalEligibilityAndNoSkippedRewards(int wave)
        {
            Configure();
            Run($"set_wave {wave}");
            var profile = game.ProfileId;
            Assert.That(game.NextWaveForecast.WaveId, Is.EqualTo(wave));
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
            Assert.That(game.CompletedWaves, Is.EqualTo(wave - 1));
            Assert.That(game.Resources, Is.EqualTo(new ResourceSnapshot(0, 0, 0)));
            Assert.That(game.Buildings[(int)BuildingId.Pool].IsEligible, Is.EqualTo(wave >= 4));
            Assert.That(game.Buildings[(int)BuildingId.Bungalows].IsEligible, Is.EqualTo(wave >= 7));
            Assert.That(game.NextWaveForecast.Demand.Select(need => need.BuildingId),
                Is.EqualTo(new[] { BuildingId.Reception, BuildingId.Restaurant, BuildingId.BeachBar }));
            Assert.That(game.CurrentWorkerAssignments.Count, Is.EqualTo(2));
            if (wave >= 4)
            {
                Run("add_coins 1100");
                Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
                Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.False);
                Assert.That(game.NextWaveForecast.Demand.Any(need => need.BuildingId == BuildingId.Pool), Is.True);
                Assert.That(game.CurrentWorkerAssignments.Count, Is.EqualTo(3));
                Assert.That(game.TryPurchaseBuilding(BuildingId.Bungalows).Succeeded, Is.EqualTo(wave >= 7));
                Assert.That(game.CurrentWorkerAssignments.Count, Is.EqualTo(wave >= 7 ? 4 : 3));
            }
            var before = game.Resources;
            Run($"set_wave {wave}");
            Assert.That(game.ProfileId, Is.EqualTo(profile));
            Assert.That(game.Resources, Is.EqualTo(before));

            Run("next_wave");
            Assert.That(commands.ExecuteResult($"set_wave {wave}").Succeeded, Is.False);
            Run("complete_wave");
            Assert.That(game.CurrentWaveResult.WaveId, Is.EqualTo(wave));
            var reward = game.CurrentWaveResult;
            Assert.That(game.TryClaimWaveReward(profile + ":wave:" + (wave - 1)).Succeeded, Is.False);
            Assert.That(game.TryClaimWaveReward(reward.RewardId).Succeeded, Is.True);
            Assert.That(game.TryClaimWaveReward(reward.RewardId).Succeeded, Is.False);
            Assert.That(game.Resources.Coins, Is.EqualTo(before.Coins + reward.Rewards.Coins));
        }

        [Test]
        public void InvalidCommandsAndQaCheckpointsLeaveAllRealSlotsUnchanged()
        {
            var root = Path.Combine(Path.GetTempPath(), "resort-qa-slots-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var scope = ResortSaveLocation.Redirect(root);
                SaveSlotStorage.SetActiveSlot(root, 2);
                foreach (var slot in new[] { 1, 3 })
                {
                    using var seed = new ResortProgressionRuntime(config, SaveSlotStorage.CreatePersistence(root, slot));
                }
                Assert.That(game.TryConfigureProgression(config, SaveSlotStorage.CreateActivePersistence(root)), Is.True);
                var profiles = new[] { 1, 2, 3 }.Select(slot => SaveSlotStorage.GetSlotPath(root, slot)).ToArray();
                var before = profiles.Select(File.ReadAllBytes).ToArray();
                var profile = game.ProfileId;
                foreach (var invalid in new[] { "set_wave 0", "set_wave 9", "set_wave two", "set_wave" })
                    Assert.That(commands.ExecuteResult(invalid).Succeeded, Is.False, invalid);
                Assert.That(game.ProfileId, Is.EqualTo(profile));

                Run("load_preset 7");
                Assert.That(game.IsDebugSession, Is.True);
                Assert.That(game.IsUsingLocalSaveSlot(root, 2), Is.False);
                Run("add_coins 1000");
                Run("set_building_level Reception 3");
                Run("unlock_all");
                Run("next_wave");
                game.AdvanceSimulation(20d);
                Invoke("SaveActiveWaveIfDue");
                Invoke("OnApplicationPause", true);
                Invoke("OnApplicationPause", false);
                Run("complete_wave");
                Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId).Succeeded, Is.True);
                Assert.That(game.TrySaveProgress().Succeeded, Is.True);
                Invoke("RunPeriodicAutosave");
                Invoke("OnApplicationQuit");
                Assert.That(SaveSlotStorage.GetActiveSlot(root), Is.EqualTo(2));
                for (var i = 0; i < profiles.Length; i++)
                    Assert.That(File.ReadAllBytes(profiles[i]), Is.EqualTo(before[i]));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void LevelsAndResourcesValidateAndPublishTheirCanonicalState()
        {
            Configure();
            Run("set_wave 2");
            var workers = game.CurrentWorkerAssignments.ToArray();
            var buildingUpdates = 0;
            var resourceUpdates = 0;
            game.BuildingsChanged += _ => buildingUpdates++;
            game.ResourcesChanged += _ => resourceUpdates++;

            foreach (var level in new[] { 1, 2, 3, 3 })
            {
                Run($"set_building_level Reception {level}");
                Assert.That(game.Buildings[0].Level, Is.EqualTo(level));
                Assert.That(game.Buildings[0].Capacity, Is.EqualTo(config.Capacities[level - 1]));
                Assert.That(game.Resources.Coins, Is.Zero);
                Assert.That(game.CurrentWorkerAssignments, Is.EqualTo(workers));
            }
            Assert.That(buildingUpdates, Is.GreaterThanOrEqualTo(2));
            foreach (var invalid in new[] { "set_building_level Reception 0", "set_building_level Reception 4",
                "set_building_level Pool 2", "add_coins -1", "add_coins nope", "add_energy 0" })
                Assert.That(commands.ExecuteResult(invalid).Succeeded, Is.False, invalid);
            Run("add_coins 10");
            Run("add_coins 10");
            Run("add_energy 7");
            Run("add_energy 7");
            Assert.That(game.Resources, Is.EqualTo(new ResourceSnapshot(20, 14, 0)));
            Assert.That(commands.ExecuteResult("add_coins 2147483647").Succeeded, Is.False);
            Assert.That(resourceUpdates, Is.EqualTo(4));
        }

        [Test]
        public void ReputationCommandsUseAnIsolatedCheckpointAndValidateGrants()
        {
            config.InitialReputation = 7;
            var live = new TestProgressionPersistence();
            Assert.That(game.TryConfigureProgression(config, live), Is.True);
            var liveProfile = game.ProfileId;
            Assert.That(commands.Execute("reputation_status"), Does.Contain("Reputation: 7"));
            Assert.That(commands.ExecuteResult("add_reputation 1").Succeeded, Is.False);
            Assert.That(commands.ExecuteResult("reputation_reload").Succeeded, Is.False);
            Assert.That(commands.ExecuteResult("reputation_preset 0").Succeeded, Is.False);

            Run("reputation_preset 10");
            var qaProfile = game.ProfileId;
            Assert.That(qaProfile, Is.Not.EqualTo(liveProfile));
            Assert.That(game.Resources.Reputation, Is.Zero);
            Assert.That(game.CompletedWaves, Is.EqualTo(3));
            Assert.That(commands.Execute("reputation_status"), Does.Contain("QA Pool (0/10)").And.Contain("Pool: locked"));
            foreach (var invalid in new[] { "add_reputation", "add_reputation -1", "add_reputation 0",
                "add_reputation 2147483648", "add_reputation 2.5", "add_reputation 1 extra" })
                Assert.That(commands.ExecuteResult(invalid).Succeeded, Is.False, invalid);

            var updates = 0;
            game.ResourcesChanged += _ => updates++;
            Run("add_reputation 9");
            Assert.That(game.HasReachedReputationMilestone("qa_pool"), Is.False);
            Run("add_reputation 1");
            Assert.That(game.HasReachedReputationMilestone("qa_pool"), Is.True);
            Assert.That(game.Buildings[(int)BuildingId.Pool].IsOwned, Is.False);
            Assert.That(commands.Execute("reputation_status"), Does.Contain("Pool: eligible").And.Contain("Bungalows: locked"));
            Assert.That(commands.ExecuteResult("add_reputation 2147483647").Succeeded, Is.False);
            Assert.That(updates, Is.EqualTo(2));
            Run("reputation_reload");
            Assert.That(game.ProfileId, Is.EqualTo(qaProfile));
            Assert.That(game.Resources.Reputation, Is.EqualTo(10));
            Assert.That(game.HasReachedReputationMilestone("qa_pool"), Is.True);
            Run("next_wave");
            Assert.That(commands.ExecuteResult("add_reputation 1").Succeeded, Is.False);
            Assert.That(game.Resources.Reputation, Is.EqualTo(10));
            Assert.That(live.Data.Reputation, Is.EqualTo(7));

            Assert.That(game.TryReloadProgression(live), Is.True);
            Assert.That(game.ProfileId, Is.EqualTo(liveProfile));
            Assert.That(game.Resources.Reputation, Is.EqualTo(7));
            Assert.That(game.HasReachedReputationMilestone("qa_pool"), Is.False);
        }

        [Test]
        public void SaveMigrationCommandsKeepTheLoadedProfileAndItsSaveUnchanged()
        {
            var disk = new TestProgressionPersistence();
            Assert.That(game.TryConfigureProgression(config, disk), Is.True);
            var profile = game.ProfileId;
            Assert.That(commands.Execute("save_schema"), Does.Contain("Save V2"));
            Assert.That(commands.Execute("save_migration legacy"),
                Does.Contain("Reloaded Save V2").And.Contain("Profile preserved: True").And.Contain("Original backup: True"));
            Assert.That(commands.Execute("save_migration unsupported"),
                Does.Contain("Original bytes preserved").And.Contain("Unsupported save schema version"));
            Assert.That(commands.Execute("save_migration blocked"), Does.Contain("Original bytes preserved"));
            Assert.That(game.ProfileId, Is.EqualTo(profile));
            Assert.That(disk.Data.ProfileId, Is.EqualTo(profile));
            Assert.That(disk.Data.ClaimedWaves, Is.Zero);
        }

        [Test]
        public void WaveReportCopyKeepsTheCompletedWavesStartAndResultTogether()
        {
            Configure();
            var clipboard = "existing clipboard";
            commands = new DebugCommandManager(game, copyToClipboard: text => clipboard = text);
            Assert.That(commands.ExecuteResult("wave_report copy").Succeeded, Is.False);
            Assert.That(clipboard, Is.EqualTo("existing clipboard"));
            Run("set_wave 4");
            Assert.That(commands.ExecuteResult("wave_report copy").Message, Does.Contain("Finish a wave"));
            Assert.That(commands.ExecuteResult("wave_report copy extra").Message, Is.EqualTo("Usage: wave_report [copy]"));
            Assert.That(commands.ExecuteResult("wave_report invalid").Message, Is.EqualTo("Usage: wave_report [copy]"));
            Assert.That(clipboard, Is.EqualTo("existing clipboard"));
            Run("unlock_all");
            Run("set_building_level Pool 3");
            var buildings = game.Buildings.Where(building => building.IsOwned).ToArray();
            var workers = game.CurrentWorkerAssignments.ToArray();
            Run("next_wave");
            game.AdvanceSimulation(8d);
            Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar).Succeeded, Is.True);
            Assert.That(game.CurrentWorkerAssignments, Is.Not.EqualTo(workers));
            Run("complete_wave");
            var result = game.CurrentWaveResult;
            Assert.That(commands.ExecuteResult("wave_report").Message, Does.Contain("Wave 4"));
            Assert.That(clipboard, Is.EqualTo("existing clipboard"));
            Assert.That(commands.ExecuteResult("wave_report copy").Message, Is.EqualTo("Wave 4 JSON copied."));
            var exported = clipboard;
            Assert.That(exported, Does.Contain("\n"));
            var report = JObject.Parse(exported);
            Assert.That(report.Value<int>("schemaVersion"), Is.EqualTo(1));
            Assert.That(report.Value<int>("waveId"), Is.EqualTo(result.WaveId));

            var start = report["start"];
            var owned = start["ownedBuildings"].ToDictionary(item => item.Value<string>("buildingId"));
            Assert.That(owned.Keys, Is.EquivalentTo(buildings.Select(building => building.BuildingId.ToString())));
            foreach (var building in buildings)
            {
                var item = owned[building.BuildingId.ToString()];
                Assert.That(item.Value<int>("level"), Is.EqualTo(building.Level));
                Assert.That(item.Value<int>("capacity"), Is.EqualTo(building.Capacity));
            }
            Assert.That(start["workerAssignments"].Select(worker =>
                (worker.Value<int>("workerId"), worker.Value<string>("buildingId"))),
                Is.EquivalentTo(workers.Select(worker => (worker.WorkerId, worker.BuildingId.ToString()))));

            var outcome = report["outcome"];
            Assert.That(outcome.Value<int>("servedNeeds"), Is.EqualTo(result.ServedUnits));
            Assert.That(outcome.Value<double>("satisfactionPercent"), Is.EqualTo(result.Satisfaction).Within(1e-8));
            Assert.That(outcome.Value<int>("stars"), Is.EqualTo(result.Stars));
            Assert.That(outcome.Value<bool>("perfect"), Is.EqualTo(result.Perfect));
            Assert.That(outcome["perfect"].Type, Is.EqualTo(JTokenType.Boolean));
            Assert.That(outcome["satisfactionPercent"].Type, Is.EqualTo(JTokenType.Float).Or.EqualTo(JTokenType.Integer));
            var rewards = report["rewards"];
            Assert.That(rewards.Value<int>("coins"), Is.EqualTo(result.Rewards.Coins));
            Assert.That(rewards.Value<int>("energy"), Is.EqualTo(result.Rewards.Energy));
            Assert.That(rewards.Value<int>("resortValue"), Is.EqualTo(result.Rewards.ResortValue));
            var waits = report["buildingWaits"].ToDictionary(wait => wait.Value<string>("buildingId"));
            Assert.That(waits.Keys, Is.EquivalentTo(result.Waiting.Select(wait => wait.BuildingId.ToString())));
            foreach (var wait in result.Waiting)
            {
                var item = waits[wait.BuildingId.ToString()];
                Assert.That(item.Value<int>("servedNeeds"), Is.EqualTo(wait.ServedUnits));
                Assert.That(item.Value<double>("averageWaitSeconds"), Is.EqualTo(wait.AverageWait).Within(1e-8));
                Assert.That(item.Value<double>("maxWaitSeconds"), Is.EqualTo(wait.MaxWait).Within(1e-8));
                Assert.That(item.Value<double>("totalWaitNeedSeconds"), Is.EqualTo(wait.TotalWait).Within(1e-8));
                Assert.That(item.Value<double>("staffedWaitNeedSeconds"), Is.EqualTo(wait.CapacityWait).Within(1e-8));
                Assert.That(item.Value<double>("unstaffedWaitNeedSeconds"), Is.EqualTo(wait.UnstaffedWait).Within(1e-8));
            }

            Assert.That(game.TryClaimWaveReward(result.RewardId).Succeeded, Is.True);
            Assert.That(game.TryContinueAfterResults().Succeeded, Is.True);
            clipboard = "after continue";
            Run("wave_report copy");
            Assert.That(clipboard, Is.EqualTo(exported));
            Run("set_building_level Pool 1");
            Run("next_wave");
            Assert.That(game.CurrentWaveId, Is.EqualTo(5));
            clipboard = "next wave running";
            Run("wave_report copy");
            Assert.That(clipboard, Is.EqualTo(exported));
            Run("complete_wave");
            Run("wave_report copy");
            Assert.That(JObject.Parse(clipboard).Value<int>("waveId"), Is.EqualTo(5));
            Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId).Succeeded, Is.True);
            Assert.That(game.TryContinueAfterResults().Succeeded, Is.True);
            Run("set_wave 1");
            clipboard = "after preset";
            Assert.That(commands.ExecuteResult("wave_report copy").Succeeded, Is.False);
            Assert.That(clipboard, Is.EqualTo("after preset"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WaveReportKeepsTheLastResultThroughClaimAndContinue(bool qaSession)
        {
            Configure();
            Assert.That(commands.ExecuteResult("wave_report").Succeeded, Is.False);
            if (qaSession) Run("set_wave 2");
            Assert.That(game.IsDebugSession, Is.EqualTo(qaSession));
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            game.AdvanceSimulation(10000d);
            var result = game.CurrentWaveResult;
            var waveId = qaSession ? 2 : 1;
            var report = commands.ExecuteResult("wave_report");
            Assert.That(report.Succeeded, Is.True);
            Assert.That(report.Message, Does.Contain($"Wave {waveId} | {result.ServedUnits} served"));
            Assert.That(report.Message, Does.Contain($"{result.Stars}/5 stars"));
            Assert.That(report.Message, Does.Contain($"{result.Rewards.Coins} Coins"));
            foreach (var wait in result.Waiting)
                Assert.That(report.Message, Does.Contain(FormattableString.Invariant(
                    $"{wait.BuildingId}: {wait.ServedUnits} served · avg {wait.AverageWait:F1}s · max {wait.MaxWait:F1}s · capacity {wait.CapacityWait:F1}s · unstaffed {wait.UnstaffedWait:F1}s")));
            Assert.That(game.CurrentWaveResult.Claimed, Is.False);
            Assert.That(game.TryClaimWaveReward(result.RewardId).Succeeded, Is.True);
            Assert.That(game.TryContinueAfterResults().Succeeded, Is.True);
            Assert.That(commands.ExecuteResult("wave_report").Message, Is.EqualTo(report.Message));
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            Assert.That(commands.ExecuteResult("wave_report").Message, Is.EqualTo(report.Message));
            game.AdvanceSimulation(10000d);
            Assert.That(commands.ExecuteResult("wave_report").Message, Does.Contain($"Wave {waveId + 1} |"));
            Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId).Succeeded, Is.True);
            Assert.That(game.TryContinueAfterResults().Succeeded, Is.True);
            Run("set_wave 2");
            Assert.That(commands.ExecuteResult("wave_report").Succeeded, Is.False);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void PendingCompletionFinishesOnlyOnResume(bool qaSession, bool pauseActiveWave)
        {
            Configure();
            Assert.That(commands.ExecuteResult("complete_wave on_resume").Succeeded, Is.False);
            if (qaSession) Run("set_wave 2");
            Assert.That(commands.ExecuteResult("complete_wave on_resume").Succeeded, Is.False);
            Run("next_wave");
            if (pauseActiveWave)
            {
                game.AdvanceSimulation(5d);
                Assert.That(game.TryPauseWave().Succeeded, Is.True);
            }
            Time.timeScale = 0f;
            var frozenTime = game.SimulationTime;
            Assert.That(commands.ExecuteResult("complete_wave").Succeeded, Is.False);
            Run("complete_wave on_resume");
            Run("complete_wave on_resume");
            Invoke("AdvanceFrame", 0f);
            Assert.That(game.SimulationTime, Is.EqualTo(frozenTime));
            Assert.That(game.CurrentWaveResult, Is.Null);

            if (pauseActiveWave) Assert.That(game.TryResumeWave().Succeeded, Is.True);
            Time.timeScale = 1f;
            Invoke("AdvanceFrame", 0.1f);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            Assert.That(game.CurrentWaveResult.Claimed, Is.False);
            Assert.That(game.Resources.Coins, Is.Zero);
            Assert.That(commands.ExecuteResult("complete_wave on_resume").Succeeded, Is.False);
        }

        [Test]
        public void NormalSaveCommandsPersistResortEditsAndCreditsDuringTheWave()
        {
            var disk = new TestProgressionPersistence();
            using (var seed = new ResortProgressionRuntime(config, disk))
                EconomyTestFixtures.FinishWaves(seed, 3);
            Assert.That(game.TryConfigureProgression(config, disk), Is.True);
            var profile = game.ProfileId;
            var before = game.Resources;

            Run("set_buildings_level 2");
            Run("set_building_level Reception 3");
            Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar).Succeeded, Is.True);
            Run("reset_workers");
            Run("unlock_all");
            Assert.That(disk.Data.Buildings[(int)BuildingId.Reception].Level, Is.EqualTo(3));
            Assert.That(disk.Data.Buildings[(int)BuildingId.Restaurant].Level, Is.EqualTo(2));
            Assert.That(disk.Data.Buildings[(int)BuildingId.Pool].Level, Is.EqualTo(1));
            Assert.That(disk.Data.Workers.Select(worker => worker.BuildingId),
                Is.EquivalentTo(new[] { BuildingId.Reception, BuildingId.Restaurant, BuildingId.Pool }));

            Run("next_wave");
            Run("add_coins 100");
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_INCOMING));
            Assert.That(disk.Data.Coins, Is.EqualTo(before.Coins + 100));
            game.AdvanceSimulation(8d);
            Assert.That(game.TryPauseWave().Succeeded, Is.True);
            var pausedAt = game.SimulationTime;
            disk.FailWrites = true;
            Assert.That(commands.ExecuteResult("add_energy 50").Succeeded, Is.False);
            Assert.That(game.Resources.Energy, Is.EqualTo(before.Energy));
            disk.FailWrites = false;
            Run("add_energy 50");
            Assert.That(disk.Data.ActiveWave.ClockTime, Is.EqualTo(pausedAt));

            Assert.That(game.TryReloadProgression(disk), Is.True);
            Assert.That(game.ProfileId, Is.EqualTo(profile));
            Assert.That(game.IsDebugSession, Is.False);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_PAUSED));
            Assert.That(game.Resources.Coins, Is.EqualTo(before.Coins + 100));
            Assert.That(game.Resources.Energy, Is.EqualTo(before.Energy + 50));
            Assert.That(game.TryResumeWave().Succeeded, Is.True);
            Assert.That(game.TryUseEnergyBoost(BuildingId.Reception).Succeeded, Is.True);
            Run("complete_wave");
            Assert.That(game.CurrentWaveResult.WaveId, Is.EqualTo(4));
            Assert.That(game.CurrentWaveResult.Claimed, Is.False);
        }

        [Test]
        public void DebugCoinCreditsLeaveRoomForAFullRewardClaim()
        {
            Configure();
            Run("set_wave 8");
            var maximumUnits = config.BaseDemand.Max() * config.PurchaseCosts.Length + config.RushUnits;
            var reserve = (int)Math.Floor(maximumUnits * config.CoinsPerUnit * config.CoinMultipliers.Max());
            var allowed = int.MaxValue - reserve;
            var excessive = commands.ExecuteResult($"add_coins {int.MaxValue}");
            Assert.That(excessive.Succeeded, Is.False);
            Assert.That(excessive.Message, Does.Contain(allowed.ToString()));
            Assert.That(game.Resources.Coins, Is.Zero);
            Run($"add_coins {allowed}");

            Run("next_wave");
            Run("complete_wave");
            var reward = game.CurrentWaveResult;
            Assert.That(commands.ExecuteResult("add_coins 1").Succeeded, Is.False, "Unclaimed rewards still need headroom.");
            Assert.That(game.TryClaimWaveReward(reward.RewardId).Succeeded, Is.True);
            Assert.That(game.Resources.Coins, Is.EqualTo(allowed + reward.Rewards.Coins));
            Assert.That(game.TryClaimWaveReward(reward.RewardId).Succeeded, Is.False);
            Assert.That(game.TryContinueAfterResults().Succeeded, Is.True);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.AWAITING_WAVE));
            Run($"add_coins {int.MaxValue - game.Resources.Coins}");
            Assert.That(game.Resources.Coins, Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void ReloadingNormalProgressionInTheSameSceneResetsQaSpeed()
        {
            var normal = new TestProgressionPersistence();
            Assert.That(game.TryConfigureProgression(config, normal), Is.True);
            var originalProfile = game.ProfileId;
            Run("set_wave 7");
            Run("game_speed 3");
            Assert.That(game.DebugSimulationSpeed, Is.EqualTo(3));
            Time.timeScale = 0f;
            Assert.That(game.TryReloadProgression(normal), Is.True);
            Assert.That(game.ProfileId, Is.EqualTo(originalProfile));
            Assert.That(game.IsDebugSession, Is.False);
            Assert.That(game.DebugSimulationSpeed, Is.EqualTo(1));
            Assert.That(Time.timeScale, Is.Zero);

            Time.timeScale = 1f;
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            Invoke("AdvanceFrame", 1f);
            Assert.That(game.SimulationTime, Is.EqualTo(1d));
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_INCOMING));
        }

        [Test]
        public void NormalSaveSpeedAppliesBeforeAndDuringAWave()
        {
            Configure();
            Assert.That(game.IsDebugSession, Is.False);
            Run("game_speed 2");
            Assert.That(game.TryStartWave().Succeeded, Is.True);
            Invoke("AdvanceFrame", 2f);
            Assert.That(game.SimulationTime, Is.EqualTo(4d));
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));

            Assert.That(game.TryPauseWave().Succeeded, Is.True);
            Run("game_speed 3");
            Invoke("AdvanceFrame", 1f);
            Assert.That(game.SimulationTime, Is.EqualTo(4d));
            Assert.That(game.TryResumeWave().Succeeded, Is.True);
            Invoke("AdvanceFrame", 1f);
            Assert.That(game.SimulationTime, Is.EqualTo(7d));

            Run("game_speed 1");
            Invoke("AdvanceFrame", 1f);
            Assert.That(game.SimulationTime, Is.EqualTo(8d));
        }

        [Test]
        public void AcceleratedFramesMatchNormalWaveAndFreezeWhilePaused()
        {
            Configure();
            var normal = SimulateAt(1);
            Run("set_wave 1");
            var doubleSpeed = SimulateAt(2);
            Run("set_wave 1");
            var tripleSpeed = SimulateAt(3);
            foreach (var accelerated in new[] { doubleSpeed, tripleSpeed })
            {
                Assert.That(accelerated.ServedUnits, Is.EqualTo(normal.ServedUnits));
                Assert.That(accelerated.Satisfaction, Is.EqualTo(normal.Satisfaction).Within(1e-8));
                Assert.That(accelerated.Rewards, Is.EqualTo(normal.Rewards));
            }
        }

        private WaveResult SimulateAt(int speed)
        {
            Run("set_wave 2");
            Run("add_energy 10");
            Assert.That(commands.ExecuteResult("game_speed 5").Succeeded, Is.False);
            Run($"game_speed {speed}");
            Run("next_wave");

            Time.timeScale = 0f;
            Invoke("AdvanceFrame", 0f);
            Assert.That(commands.ExecuteResult("complete_wave").Succeeded, Is.False);
            Assert.That(game.SimulationTime, Is.Zero);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_INCOMING));
            Time.timeScale = 1f;
            Invoke("AdvanceFrame", 2f);
            Assert.That(game.SimulationTime, Is.EqualTo(2d * speed));
            while (game.SimulationTime < 12d) Invoke("AdvanceFrame", 2f);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            Assert.That(game.TryUseEnergyBoost(BuildingId.Reception).Succeeded, Is.True);
            var boost = game.EnergyBoostRemaining(BuildingId.Reception);
            var beforePause = game.SimulationTime;
            Assert.That(game.TryPauseWave().Succeeded, Is.True);
            Invoke("AdvanceFrame", 4f);
            Assert.That(game.SimulationTime, Is.EqualTo(beforePause));
            Assert.That(game.EnergyBoostRemaining(BuildingId.Reception), Is.EqualTo(boost));
            Assert.That(commands.ExecuteResult("complete_wave").Succeeded, Is.False);
            Assert.That(game.TryResumeWave().Succeeded, Is.True);
            Invoke("AdvanceFrame", 0.25f);
            Assert.That(game.EnergyBoostRemaining(BuildingId.Reception), Is.EqualTo(boost - 0.25 * speed).Within(1e-6));
            Run("game_speed 1");
            var normalStart = game.SimulationTime;
            Invoke("AdvanceFrame", 1f);
            Assert.That(game.SimulationTime, Is.EqualTo(normalStart + 1));
            Run($"game_speed {speed}");
            for (var frame = 0; frame < 400 && !game.CurrentWaveSnapshot.ArrivalsClosed; frame++)
                Invoke("AdvanceFrame", 0.25f);
            Assert.That(game.CurrentWaveSnapshot.ArrivalsClosed, Is.True);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE), "The unstaffed queue still needs to drain.");
            for (var frame = 0; frame < 4000 && game.CurrentPhase == GamePhase.WAVE_ACTIVE; frame++)
                Invoke("AdvanceFrame", 0.25f);
            Assert.That(game.CurrentPhase, Is.EqualTo(GamePhase.WAVE_COMPLETE));
            var result = game.CurrentWaveResult;
            Assert.That(game.TryClaimWaveReward(result.RewardId).Succeeded, Is.True);
            Assert.That(game.TryContinueAfterResults().Succeeded, Is.True);
            return result;
        }

        private void Configure() =>
            Assert.That(game.TryConfigureProgression(config, new TestProgressionPersistence()), Is.True);

        private void Run(string command)
        {
            var result = commands.ExecuteResult(command);
            Assert.That(result.Succeeded, Is.True, $"{command}: {result.Message}");
        }

        private void Invoke(string method, params object[] arguments) =>
            typeof(ResortGameplayBootstrap).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(game, arguments);
    }

    public sealed class MobileDeveloperModeBuildTests
    {
        [Test]
        public void EditorExposesDeveloperControls()
        {
            Assert.That(DebugModePanel.IsAvailable, Is.True);
            Assert.That(typeof(DebugModePanel).GetMethod(nameof(DebugModePanel.OpenFromSettings)), Is.Not.Null);
            Assert.That(typeof(ResortGameplayBootstrap).GetMethod(nameof(ResortGameplayBootstrap.TryDebugAddResources)), Is.Not.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AndroidPlayerScriptsGateDeveloperModeByBuildConfiguration(bool developmentBuild)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                Assert.Ignore("Run with Android selected in Build Profiles or pass -buildTarget Android in batch mode.");

            var output = Path.Combine(Path.GetTempPath(), "resort-qa-release-scripts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(output);
            try
            {
                var result = PlayerBuildInterface.CompilePlayerScripts(new ScriptCompilationSettings
                {
                    group = BuildTargetGroup.Android,
                    target = BuildTarget.Android,
                    options = developmentBuild ? ScriptCompilationOptions.DevelopmentBuild : ScriptCompilationOptions.None
                }, output);
                Assert.That(result.assemblies, Is.Not.Empty);
                using var integration = ReadPlayerAssembly(output, typeof(DebugModePanel));
                using var progression = ReadPlayerAssembly(output, typeof(ResortProgressionRuntime));
                using var ui = ModuleDefinition.ReadModule(Path.Combine(output, "Assembly-CSharp.dll"));
                var panel = integration.GetType(typeof(DebugModePanel).FullName);
                var bootstrap = integration.GetType(typeof(ResortGameplayBootstrap).FullName);
                var runtime = progression.GetType(typeof(ResortProgressionRuntime).FullName);
                var pauseMenu = ui.GetType("ResortEmpire.Gameplay.UI.PauseMenuController");
                if (developmentBuild)
                {
                    Assert.That(integration.GetType(typeof(DebugCommandManager).FullName), Is.Not.Null);
                    Assert.That(bootstrap.Methods.Any(method => method.Name == "TryDebugReloadReputation"), Is.True);
                    Assert.That(runtime.Methods.Any(method => method.Name == nameof(ResortProgressionRuntime.TryDebugAddReputation)), Is.True);
                    Assert.That(panel.Methods.Any(method => method.Name == nameof(DebugModePanel.TogglePerformanceMetrics)), Is.True);
                    Assert.That(panel.Methods.Any(method => method.Name == "ReadAndroidMemory"), Is.True);
                    return;
                }
                Assert.That(integration.GetType(typeof(DebugCommandManager).FullName), Is.Null);
                Assert.That(integration.GetType("ResortEmpire.Gameplay.Integration.DebugWaveReport"), Is.Null);
                Assert.That(panel.Fields.Single(field => field.Name == nameof(DebugModePanel.IsAvailable)).Constant, Is.False);
                Assert.That(panel.Methods.Any(method => method.Name == nameof(DebugModePanel.OpenFromSettings)
                    || method.Name == "RegisterInstaller" || method.Name == nameof(DebugModePanel.SelectWave)
                    || method.Name == nameof(DebugModePanel.TogglePerformanceMetrics)
                    || method.Name == nameof(DebugModePanel.CompleteWave)
                    || method.Name == nameof(DebugModePanel.ShowWaveReport)
                    || method.Name == nameof(DebugModePanel.CopyWaveReport)), Is.False);
                var enable = panel.Methods.Single(method => method.Name == "OnEnable");
                Assert.That(enable.Body.Instructions.Any(instruction => instruction.Operand is MethodReference method
                    && method.DeclaringType.FullName == "UnityEngine.GameObject" && method.Name == "SetActive"), Is.True);
                Assert.That(bootstrap.Methods.Any(method => method.Name.StartsWith("TryDebug", StringComparison.Ordinal)), Is.False);
                Assert.That(runtime.Methods.Any(method => method.Name.StartsWith("TryDebug", StringComparison.Ordinal)
                    || method.Name == nameof(ResortProgressionRuntime.CreateDebugWavePreset)), Is.False);
                Assert.That(pauseMenu.Methods.Single(method => method.Name == "OpenDeveloperMode").Body.Instructions
                    .Any(instruction => instruction.OpCode.FlowControl == Mono.Cecil.Cil.FlowControl.Call), Is.False);
            }
            finally { Directory.Delete(output, true); }
        }

        private static ModuleDefinition ReadPlayerAssembly(string output, Type editorType) =>
            ModuleDefinition.ReadModule(Path.Combine(output, editorType.Assembly.GetName().Name + ".dll"));
    }
}
