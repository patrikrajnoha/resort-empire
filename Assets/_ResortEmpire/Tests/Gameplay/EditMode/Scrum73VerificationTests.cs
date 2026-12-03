using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.Gameplay.Integration;

namespace ResortEmpire.Gameplay.Tests
{
    public class Scrum73VerificationTests
    {
        [Test]
        public void JsonRestoresPurchasesWorkersUnlocksAndRewardsAcrossSessions()
        {
            var directory = Path.Combine(Path.GetTempPath(), "scrum73-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var store = new JsonFileProgressionPersistence(Path.Combine(directory, "save.json"));
                var config = EconomyTestFixtures.Config(10000);
                using (var game = new ResortProgressionRuntime(config, store))
                {
                    Assert.That(game.Workers.WorkerCount, Is.EqualTo(2));
                    EconomyTestFixtures.FinishWaves(game, 3);
                    Assert.That(game.TryPurchaseBuilding(BuildingId.Pool), Is.True, game.LastCommandError);
                    Assert.That(game.TryUpgradeBuilding(BuildingId.Reception), Is.True, game.LastCommandError);
                }
                var purchased = store.Load();
                using (var game = new ResortProgressionRuntime(config, store))
                {
                    Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.AWAITING_WAVE));
                    Assert.That(game.Resources.Coins, Is.EqualTo(purchased.Coins));
                    Assert.That(game.Buildings.States[0].Level, Is.EqualTo(2));
                    Assert.That(game.Buildings.States[0].Capacity, Is.EqualTo(5));
                    Assert.That(game.Buildings.Buildings[0].ServiceDuration, Is.EqualTo(12));
                    Assert.That(game.Buildings.Buildings[0].WorkerSlotCount, Is.EqualTo(1));
                    Assert.That(game.Buildings.States[3].IsOwned, Is.True);
                    Assert.That(game.Workers.WorkerCount, Is.EqualTo(3));
                    EconomyTestFixtures.FinishWaves(game, 3);
                    Assert.That(game.Buildings.States[4].IsEligible, Is.True);
                    Assert.That(game.Buildings.States[4].IsOwned, Is.False);
                }
                var unlocked = store.Load();
                using (var game = new ResortProgressionRuntime(config, store))
                {
                    Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.AWAITING_WAVE));
                    Assert.That(game.Resources.Coins, Is.EqualTo(unlocked.Coins));
                    Assert.That(game.Workers.WorkerCount, Is.EqualTo(3));
                    Assert.That(game.Buildings.States[4].IsEligible, Is.True);
                    Assert.That(game.Buildings.States[4].IsOwned, Is.False);
                    Assert.That(game.TryPurchaseBuilding(BuildingId.Bungalows), Is.True, game.LastCommandError);
                    EconomyTestFixtures.Complete(game);
                }
                var saved = store.Load();
                Assert.That(saved.Result.Claimed, Is.False);
                using (var game = new ResortProgressionRuntime(config, store))
                {
                    Assert.That(game.Buildings.States[3].IsOwned, Is.True);
                    Assert.That(game.Buildings.States[4].IsOwned, Is.True);
                    Assert.That(game.Workers.WorkerCount, Is.EqualTo(4));
                    Assert.That(game.Resources.Coins, Is.EqualTo(saved.Coins));
                    Assert.That(game.Resources.Energy, Is.EqualTo(saved.Energy));
                    Assert.That(game.Resources.ResortValue, Is.EqualTo(saved.ResortValue));
                    Assert.That(game.CurrentWaveResult.Claimed, Is.False);
                    Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId), Is.True, game.LastCommandError);
                }
                var invalidBuilding = saved.Copy();
                invalidBuilding.Buildings[3].BuildingId = (BuildingId)99;
                Assert.Throws<InvalidDataException>(() => ResortProgressionRuntime.ValidateSave(invalidBuilding, config));
                var invalidWorker = saved.Copy();
                invalidWorker.Workers[0].BuildingId = (BuildingId)99;
                Assert.Throws<InvalidDataException>(() => ResortProgressionRuntime.ValidateSave(invalidWorker, config));
                var duplicateWorker = saved.Copy();
                duplicateWorker.Workers[1].WorkerId = duplicateWorker.Workers[0].WorkerId;
                Assert.Throws<InvalidDataException>(() => ResortProgressionRuntime.ValidateSave(duplicateWorker, config));
                var claimed = store.Load();
                using (var game = new ResortProgressionRuntime(config, store))
                {
                    Assert.That(game.CurrentWaveResult.Claimed, Is.True);
                    Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId), Is.False);
                    Assert.That(game.Resources.Coins, Is.EqualTo(claimed.Coins));
                    Assert.That(game.Resources.Energy, Is.EqualTo(claimed.Energy));
                    Assert.That(game.Resources.ResortValue, Is.EqualTo(claimed.ResortValue));
                    Assert.That(game.TryContinueAfterResults(), Is.True, game.LastCommandError);
                    Assert.That(game.TryStartWave(), Is.True, game.LastCommandError);
                }
            }
            finally { Directory.Delete(directory, true); }
        }
    }
}