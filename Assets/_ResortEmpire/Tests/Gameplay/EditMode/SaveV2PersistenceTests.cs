using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class SaveV2PersistenceTests
    {
        private string root;
        private string path;
        private ProgressionConfig config;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "resort-save-v2-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            path = Path.Combine(root, "checkpoint.json");
            config = EconomyTestFixtures.Config(1000);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        [Test]
        public void CurrentCheckpointPreservesMvpBalancesAndDoesNotRewriteOnLoad()
        {
            var disk = new JsonFileProgressionPersistence(path);
            using (new ResortProgressionRuntime(config, disk)) { }
            var data = disk.Load();
            Assert.That(data.Version, Is.EqualTo(2));
            data.Materials = 12;
            data.Gems = 3;
            disk.Save(data);
            var timestamp = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, timestamp);
            using var restored = new ResortProgressionRuntime(config, new JsonFileProgressionPersistence(path));
            Assert.That(File.GetLastWriteTimeUtc(path), Is.EqualTo(timestamp));
            Assert.That(restored.TryUpgradeBuilding(BuildingId.Reception), Is.True, restored.LastCommandError);
            Assert.That(disk.Load().Materials, Is.EqualTo(12));
            Assert.That(disk.Load().Gems, Is.EqualTo(3));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LegacyMigrationKeepsProfileActiveWaveBuildingsWorkersAndClaimLedger(bool withReputation)
        {
            config.InitialReputation = 7;
            var memory = new TestProgressionPersistence();
            using (var seed = new ResortProgressionRuntime(config, memory))
            {
                Assert.That(seed.TryUpgradeBuilding(BuildingId.Reception), Is.True);
                EconomyTestFixtures.FinishWaves(seed, 3);
                Assert.That(seed.TryPurchaseBuilding(BuildingId.Pool), Is.True);
                Assert.That(seed.TryStartWave(), Is.True);
                seed.Waves.Advance(32);
                Assert.That(seed.TrySaveProgress(), Is.True);
            }
            var before = memory.Data;
            var legacy = Legacy(before, withReputation);
            File.WriteAllText(path, legacy);
            var disk = new JsonFileProgressionPersistence(path);
            Assert.That(disk.Load().Version, Is.EqualTo(1));
            using (var migrated = new ResortProgressionRuntime(config, disk))
                Assert.That(migrated.Resources.Reputation, Is.EqualTo(withReputation ? 7 : 0));
            var after = disk.Load();
            Assert.That(after.Version, Is.EqualTo(2));
            Assert.That(after.ProfileId, Is.EqualTo(before.ProfileId));
            Assert.That(after.Coins, Is.EqualTo(before.Coins));
            Assert.That(after.Energy, Is.EqualTo(before.Energy));
            Assert.That(after.ResortValue, Is.EqualTo(before.ResortValue));
            Assert.That(after.Materials, Is.Zero);
            Assert.That(after.Gems, Is.Zero);
            Assert.That(after.Buildings.Select(b => b.Level), Is.EqualTo(before.Buildings.Select(b => b.Level)));
            Assert.That(after.Workers.Select(w => (w.WorkerId, w.BuildingId)),
                Is.EqualTo(before.Workers.Select(w => (w.WorkerId, w.BuildingId))));
            Assert.That(after.ClaimedRewardIds, Is.EqualTo(before.ClaimedRewardIds));
            Assert.That(after.ActiveWave.ArrivalElapsed, Is.EqualTo(before.ActiveWave.ArrivalElapsed));
            Assert.That(File.ReadAllText(path + ".v1-backup"), Is.EqualTo(legacy));
            var bytes = File.ReadAllBytes(path);
            using (new ResortProgressionRuntime(config, new JsonFileProgressionPersistence(path))) { }
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        }

        [Test]
        public void InterruptedStagingAndIncompleteCheckpointLeaveTheCommittedSaveUntouched()
        {
            var disk = new JsonFileProgressionPersistence(path);
            using (new ResortProgressionRuntime(config, disk)) { }
            var before = File.ReadAllBytes(path);
            File.WriteAllText(path + ".interrupted.tmp", "{\"Version\":2,");
            Assert.Throws<IOException>(() => disk.Save(new ProgressionSaveData()));
            using var restored = new ResortProgressionRuntime(config, new JsonFileProgressionPersistence(path));
            Assert.That(restored.Resources.Coins, Is.EqualTo(config.InitialCoins));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        }

        [TestCase(null)]
        [TestCase("0")]
        [TestCase("3")]
        [TestCase("-1")]
        [TestCase("\"1\"")]
        [TestCase("1.0")]
        [TestCase("null")]
        [TestCase("duplicate")]
        [TestCase("malformed")]
        [TestCase("missing-coins")]
        public void InvalidOrUnsupportedSaveIsNeverReplaced(string version)
        {
            var memory = new TestProgressionPersistence();
            using (new ResortProgressionRuntime(config, memory)) { }
            var json = JObject.Parse(Legacy(memory.Data, false));
            if (version == null) json.Remove("Version");
            else if (version == "missing-coins") json.Remove("Coins");
            else if (version != "duplicate" && version != "malformed") json["Version"] = JToken.Parse(version);
            var content = version == "malformed" ? "{ \"Version\":1," : json.ToString();
            if (version == "duplicate") content = "{\"Version\":1," + content.Substring(1);
            File.WriteAllText(path, content);
            Assert.Throws<InvalidDataException>(() => new ResortProgressionRuntime(config, new JsonFileProgressionPersistence(path)));
            Assert.That(File.ReadAllText(path), Is.EqualTo(content));
            Assert.That(File.Exists(path + ".v1-backup"), Is.False);
        }

        [Test]
        public void PreSlotSaveIsValidatedBeforeSlotOneIsCreated()
        {
            var memory = new TestProgressionPersistence();
            using (new ResortProgressionRuntime(config, memory)) { }
            var legacyPath = Path.Combine(root, "resort-progress-v1.json");
            var invalid = JObject.Parse(Legacy(memory.Data, false));
            invalid["Coins"] = -1;
            File.WriteAllText(legacyPath, invalid.ToString());
            var slot = SaveSlotStorage.GetSlotPath(root, 1);
            Assert.That(SaveSlotStorage.GetMetadata(root, 1, config).Status, Is.EqualTo(SaveSlotStatus.Corrupted));
            Assert.Throws<InvalidDataException>(() => new ResortProgressionRuntime(config, SaveSlotStorage.CreatePersistence(root, 1)));
            Assert.That(File.Exists(slot), Is.False);
            var legacy = Legacy(memory.Data, false);
            File.WriteAllText(legacyPath, legacy);
            Assert.That(SaveSlotStorage.GetMetadata(root, 1, config).Status, Is.EqualTo(SaveSlotStatus.Occupied));
            Assert.That(File.Exists(slot), Is.False);
            var snapshotPath = typeof(SaveSlotStorage).GetMethod("GetSnapshotPath", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(snapshotPath.Invoke(null, new object[] { root, 1 }), Is.EqualTo(legacyPath));
            using (new ResortProgressionRuntime(config, SaveSlotStorage.CreatePersistence(root, 1))) { }
            Assert.That(new JsonFileProgressionPersistence(slot).Load().Version, Is.EqualTo(2));
            Assert.That(snapshotPath.Invoke(null, new object[] { root, 1 }), Is.EqualTo(slot));
            Assert.That(File.ReadAllText(legacyPath), Is.EqualTo(legacy));
            Assert.That(File.Exists(SaveSlotStorage.GetSlotPath(root, 2)), Is.False);
        }

        [Test]
        public void LegacyCloudPayloadKeepsClaimedReputationAndReturnsCurrentSchema()
        {
            config.InitialReputation = 6;
            config.WaveReputationRewards = new[] { 4, 4, 4, 4, 4 };
            var memory = new TestProgressionPersistence();
            string reward;
            using (var seed = new ResortProgressionRuntime(config, memory))
            {
                EconomyTestFixtures.Complete(seed);
                reward = seed.CurrentWaveResult.RewardId;
                EconomyTestFixtures.ClaimAndContinue(seed);
            }
            var fixture = JObject.Parse(Legacy(memory.Data, true));
            fixture.Remove("Tutorial");
            var legacy = fixture.ToString();
            var restored = FirebaseTrackingService.ValidateCloudPayload(legacy, FirebaseTrackingService.CloudPayloadChecksum(legacy),
                memory.Data.ProfileId, config);
            Assert.That(restored.Version, Is.EqualTo(2));
            Assert.That(restored.Reputation, Is.EqualTo(10));
            Assert.That(restored.Tutorial, Is.EqualTo(TutorialMilestone.Completed));
            using var game = new ResortProgressionRuntime(config, new TestProgressionPersistence { Data = restored });
            Assert.That(game.TryClaimWaveReward(reward), Is.False);
            Assert.That(game.Resources.Reputation, Is.EqualTo(10));
        }

        [Test]
        public void BlockedUpgradeAndMigrationKeepOriginalBytesAndCanRetry()
        {
            RequireWindows();
            var disk = new JsonFileProgressionPersistence(path);
            using (var game = new ResortProgressionRuntime(config, disk))
            {
                var before = File.ReadAllBytes(path);
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Assert.That(game.TryUpgradeBuilding(BuildingId.Reception), Is.False);
                    Assert.That(game.LastFailureWasPersistence, Is.True);
                    Assert.That(game.Resources.Coins, Is.EqualTo(1000));
                    Assert.That(game.Buildings.States[(int)BuildingId.Reception].Level, Is.EqualTo(1));
                    Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
                }
                Assert.That(game.TryUpgradeBuilding(BuildingId.Reception), Is.True, game.LastCommandError);
            }
            var legacy = Legacy(disk.Load(), false);
            File.WriteAllText(path, legacy);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Throws<IOException>(() => new ResortProgressionRuntime(config, new JsonFileProgressionPersistence(path)));
                Assert.That(File.ReadAllText(path), Is.EqualTo(legacy));
                Assert.That(Directory.GetFiles(root, "*.tmp"), Is.Empty);
            }
            using var recovered = new ResortProgressionRuntime(config, new JsonFileProgressionPersistence(path));
            Assert.That(recovered.Buildings.States[(int)BuildingId.Reception].Level, Is.EqualTo(2));
            Assert.That(File.ReadAllText(path + ".v1-backup"), Is.EqualTo(legacy));
        }

        [Test]
        public void BriefWindowsReaderContentionDoesNotLoseLastValidSave()
        {
            RequireWindows();
            var disk = new JsonFileProgressionPersistence(path);
            using (new ResortProgressionRuntime(config, disk)) { }
            var data = disk.Load();
            data.Coins = 777;
            using var locked = new ManualResetEventSlim();
            var reader = Task.Run(() =>
            {
                using var handle = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                locked.Set();
                Thread.Sleep(15);
            });
            try
            {
                Assert.That(locked.Wait(1000), Is.True);
                disk.Save(data);
            }
            finally { reader.GetAwaiter().GetResult(); }
            Assert.That(disk.Load().Coins, Is.EqualTo(777));
            Assert.That(Directory.GetFiles(root, "*.tmp"), Is.Empty);
        }

        [Test]
        public void ConcurrentReadersAndWritersSeeOnlyWholeCheckpointsAcrossRepeatedSaves()
        {
            var disk = new JsonFileProgressionPersistence(path);
            using (new ResortProgressionRuntime(config, disk)) { }
            var seed = disk.Load();
            var errors = new List<Exception>();
            var gate = new object();
            var tasks = Enumerable.Range(0, 3).Select(worker => Task.Run(() =>
            {
                var slot = new JsonFileProgressionPersistence(path);
                var data = seed.Copy();
                try
                {
                    for (var turn = 0; turn < 25; turn++)
                    {
                        data.Coins = worker * 100 + turn;
                        data.Gems = data.Coins;
                        slot.Save(data);
                        var read = slot.Load();
                        if (read.Coins != read.Gems || read.ProfileId != seed.ProfileId)
                            throw new InvalidDataException("A mixed checkpoint was observed.");
                    }
                }
                catch (Exception exception) { lock (gate) errors.Add(exception); }
            })).ToArray();
            Task.WaitAll(tasks);
            Assert.That(errors, Is.Empty);
            Assert.That(disk.Load().ClaimedRewardIds, Is.Empty);
            Assert.That(Directory.GetFiles(root, "*.tmp"), Is.Empty);
        }

        private static void RequireWindows()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) Assert.Ignore("Windows share-mode fixture.");
        }

        private static string Legacy(ProgressionSaveData data, bool withReputation)
        {
            var json = JObject.Parse(JsonUtility.ToJson(data, true));
            json["Version"] = 1;
            json.Remove("Materials");
            json.Remove("Gems");
            if (!withReputation) json.Remove("Reputation");
            return json.ToString();
        }
    }
}
