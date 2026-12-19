using System;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class ReputationProgressionTests
    {
        private static ProgressionConfig Config(int coins = 0)
        {
            var config = EconomyTestFixtures.Config(coins);
            config.InitialReputation = 7;
            config.SuccessfulVipReputationReward = 4;
            config.ReputationMilestones = new[]
            {
                new ReputationMilestone { Id = "second", Threshold = 14 },
                new ReputationMilestone { Id = "first", Threshold = 10 }
            };
            config.WaveReputationRewards = new[] { 1, 2, 3, 4, 5 };
            config.BuildingReputationGates = new[] { "", "", "", "first", "second" };
            config.UpgradeReputationGates = new[] { "first", "second" };
            return config;
        }

        [Test]
        public void ConfiguredWaveAwardIsFrozenInResultAndAppliedOnceAfterRestoring()
        {
            var config = Config();
            var disk = new TestProgressionPersistence();
            string id;
            int award;
            using (var game = new ResortProgressionRuntime(config, disk))
            {
                Assert.That(game.Resources.Reputation, Is.EqualTo(7));
                EconomyTestFixtures.Complete(game);
                var result = game.CurrentWaveResult;
                award = config.WaveReputationRewards[result.Stars - 1];
                Assert.That(result.Rewards.Reputation, Is.EqualTo(award));
                Assert.That(game.Resources.Reputation, Is.EqualTo(7));
                id = result.RewardId;
            }
            config.WaveReputationRewards = new[] { 20, 20, 20, 20, 20 };
            using (var game = new ResortProgressionRuntime(config, disk))
            {
                disk.FailWrites = true;
                Assert.That(game.TryClaimWaveReward(id), Is.False);
                Assert.That(game.Resources.Reputation, Is.EqualTo(7));
                Assert.That(disk.Data.ClaimedRewardIds, Is.Empty);
                disk.FailWrites = false;
                Assert.That(game.TryClaimWaveReward(id), Is.True);
                Assert.That(game.TryClaimWaveReward(id), Is.False);
                Assert.That(game.Resources.Reputation, Is.EqualTo(7 + award));
            }
            using var restored = new ResortProgressionRuntime(config, disk);
            Assert.That(restored.TryClaimWaveReward(id), Is.False);
            Assert.That(restored.Resources.Reputation, Is.EqualTo(7 + award));
        }

        [TestCase(9, false)]
        [TestCase(10, true)]
        [TestCase(11, true)]
        [TestCase(14, true)]
        public void ReputationAndWaveGatesRequireManualAffordablePurchases(int reputation, bool reached)
        {
            var config = Config(1000);
            config.InitialReputation = reputation;
            config.WaveReputationRewards = null;
            using var game = new ResortProgressionRuntime(config, new TestProgressionPersistence());
            Assert.That(game.HasReachedReputationMilestone("first"), Is.EqualTo(reached));
            Assert.That(game.HasReachedReputationMilestone("second"), Is.EqualTo(reputation >= 14));
            Assert.That(game.HasReachedReputationMilestone("missing"), Is.False);
            Assert.That(game.NextReputationMilestone?.Threshold, Is.EqualTo(reputation < 10 ? (int?)10 : reputation < 14 ? 14 : null));
            Assert.That(game.Buildings.States[(int)BuildingId.Pool].IsEligible, Is.False);
            Assert.That(game.TryUpgradeBuilding(BuildingId.Reception), Is.EqualTo(reached));

            EconomyTestFixtures.FinishWaves(game, 3);
            var pool = game.Buildings.States[(int)BuildingId.Pool];
            Assert.That(pool.IsEligible, Is.EqualTo(reached));
            Assert.That(pool.IsOwned, Is.False);
            Assert.That(game.Buildings.States[(int)BuildingId.Bungalows].IsEligible, Is.False);
            Assert.That(game.TryPurchaseBuilding(BuildingId.Pool), Is.EqualTo(reached));
            Assert.That(game.TryPurchaseBuilding(BuildingId.Pool), Is.False);
            Assert.That(game.Resources.Reputation, Is.EqualTo(reputation));
        }

        [Test]
        public void EligibleBuildingAndUpgradeStillRequireCoins()
        {
            var config = Config();
            config.InitialReputation = 14;
            var disk = new TestProgressionPersistence { Data = ResortProgressionRuntime.CreateDebugWavePreset(config, 7) };
            using var game = new ResortProgressionRuntime(config, disk);
            var pool = game.Buildings.States[(int)BuildingId.Pool];
            Assert.That(pool.IsEligible, Is.True);
            Assert.That(pool.IsOwned, Is.False);
            Assert.That(game.TryPurchaseBuilding(BuildingId.Pool), Is.False);
            Assert.That(game.Buildings.States[(int)BuildingId.Reception].IsUpgradeEligible, Is.True);
            Assert.That(game.TryUpgradeBuilding(BuildingId.Reception), Is.False);
            Assert.That(game.Resources.Reputation, Is.EqualTo(14));
        }

        [Test]
        public void SuccessfulVipAwardsUseTheSameLedgerAndPreserveEarlierMilestones()
        {
            var config = Config();
            var firstVisit = Guid.NewGuid();
            var secondVisit = Guid.NewGuid();
            var disk = new TestProgressionPersistence();
            using (var game = new ResortProgressionRuntime(config, disk))
            {
                var before = game.Resources;
                Assert.That(game.TryClaimVipReward("another profile", firstVisit, true), Is.False);
                Assert.That(game.TryClaimVipReward(game.ProfileId, firstVisit, false), Is.False);
                Assert.That(game.TryClaimVipReward(game.ProfileId, firstVisit, true), Is.True);
                Assert.That(game.Resources, Is.EqualTo(new ResourceSnapshot(before.Coins, before.Energy, before.ResortValue, 11)));
                Assert.That(game.HasReachedReputationMilestone("first"), Is.True);
                Assert.That(game.TryClaimVipReward(game.ProfileId, firstVisit, true), Is.False);
                EconomyTestFixtures.FinishWaves(game, 1);
                Assert.That(game.TryClaimVipReward(game.ProfileId, secondVisit, true), Is.True);
                Assert.That(game.HasReachedReputationMilestone("second"), Is.True);
                Assert.That(game.HasReachedReputationMilestone("first"), Is.True);
                Assert.That(game.NextReputationMilestone, Is.Null);
            }
            using var restored = new ResortProgressionRuntime(config, disk);
            Assert.That(restored.Resources.Reputation, Is.GreaterThanOrEqualTo(15));
            Assert.That(restored.TryClaimVipReward(restored.ProfileId, firstVisit, true), Is.False);
            Assert.That(restored.TryClaimVipReward(restored.ProfileId, secondVisit, true), Is.False);
            Assert.That(disk.Data.ClaimedRewardIds.Count, Is.EqualTo(3));
        }

        [Test]
        public void DiskSlotsAndCloudPayloadPreserveBalancesAndRewardReplayProtection()
        {
            var config = Config();
            using var root = new TemporarySaveRoot();
            var slotOne = SaveSlotStorage.CreatePersistence(root.Path, 1);
            var slotOnePath = SaveSlotStorage.GetSlotPath(root.Path, 1);
            var slotTwo = SaveSlotStorage.CreatePersistence(root.Path, 2);
            var visit = Guid.NewGuid();
            string waveId;
            string profile;
            int total;
            using (var game = new ResortProgressionRuntime(config, slotOne))
            {
                profile = game.ProfileId;
                Assert.That(game.TryClaimVipReward(profile, visit, true), Is.True);
                EconomyTestFixtures.Complete(game);
                waveId = game.CurrentWaveResult.RewardId;
                EconomyTestFixtures.ClaimAndContinue(game);
                total = game.Resources.Reputation;
            }
            using (var otherSlot = new ResortProgressionRuntime(config, slotTwo))
            {
                Assert.That(otherSlot.Resources.Reputation, Is.EqualTo(7));
                Assert.That(otherSlot.TryClaimVipReward(profile, visit, true), Is.False);
            }
            using (var restarted = new ResortProgressionRuntime(config, new JsonFileProgressionPersistence(slotOnePath)))
                Assert.That(restarted.Resources.Reputation, Is.EqualTo(total));
            var payload = File.ReadAllText(slotOnePath);
            var cloud = FirebaseTrackingService.ValidateCloudPayload(payload, FirebaseTrackingService.CloudPayloadChecksum(payload), profile, config);
            using var restored = new ResortProgressionRuntime(config, new TestProgressionPersistence { Data = cloud });
            Assert.That(restored.Resources.Reputation, Is.EqualTo(total));
            Assert.That(restored.TryClaimVipReward(profile, visit, true), Is.False);
            Assert.That(restored.TryClaimWaveReward(waveId), Is.False);
        }

        [Test]
        public void LegacyJsonDefaultsToZeroIncludingPendingWaveAwards()
        {
            var config = Config();
            using var root = new TemporarySaveRoot();
            var disk = SaveSlotStorage.CreatePersistence(root.Path, 1);
            var path = SaveSlotStorage.GetSlotPath(root.Path, 1);
            string profile;
            using (var original = new ResortProgressionRuntime(config, disk))
            {
                EconomyTestFixtures.FinishWaves(original, 1);
                EconomyTestFixtures.Complete(original);
                profile = original.ProfileId;
            }
            var legacy = Regex.Replace(File.ReadAllText(path), @"""(?:Reputation|Materials|Gems)""\s*:\s*\d+\s*,", "");
            legacy = Regex.Replace(legacy, @"(""Version""\s*:\s*)2", "${1}1");
            File.WriteAllText(path, legacy);
            var cloud = FirebaseTrackingService.ValidateCloudPayload(legacy, FirebaseTrackingService.CloudPayloadChecksum(legacy), profile, config);
            Assert.That(cloud.Reputation, Is.Zero);
            using var restored = new ResortProgressionRuntime(config, disk);
            Assert.That(restored.Resources.Reputation, Is.Zero);
            Assert.That(restored.TryClaimWaveReward(profile + ":wave:1"), Is.False);
            Assert.That(restored.CurrentWaveResult.Rewards.Reputation, Is.Zero);
            EconomyTestFixtures.ClaimAndContinue(restored);
            Assert.That(restored.Resources.Reputation, Is.Zero);
        }

        [Test]
        public void SpendingEnergyAndRestoringTheActiveWaveRetainsReputation()
        {
            var config = Config();
            config.InitialEnergy = config.EnergyBoostCost;
            var disk = new TestProgressionPersistence();
            using (var game = new ResortProgressionRuntime(config, disk))
            {
                Assert.That(game.TryStartWave(), Is.True);
                game.Waves.Advance(10);
                Assert.That(game.TryUseEnergyBoost(BuildingId.Reception), Is.True, game.LastCommandError);
                Assert.That(game.Resources.Reputation, Is.EqualTo(config.InitialReputation));
                Assert.That(game.TrySaveProgress(), Is.True, game.LastCommandError);
            }
            using var restored = new ResortProgressionRuntime(config, disk);
            Assert.That(restored.Resources.Reputation, Is.EqualTo(config.InitialReputation));
            Assert.That(restored.Resources.Energy, Is.Zero);
        }

        [Test]
        public void ReputationCannotBeNegativeAndSaturatesWithoutBlockingRewards()
        {
            var config = Config();
            config.SuccessfulVipReputationReward = -1;
            Assert.Throws<ArgumentException>(() => config.Validate());
            config.SuccessfulVipReputationReward = 4;
            config.InitialReputation = int.MaxValue;
            var disk = new TestProgressionPersistence();
            using var game = new ResortProgressionRuntime(config, disk);
            Assert.That(game.TryClaimVipReward(game.ProfileId, Guid.NewGuid(), true), Is.True);
            EconomyTestFixtures.FinishWaves(game, 1);
            Assert.That(game.Resources.Reputation, Is.EqualTo(int.MaxValue));
            disk.Data.Reputation = -1;
            Assert.Throws<InvalidDataException>(() => new ResortProgressionRuntime(config, disk));
        }

        private sealed class TemporarySaveRoot : IDisposable
        {
            public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "resort-reputation-" + Guid.NewGuid().ToString("N"));
            public void Dispose()
            {
                if (Directory.Exists(Path)) Directory.Delete(Path, true);
            }
        }
    }
}
