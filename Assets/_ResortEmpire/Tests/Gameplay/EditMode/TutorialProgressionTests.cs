using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class TutorialProgressionTests
    {
        [Test]
        public void WelcomeForecastAndWorkersAdvanceInOrderAndRestore()
        {
            var config = EconomyTestFixtures.Config();
            var slot = new TestProgressionPersistence();
            using (var game = new ResortProgressionRuntime(config, slot))
            {
                Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.Welcome));
                Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Workers), Is.False);
                Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Completed), Is.False);
                Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Forecast), Is.True);
                Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Forecast), Is.True);
                Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Workers), Is.True);
                Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Forecast), Is.False);
            }
            using var restored = new ResortProgressionRuntime(config, slot);
            Assert.That(restored.Tutorial, Is.EqualTo(TutorialMilestone.Workers));
            Assert.That(restored.State.CurrentState, Is.EqualTo(GamePhase.AWAITING_WAVE));
        }

        [Test]
        public void TabletStartupRetriesTheSaveAndRestoresWithoutAdvancingTheLesson()
        {
            var config = EconomyTestFixtures.Config();
            var slot = new TestProgressionPersistence();
            using (var game = new ResortProgressionRuntime(config, slot))
            {
                Assert.That(game.TryMarkTutorialTabletStarted(), Is.False);
                Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Forecast), Is.True);
                slot.FailWrites = true;
                Assert.That(game.TryMarkTutorialTabletStarted(), Is.False);
                Assert.That(game.TutorialTabletStarted, Is.True);
                Assert.That(game.HasPendingTutorialSave, Is.True);
                Assert.That(slot.Data.TutorialTabletStarted, Is.False);

                slot.FailWrites = false;
                Assert.That(game.TryAdvanceTutorial(game.Tutorial), Is.True);
                Assert.That(game.HasPendingTutorialSave, Is.False);
            }
            using var restored = new ResortProgressionRuntime(config, slot);
            Assert.That(restored.Tutorial, Is.EqualTo(TutorialMilestone.Forecast));
            Assert.That(restored.TutorialTabletStarted, Is.True);
        }

        [Test]
        public void OnlyACommittedWorkerMoveAdvancesAndItCanHappenBeforeWelcome()
        {
            var slot = new TestProgressionPersistence();
            using var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), slot);
            var original = game.Workers.Assignments.ToArray();
            Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.Restaurant), Is.False);
            slot.FailWrites = true;
            Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar), Is.False);
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.Welcome));
            Assert.That(game.Workers.Assignments, Is.EqualTo(original));

            slot.FailWrites = false;
            Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar), Is.True);
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.ReadyToStart));
            Assert.That(slot.Data.Tutorial, Is.EqualTo(TutorialMilestone.ReadyToStart));
            Assert.That(slot.Data.Workers.First().BuildingId, Is.EqualTo(BuildingId.BeachBar));
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Forecast), Is.False);
        }

        [Test]
        public void StartingEarlyAndMovingDuringWaveOneRecordsPracticeInTheNextCheckpoint()
        {
            var config = EconomyTestFixtures.Config();
            var slot = new TestProgressionPersistence();
            using (var game = new ResortProgressionRuntime(config, slot))
            {
                Assert.That(game.TryStartWave(), Is.True);
                Assert.That(game.TutorialWorkerPracticed, Is.False);
                game.Waves.Advance(6d);
                Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.Restaurant), Is.False);
                Assert.That(game.TutorialWorkerPracticed, Is.False);
                Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar), Is.True);
                Assert.That(game.TutorialWorkerPracticed, Is.True);
                Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Queues), Is.True);
                Assert.That(slot.Data.ActiveWave, Is.Null);
            }
            using var restored = new ResortProgressionRuntime(config, slot);
            Assert.That(restored.TutorialWorkerPracticed, Is.True);
            Assert.That(restored.State.CurrentState, Is.EqualTo(GamePhase.AWAITING_WAVE));
        }

        [TestCase(TutorialMilestone.Welcome)]
        [TestCase(TutorialMilestone.Workers)]
        [TestCase(TutorialMilestone.Queues)]
        public void SkipIsDurableAndDoesNotChangeGameplay(TutorialMilestone stage)
        {
            var config = EconomyTestFixtures.Config();
            var slot = new TestProgressionPersistence();
            using var game = new ResortProgressionRuntime(config, slot);
            if (stage == TutorialMilestone.Workers)
            {
                Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Forecast), Is.True);
                Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Workers), Is.True);
            }
            if (stage == TutorialMilestone.Queues)
            {
                Assert.That(game.TryStartWave(), Is.True);
                game.Waves.Advance(5d);
                Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Queues), Is.True);
                Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar), Is.True);
            }
            var phase = game.State.CurrentState;
            var time = game.Clock.CurrentTime;
            var resources = game.Resources;
            var workers = game.Workers.Assignments.ToArray();
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.True);
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.True);
            Assert.That(game.State.CurrentState, Is.EqualTo(phase));
            Assert.That(game.Clock.CurrentTime, Is.EqualTo(time));
            Assert.That(game.Resources, Is.EqualTo(resources));
            Assert.That(game.Workers.Assignments, Is.EqualTo(workers));
            Assert.That(slot.Data.ActiveWave, Is.Null, "An ordinary active wave retains its regular pre-wave checkpoint.");
            using var reload = new ResortProgressionRuntime(config, slot);
            Assert.That(reload.Tutorial, Is.EqualTo(TutorialMilestone.Skipped));
        }

        [Test]
        public void SkipSurvivesAWriteFailureInMemoryAndFlushesAsSoonAsStorageRecovers()
        {
            var slot = new TestProgressionPersistence();
            using var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), slot);
            slot.FailWrites = true;
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.False);
            Assert.That(game.HasPendingTutorialSave, Is.True);
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.Skipped));
            Assert.That(slot.Data.Tutorial, Is.EqualTo(TutorialMilestone.Welcome));

            slot.FailWrites = false;
            Assert.That(game.TryAdvanceTutorial(game.Tutorial), Is.True);
            Assert.That(game.HasPendingTutorialSave, Is.False);
            Assert.That(slot.Data.Tutorial, Is.EqualTo(TutorialMilestone.Skipped));
        }

        [Test]
        public void ClaimCompletesTheTutorialInTheSameTransactionAndFailureIsRetryable()
        {
            var slot = new TestProgressionPersistence();
            using var game = new ResortProgressionRuntime(EconomyTestFixtures.Config(), slot);
            EconomyTestFixtures.Complete(game);
            var reward = game.CurrentWaveResult.RewardId;
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.ReadyToStart));
            slot.FailWrites = true;
            Assert.That(game.TryClaimWaveReward(reward), Is.False);
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.ReadyToStart));
            Assert.That(game.ClaimedWaves, Is.Zero);
            slot.FailWrites = false;
            Assert.That(game.TryClaimWaveReward(reward), Is.True);
            Assert.That(game.TryClaimWaveReward(reward), Is.False);
            Assert.That(game.Tutorial, Is.EqualTo(TutorialMilestone.Completed));
            Assert.That(slot.Data.Tutorial, Is.EqualTo(TutorialMilestone.Completed));
            Assert.That(slot.Data.ClaimedRewardIds, Is.EqualTo(new[] { reward }));
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.False);
        }

        [Test]
        public void FailedFreeUpgradeKeepsTheOfferAndRetryCommitsItWithTheLevel()
        {
            var config = EconomyTestFixtures.Config();
            var slot = new TestProgressionPersistence();
            using (var game = new ResortProgressionRuntime(config, slot))
            {
                EconomyTestFixtures.FinishWaves(game, 1);
                var coins = game.Resources.Coins;
                var quote = game.Buildings.States[(int)BuildingId.Reception];
                Assert.That(quote.IsTutorialUpgradeFree, Is.True);
                Assert.That(quote.UpgradeCost, Is.Zero);
                slot.FailWrites = true;
                Assert.That(game.TryUpgradeBuilding(BuildingId.Reception), Is.False);
                Assert.That(game.LastFailureWasPersistence, Is.True);
                Assert.That(slot.Data.TutorialUpgradeConsumed, Is.False);
                Assert.That(game.Buildings.States[(int)BuildingId.Reception].Level, Is.EqualTo(quote.Level));
                Assert.That(game.Buildings.States[(int)BuildingId.Reception].UpgradeCost, Is.Zero);
                Assert.That(game.Resources.Coins, Is.EqualTo(coins));

                slot.FailWrites = false;
                Assert.That(game.TryUpgradeBuilding(BuildingId.Reception), Is.True, game.LastCommandError);
                Assert.That(slot.Data.TutorialUpgradeConsumed, Is.True);
                Assert.That(slot.Data.Buildings[(int)BuildingId.Reception].Level, Is.EqualTo(quote.Level + 1));
                Assert.That(game.Buildings.States[(int)BuildingId.Reception].Capacity, Is.EqualTo(quote.NextCapacity));
                Assert.That(game.Resources.Coins, Is.EqualTo(coins));
            }

            using var restored = new ResortProgressionRuntime(config, slot);
            Assert.That(restored.Buildings.States[(int)BuildingId.Reception].UpgradeCost, Is.EqualTo(config.UpgradeCosts[1]));
            Assert.That(restored.Buildings.States[(int)BuildingId.Restaurant].UpgradeCost, Is.EqualTo(config.UpgradeCosts[0]));
        }

        [Test]
        public void SkippedTutorialKeepsTheNormalUpgradePriceAfterWaveOne()
        {
            var config = EconomyTestFixtures.Config(1000);
            var slot = new TestProgressionPersistence();
            using var game = new ResortProgressionRuntime(config, slot);
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.True);
            EconomyTestFixtures.FinishWaves(game, 1);

            var coins = game.Resources.Coins;
            var quote = game.Buildings.States[(int)BuildingId.Reception];
            Assert.That(quote.IsTutorialUpgradeFree, Is.False);
            Assert.That(quote.UpgradeCost, Is.EqualTo(config.UpgradeCosts[0]));
            Assert.That(game.TryUpgradeBuilding(BuildingId.Reception), Is.True);
            Assert.That(game.Resources.Coins, Is.EqualTo(coins - quote.UpgradeCost.Value));
            Assert.That(slot.Data.TutorialUpgradeConsumed, Is.False);
        }

        [Test]
        public void SkippingAnExistingActiveCheckpointRetainsItsSavedWaveAndWorkerState()
        {
            var config = EconomyTestFixtures.Config();
            config.InitialEnergy = config.EnergyBoostCost;
            var slot = new TestProgressionPersistence();
            using var game = new ResortProgressionRuntime(config, slot);
            Assert.That(game.TryStartWave(), Is.True);
            game.Waves.Advance(6d);
            Assert.That(game.TryUseEnergyBoost(BuildingId.Reception), Is.True, game.LastCommandError);
            var activeBefore = JsonUtility.ToJson(slot.Data.ActiveWave);
            Assert.That(game.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.True);
            Assert.That(JsonUtility.ToJson(slot.Data.ActiveWave), Is.EqualTo(activeBefore));
            using var restored = new ResortProgressionRuntime(config, slot);
            Assert.That(restored.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            Assert.That(restored.Tutorial, Is.EqualTo(TutorialMilestone.Skipped));
        }

        [Test]
        public void LegacyActiveFirstWaveResumesAtTheLiveLessons()
        {
            var config = EconomyTestFixtures.Config();
            config.InitialEnergy = config.EnergyBoostCost;
            var slot = new TestProgressionPersistence();
            using (var game = new ResortProgressionRuntime(config, slot))
            {
                Assert.That(game.TryStartWave(), Is.True);
                game.Waves.Advance(6d);
                Assert.That(game.TryUseEnergyBoost(BuildingId.Reception), Is.True);
            }
            // A save from before SCRUM-40 has the default value when the new field is absent.
            slot.Data.Tutorial = TutorialMilestone.Welcome;
            using var restored = new ResortProgressionRuntime(config, slot);
            Assert.That(restored.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
            Assert.That(restored.Tutorial, Is.EqualTo(TutorialMilestone.ReadyToStart));
            Assert.That(restored.TryAdvanceTutorial(TutorialMilestone.Queues), Is.True);
        }

        [Test]
        public void LegacyProfilesAndNewTutorialProgressAreIsolatedBySaveSlot()
        {
            var root = Path.Combine(Path.GetTempPath(), "resort-tutorial-" + Guid.NewGuid().ToString("N"));
            try
            {
                var config = EconomyTestFixtures.Config();
                var legacyPath = SaveSlotStorage.GetSlotPath(root, 1);
                var freshPath = SaveSlotStorage.GetSlotPath(root, 2);
                var legacyPersistence = new JsonFileProgressionPersistence(legacyPath);
                var freshPersistence = new JsonFileProgressionPersistence(freshPath);
                using (var old = new ResortProgressionRuntime(config, legacyPersistence))
                    EconomyTestFixtures.FinishWaves(old, 1);
                var json = File.ReadAllText(legacyPath);
                File.WriteAllText(legacyPath, Regex.Replace(json, @",\s*""Tutorial""\s*:\s*\d+", ""));
                StringAssert.DoesNotContain("\"Tutorial\"", File.ReadAllText(legacyPath));

                using var legacy = new ResortProgressionRuntime(config, legacyPersistence);
                using var fresh = new ResortProgressionRuntime(config, freshPersistence);
                Assert.That(legacy.Tutorial, Is.EqualTo(TutorialMilestone.Completed));
                Assert.That(legacy.GetNextWave().WaveId, Is.EqualTo(2));
                Assert.That(fresh.Tutorial, Is.EqualTo(TutorialMilestone.Welcome));
                Assert.That(fresh.TryAdvanceTutorial(TutorialMilestone.Skipped), Is.True);
                Assert.That(legacyPersistence.Load().Tutorial, Is.EqualTo(TutorialMilestone.Completed));
                Assert.That(freshPersistence.Load().Tutorial, Is.EqualTo(TutorialMilestone.Skipped));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }
    }
}
