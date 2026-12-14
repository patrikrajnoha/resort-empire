using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class EconomyUnityIntegrationTests
    {
        private GameObject bootstrapObject;
        private string directory;

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "resort-economy-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TearDown]
        public void TearDown()
        {
            if (bootstrapObject != null) UnityEngine.Object.DestroyImmediate(bootstrapObject);
            foreach (var file in Directory.GetFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }

        [Test]
        public void DemoAssetImportsAndContainsApprovedTrialValues()
        {
            var asset = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>("Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset");
            Assert.That(asset, Is.Not.Null);
            var config = asset.CreateRuntimeConfig();
            Assert.DoesNotThrow(config.Validate);
            Assert.That(config.Capacities, Is.EqualTo(new[] { 3, 5, 7 }));
            Assert.That(config.ScriptedWaves.Select(wave => wave.Guests), Is.EqualTo(new[] { 12, 18, 24, 26, 34, 40, 42, 52 }));
            Assert.That(config.UnlockWaves, Is.EqualTo(new[] { 0, 0, 0, 3, 6 }));
            Assert.That(config.CoinMultipliers, Is.EqualTo(new[] { 0.6, 0.8, 1, 1.2, 1.5 }));
        }

        [TestCase(true, false, 35)]
        [TestCase(true, true, 0)]
        [TestCase(false, false, 0)]
        public void FirstWaveCoinAdvanceIsRepaidOnWaveSevenOnlyWhenAwarded(
            bool useNewEconomyOnWaveOne, bool lowerFirstWaveRating, int expectedAdvance)
        {
            var config = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>(
                "Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset").CreateRuntimeConfig();
            if (lowerFirstWaveRating) config.UtilizationEmpty = 0.08;
            var original = config.Copy();
            original.FirstWaveFiveStarCoinTarget = 0;
            using var control = new ResortProgressionRuntime(original, new TestProgressionPersistence());
            var store = new JsonFileProgressionPersistence(Path.Combine(directory, "advance.json"));

            for (var wave = 1; wave <= 8; wave++)
            {
                var waveConfig = wave == 1 && !useNewEconomyOnWaveOne ? original : config;
                CompleteAfterBuildingPurchase(control, wave);
                using (var game = new ResortProgressionRuntime(waveConfig, store))
                    CompleteAfterBuildingPurchase(game, wave);

                // Reload the unclaimed result, including the advance or its repayment.
                using var restored = new ResortProgressionRuntime(config, store);
                var usualReward = control.CurrentWaveResult;
                var reward = restored.CurrentWaveResult;
                var adjustment = wave == 1 ? expectedAdvance : wave == 7 ? -expectedAdvance : 0;
                Assert.That(reward.Stars, Is.EqualTo(usualReward.Stars), $"Wave {wave}");
                Assert.That(reward.Rewards.Coins, Is.EqualTo(usualReward.Rewards.Coins + adjustment), $"Wave {wave}");
                Assert.That(reward.Rewards.Energy, Is.EqualTo(usualReward.Rewards.Energy));
                Assert.That(reward.Rewards.ResortValue, Is.EqualTo(usualReward.Rewards.ResortValue));
                if (wave == 1)
                {
                    if (lowerFirstWaveRating) Assert.That(reward.Stars, Is.LessThan(5));
                    else
                    {
                        Assert.That(reward.Stars, Is.EqualTo(5));
                        Assert.That(reward.Rewards.Coins, Is.EqualTo(useNewEconomyOnWaveOne ? 200 : 165));
                    }
                }

                Assert.That(restored.TryClaimWaveReward(reward.RewardId), Is.True, restored.LastCommandError);
                var claimedWallet = restored.Resources;
                Assert.That(restored.TryClaimWaveReward(reward.RewardId), Is.False);
                Assert.That(restored.Resources, Is.EqualTo(claimedWallet));
                Assert.That(restored.TryContinueAfterResults(), Is.True);
                EconomyTestFixtures.ClaimAndContinue(control);
                Assert.That(restored.Resources.Coins, Is.EqualTo(control.Resources.Coins + (wave < 7 ? expectedAdvance : 0)));

                if (wave == 1 && expectedAdvance > 0)
                {
                    using var upgrade = new ResortProgressionRuntime(config, new TestProgressionPersistence { Data = store.Load() });
                    Assert.That(upgrade.TryUpgradeBuilding(BuildingId.Reception), Is.True, upgrade.LastCommandError);
                    Assert.That(upgrade.Resources.Coins, Is.Zero);
                    Assert.That(upgrade.Buildings.States[(int)BuildingId.Reception].Level, Is.EqualTo(2));
                }
            }
        }

        private static void CompleteAfterBuildingPurchase(ResortProgressionRuntime game, int wave)
        {
            if (wave == 4) Assert.That(game.TryPurchaseBuilding(BuildingId.Pool), Is.True, game.LastCommandError);
            if (wave == 7) Assert.That(game.TryPurchaseBuilding(BuildingId.Bungalows), Is.True, game.LastCommandError);
            EconomyTestFixtures.Complete(game);
        }

        [TestCase(1, 12, 8, 8, 6, 0, 0)]
        [TestCase(2, 18, 12, 16, 10, 0, 0)]
        [TestCase(3, 24, 16, 18, 14, 0, 0)]
        [TestCase(4, 26, 16, 18, 14, 8, 0)]
        [TestCase(5, 34, 20, 22, 18, 16, 0)]
        [TestCase(6, 40, 25, 28, 22, 20, 0)]
        [TestCase(7, 42, 25, 28, 22, 20, 10)]
        [TestCase(8, 52, 31, 35, 28, 25, 16)]
        public void ScriptedProgressionDefinesGuestAndNeedCounts(int wave, int guests, int rooms, int drinks, int food, int relax, int oceanView)
        {
            var asset = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>("Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset");
            var config = asset.CreateRuntimeConfig();
            config.InitialCoins = 1000;
            var checkpoint = ResortProgressionRuntime.CreateDebugWavePreset(config, wave);
            using var runtime = new ResortProgressionRuntime(config, new TestProgressionPersistence { Data = checkpoint });
            if (relax > 0)
                Assert.That(runtime.TryPurchaseBuilding(BuildingId.Pool), Is.True);
            if (oceanView > 0)
                Assert.That(runtime.TryPurchaseBuilding(BuildingId.Bungalows), Is.True);

            var definition = runtime.GetNextWave();
            var demand = definition.Demand.ToDictionary(need => need.NeedType, need => need.DemandTotal);
            Assert.That(definition.VisualGuestCount, Is.EqualTo(guests));
            Assert.That(definition.ArrivalDuration, Is.EqualTo(90));
            Assert.That(demand[NeedType.Rooms], Is.EqualTo(rooms));
            Assert.That(demand[NeedType.Drinks], Is.EqualTo(drinks));
            Assert.That(demand[NeedType.Food], Is.EqualTo(food));
            Assert.That(demand.TryGetValue(NeedType.Relax, out var poolDemand) ? poolDemand : 0, Is.EqualTo(relax));
            Assert.That(demand.TryGetValue(NeedType.OceanView, out var bungalowDemand) ? bungalowDemand : 0, Is.EqualTo(oceanView));
        }

        [TestCase(false, 36, 0)]
        [TestCase(true, 22, 12)]
        public void ActiveWaveRestoresWithTheProgressionItStartedWith(bool scripted, int needs, int guests)
        {
            var config = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>(
                "Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset").CreateRuntimeConfig();
            var startingConfig = config.Copy();
            if (!scripted)
                startingConfig.ScriptedWaves = null;
            var store = new TestProgressionPersistence();
            using (var started = new ResortProgressionRuntime(startingConfig, store))
            {
                Assert.That(started.TryStartWave(), Is.True);
                started.Waves.Advance(45);
                Assert.That(started.TrySaveProgress(), Is.True);
            }

            using var restored = new ResortProgressionRuntime(config, store);
            var wave = restored.Waves.CaptureSnapshot();
            Assert.That(wave.DemandTotal, Is.EqualTo(needs));
            Assert.That(wave.VisualGuestCount, Is.EqualTo(guests));
            Assert.That(wave.ArrivalElapsed, Is.EqualTo(43));
        }

        [Test]
        public void ResortSceneHasAssignedProductionDependencies()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/_ResortEmpire/Scenes/Resort.unity");
            try
            {
                var systems = scene.GetRootGameObjects().Single(x => x.name == "GameSystems");
                var bootstrap = systems.GetComponent<ResortGameplayBootstrap>();
                var source = systems.GetComponent<ResortGameplayDependencySource>();
                Assert.That(bootstrap, Is.Not.Null);
                Assert.That(source, Is.Not.Null);
                var serialized = new SerializedObject(bootstrap);
                Assert.That(serialized.FindProperty("dependencySourceBehaviour").objectReferenceValue, Is.EqualTo(source));
                Assert.DoesNotThrow(() => source.ProgressionConfig.Validate());
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void FacadeCompletesAllWavesAndPublishesCanonicalResults()
        {
            bootstrapObject = new GameObject("EconomyBootstrapTest");
            var bootstrap = bootstrapObject.AddComponent<ResortGameplayBootstrap>();
            Assert.That(bootstrap.TryConfigureProgression(EconomyTestFixtures.Config(), new TestProgressionPersistence()), Is.True);
            IResortGameplayUiFacade facade = bootstrap;
            var results = 0;
            var walletUpdates = new List<ResourceSnapshot>();
            facade.WaveResultReady += result => { if (!result.Claimed) results++; };
            facade.ResourcesChanged += walletUpdates.Add;
            for (var wave = 1; wave <= 8; wave++)
            {
                Assert.That(facade.TryStartWave().Succeeded, Is.True);
                bootstrap.AdvanceSimulation(10000);
                Assert.That(facade.CurrentWaveResult.WaveId, Is.EqualTo(wave));
                Assert.That(facade.TryClaimWaveReward(facade.CurrentWaveResult.RewardId).Succeeded, Is.True);
                Assert.That(facade.TryClaimWaveReward(facade.CurrentWaveResult.RewardId).Succeeded, Is.False);
                Assert.That(walletUpdates, Has.Count.EqualTo(wave));
                Assert.That(walletUpdates[wave - 1], Is.EqualTo(facade.Resources));
                Assert.That(facade.TryContinueAfterResults().Succeeded, Is.True);
            }
            Assert.That(results, Is.EqualTo(8));
            Assert.That(walletUpdates, Has.Count.EqualTo(8));
            Assert.That(facade.TryStartWave().Succeeded, Is.False);
        }

        [Test]
        public void FacadeReportsFailedSaveAsUnavailableAndRetainsUnclaimedResult()
        {
            bootstrapObject = new GameObject("EconomyBootstrapTest");
            var bootstrap = bootstrapObject.AddComponent<ResortGameplayBootstrap>();
            var disk = new TestProgressionPersistence();
            Assert.That(bootstrap.TryConfigureProgression(EconomyTestFixtures.Config(), disk), Is.True);
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(10000);
            disk.FailWrites = true;
            Assert.That(bootstrap.TryClaimWaveReward(bootstrap.CurrentWaveResult.RewardId).Status, Is.EqualTo(ResortGameplayCommandStatus.Unavailable));
            Assert.That(bootstrap.CurrentWaveResult.Claimed, Is.False);
            Assert.That(bootstrap.PersistenceDiagnostic, Is.Not.Empty);
        }

        [Test]
        public void ActiveWaveAutosaveRetriesFailedWriteBeforeTheNormalInterval()
        {
            bootstrapObject = new GameObject("EconomyBootstrapTest");
            var bootstrap = bootstrapObject.AddComponent<ResortGameplayBootstrap>();
            var disk = new TestProgressionPersistence();
            Assert.That(bootstrap.TryConfigureProgression(EconomyTestFixtures.Config(), disk), Is.True);
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(10);
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));

            var autosave = typeof(ResortGameplayBootstrap).GetMethod("SaveActiveWaveIfDue", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(autosave, Is.Not.Null);
            disk.FailWrites = true;
            LogAssert.Expect(LogType.Warning, "[Wave Autosave] Progress could not be saved: Injected disk failure");
            autosave.Invoke(bootstrap, null);
            Assert.That(disk.Data.ActiveWave, Is.Null);

            disk.FailWrites = false;
            bootstrap.AdvanceSimulation(0.5);
            autosave.Invoke(bootstrap, null);
            Assert.That(disk.Data.ActiveWave, Is.Null);

            bootstrap.AdvanceSimulation(0.5);
            autosave.Invoke(bootstrap, null);
            var savedAt = bootstrap.SimulationTime;
            Assert.That(disk.Data.ActiveWave.ClockTime, Is.EqualTo(savedAt));
            Assert.That(bootstrap.PersistenceDiagnostic, Is.Null);

            bootstrap.AdvanceSimulation(9);
            autosave.Invoke(bootstrap, null);
            Assert.That(disk.Data.ActiveWave.ClockTime, Is.EqualTo(savedAt));
            bootstrap.AdvanceSimulation(1);
            autosave.Invoke(bootstrap, null);
            Assert.That(disk.Data.ActiveWave.ClockTime, Is.EqualTo(bootstrap.SimulationTime));
        }

        [Test]
        public void RepeatedBackgroundNotificationDoesNotLoseAutomaticResume()
        {
            bootstrapObject = new GameObject("EconomyBootstrapTest");
            var bootstrap = bootstrapObject.AddComponent<ResortGameplayBootstrap>();
            Assert.That(bootstrap.TryConfigureProgression(EconomyTestFixtures.Config(), new TestProgressionPersistence()), Is.True);
            Assert.That(bootstrap.TryStartWave().Succeeded, Is.True);
            bootstrap.AdvanceSimulation(10);
            var pause = typeof(ResortGameplayBootstrap).GetMethod("OnApplicationPause", BindingFlags.Instance | BindingFlags.NonPublic);
            pause.Invoke(bootstrap, new object[] { true });
            pause.Invoke(bootstrap, new object[] { true });
            var time = bootstrap.SimulationTime;
            bootstrap.AdvanceSimulation(1000);
            Assert.That(bootstrap.SimulationTime, Is.EqualTo(time));
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_PAUSED));
            pause.Invoke(bootstrap, new object[] { false });
            Assert.That(bootstrap.CurrentPhase, Is.EqualTo(GamePhase.WAVE_ACTIVE));
        }

        [Test]
        public void JsonRoundTripPersistsUnclaimedAndClaimedResultsWithoutDuplicateCredit()
        {
            var path = Path.Combine(directory, "progress.json");
            var store = new JsonFileProgressionPersistence(path);
            Assert.That(store.Load(), Is.Null);
            using (var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), store)) EconomyTestFixtures.Complete(game);
            var before = store.Load();
            Assert.That(before.Result.Claimed, Is.False);
            using (var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), store))
                Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId), Is.True);
            using (var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), store))
            {
                Assert.That(game.Resources.Coins, Is.EqualTo(before.Result.Coins));
                Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId), Is.False);
                Assert.That(game.CurrentWaveResult.Waiting.Sum(x => x.ServedUnits), Is.EqualTo(before.Result.ServedUnits));
            }
            Assert.That(Directory.GetFiles(directory, "*.tmp"), Is.Empty);
        }

        // Regression: JsonUtility writes a null Result as a default object, which used to make the
        // second launch fail with "Awaiting wave cannot contain an unconsumed result."
        [Test]
        public void JsonCheckpointWithoutResultReloadsOnNextLaunch()
        {
            var path = Path.Combine(directory, "progress.json");
            var store = new JsonFileProgressionPersistence(path);
            using (var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), store))
                Assert.That(game.CurrentWaveResult, Is.Null);
            Assert.That(store.Load().Result, Is.Null);
            using (var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), store))
            {
                EconomyTestFixtures.FinishWaves(game, 1);
                Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.AWAITING_WAVE));
            }
            using (var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), store))
            {
                Assert.That(game.ClaimedWaves, Is.EqualTo(1));
                Assert.That(game.CurrentWaveResult, Is.Null);
            }
        }

        [Test]
        public void PausedUnboostedWaveWithWorkerMoveSavesAndReloadsTheActiveJsonCheckpoint()
        {
            var path = Path.Combine(directory, "unboosted-wave.json");
            var config = EconomyTestFixtures.Config(coins: 1000);
            var store = new JsonFileProgressionPersistence(path);
            using (var game = new ResortProgressionRuntime(config, store))
            {
                Assert.That(game.TryStartWave(), Is.True);
                game.Waves.Advance(45d);
                Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
                Assert.That(game.Waves.CaptureSnapshot().DemandArrived, Is.GreaterThan(0));
                Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar), Is.True);
                Assert.That(game.Waves.TryPauseWave(), Is.True);
                Assert.That(game.CanSaveActiveWave, Is.True);
                Assert.That(game.TrySaveProgress(), Is.True);
                Assert.That(game.LastFailureWasPersistence, Is.False);
                Assert.That(store.Load().ActiveWave, Is.Not.Null);
                Assert.That(store.Load().Workers.Single(worker => worker.BuildingId == BuildingId.BeachBar).WorkerId, Is.EqualTo(1));
            }

            using var restored = new ResortProgressionRuntime(config, new JsonFileProgressionPersistence(path));
            Assert.That(restored.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            Assert.That(restored.Clock.CurrentTime, Is.EqualTo(45d));
            Assert.That(restored.GetNextWave().WaveId, Is.EqualTo(1));
            Assert.That(restored.Workers.GetAssignedWorkerCount(BuildingId.Reception), Is.Zero);
            Assert.That(restored.Workers.GetAssignedWorkerCount(BuildingId.BeachBar), Is.EqualTo(1));
            Assert.That(restored.Resources, Is.EqualTo(new ResourceSnapshot(1000, 0, 0)));
        }

        [Test]
        public void PausedWaveWithoutWorkerMoveSavesAndRestoresTheActiveCheckpoint()
        {
            var path = Path.Combine(directory, "unchanged-wave.json");
            var config = EconomyTestFixtures.Config(coins: 1000);
            var store = new JsonFileProgressionPersistence(path);
            using (var game = new ResortProgressionRuntime(config, store))
            {
                Assert.That(game.TryStartWave(), Is.True);
                game.Waves.Advance(45d);
                Assert.That(game.Waves.TryPauseWave(), Is.True);
                Assert.That(game.CanSaveActiveWave, Is.True);
                Assert.That(game.TrySaveProgress(), Is.True, game.LastCommandError);
                Assert.That(store.Load().ActiveWave, Is.Not.Null);
            }
            using var restored = new ResortProgressionRuntime(config, store);
            Assert.That(restored.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            Assert.That(restored.Clock.CurrentTime, Is.EqualTo(45d));
            Assert.That(restored.Workers.GetAssignedWorkerCount(BuildingId.Reception), Is.EqualTo(1));
            Assert.That(restored.Workers.GetAssignedWorkerCount(BuildingId.BeachBar), Is.Zero);
        }

        [Test]
        public void InvalidJsonIsPreservedAndBlocksConfiguration()
        {
            var path = Path.Combine(directory, "progress.json");
            File.WriteAllText(path, "{ broken checkpoint");
            bootstrapObject = new GameObject("EconomyBootstrapTest");
            var bootstrap = bootstrapObject.AddComponent<ResortGameplayBootstrap>();
            Assert.That(bootstrap.TryConfigureProgression(EconomyTestFixtures.Config(), new JsonFileProgressionPersistence(path)), Is.False);
            Assert.That(bootstrap.IsConfigured, Is.False);
            Assert.That(bootstrap.ConfigurationDiagnostic, Is.Not.Empty);
            Assert.That(File.ReadAllText(path), Is.EqualTo("{ broken checkpoint"));
        }
    }
}
