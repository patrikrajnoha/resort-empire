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
                ResourceSnapshot purchasedResources;
                (int WorkerId, BuildingId BuildingId)[] poolAssignments;
                (int WorkerId, BuildingId BuildingId)[] bungalowAssignments;
                ResourceSnapshot unlockedResources;
                ResourceSnapshot unclaimedResources;
                ResourceSnapshot claimedResources;
                using (var game = new ResortProgressionRuntime(config, store))
                {
                    Assert.That(game.Workers.WorkerCount, Is.EqualTo(2));
                    var receptionWorker = WorkerAt(game, BuildingId.Reception);
                    var restaurantWorker = WorkerAt(game, BuildingId.Restaurant);
                    EconomyTestFixtures.FinishWaves(game, 3);
                    Assert.That(game.TryPurchaseBuilding(BuildingId.Pool), Is.True, game.LastCommandError);
                    Assert.That(game.TryUpgradeBuilding(BuildingId.Reception), Is.True, game.LastCommandError);
                    Assert.That(game.TryReassignWorker(BuildingId.Reception, BuildingId.BeachBar), Is.True, game.LastCommandError);
                    poolAssignments = new[]
                    {
                        (receptionWorker, BuildingId.BeachBar),
                        (restaurantWorker, BuildingId.Restaurant),
                        (WorkerAt(game, BuildingId.Pool), BuildingId.Pool)
                    };
                    Assert.That(poolAssignments.Select(worker => worker.WorkerId), Is.Unique);
                    Assert.That(Assignments(game), Is.EquivalentTo(poolAssignments));
                    purchasedResources = game.Resources;
                }
                using (var game = new ResortProgressionRuntime(config, store))
                {
                    Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.AWAITING_WAVE));
                    Assert.That(game.Resources, Is.EqualTo(purchasedResources));
                    Assert.That(game.Buildings.States[0].Level, Is.EqualTo(2));
                    Assert.That(game.Buildings.States[0].Capacity, Is.EqualTo(5));
                    Assert.That(game.Buildings.Buildings[0].ServiceDuration, Is.EqualTo(12));
                    Assert.That(game.Buildings.Buildings[0].WorkerSlotCount, Is.EqualTo(1));
                    Assert.That(game.Buildings.States[3].IsOwned, Is.True);
                    Assert.That(Assignments(game), Is.EquivalentTo(poolAssignments));
                    EconomyTestFixtures.FinishWaves(game, 3);
                    Assert.That(game.Buildings.States[4].IsEligible, Is.True);
                    Assert.That(game.Buildings.States[4].IsOwned, Is.False);
                    unlockedResources = game.Resources;
                }
                using (var game = new ResortProgressionRuntime(config, store))
                {
                    Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.AWAITING_WAVE));
                    Assert.That(game.Resources, Is.EqualTo(unlockedResources));
                    Assert.That(Assignments(game), Is.EquivalentTo(poolAssignments));
                    Assert.That(game.Buildings.States[4].IsEligible, Is.True);
                    Assert.That(game.Buildings.States[4].IsOwned, Is.False);
                    Assert.That(game.TryPurchaseBuilding(BuildingId.Bungalows), Is.True, game.LastCommandError);
                    bungalowAssignments = poolAssignments.Append((WorkerAt(game, BuildingId.Bungalows), BuildingId.Bungalows)).ToArray();
                    Assert.That(bungalowAssignments.Select(worker => worker.WorkerId), Is.Unique);
                    Assert.That(Assignments(game), Is.EquivalentTo(bungalowAssignments));
                    EconomyTestFixtures.Complete(game);
                    unclaimedResources = game.Resources;
                }
                var saved = store.Load();
                Assert.That(saved.Result.Claimed, Is.False);
                using (var game = new ResortProgressionRuntime(config, store))
                {
                    Assert.That(game.Buildings.States[3].IsOwned, Is.True);
                    Assert.That(game.Buildings.States[4].IsOwned, Is.True);
                    Assert.That(Assignments(game), Is.EquivalentTo(bungalowAssignments));
                    Assert.That(game.Resources, Is.EqualTo(unclaimedResources));
                    Assert.That(game.CurrentWaveResult.Claimed, Is.False);
                    Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId), Is.True, game.LastCommandError);
                    claimedResources = game.Resources;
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
                using (var game = new ResortProgressionRuntime(config, store))
                {
                    Assert.That(game.CurrentWaveResult.Claimed, Is.True);
                    Assert.That(Assignments(game), Is.EquivalentTo(bungalowAssignments));
                    Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId), Is.False);
                    Assert.That(game.Resources, Is.EqualTo(claimedResources));
                    Assert.That(game.TryContinueAfterResults(), Is.True, game.LastCommandError);
                    Assert.That(game.TryStartWave(), Is.True, game.LastCommandError);
                }
            }
            finally { Directory.Delete(directory, true); }
        }

        private static int WorkerAt(ResortProgressionRuntime game, BuildingId building) =>
            game.Workers.Assignments.Single(worker => worker.BuildingId == building).WorkerId;

        private static (int WorkerId, BuildingId BuildingId)[] Assignments(ResortProgressionRuntime game) =>
            game.Workers.Assignments.Select(worker => (worker.WorkerId, worker.BuildingId)).ToArray();
    }
}
