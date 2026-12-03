using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class CloudSaveValidationTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public void RestartOnlyAcknowledgesPendingRestoreWhenItsBytesWereInstalled(bool installed)
        {
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            const int slot = 2;
            var root = Path.Combine(Path.GetTempPath(), "resort-cloud-restore-" + Guid.NewGuid().ToString("N"));
            var owner = new GameObject("Interrupted cloud restore test");
            try
            {
                using var scope = ResortSaveLocation.Redirect(root);
                var disk = SaveSlotStorage.CreatePersistence(root, slot);
                using (new ResortProgressionRuntime(EconomyTestFixtures.Config(), disk)) { }
                var file = SaveSlotStorage.GetSlotPath(root, slot);
                var oldHash = FirebaseTrackingService.CloudPayloadChecksum(File.ReadAllText(file));
                var restoredSave = disk.Load();
                restoredSave.Coins++;
                var newHash = FirebaseTrackingService.CloudPayloadChecksum(JsonUtility.ToJson(restoredSave, true));

                var serviceType = typeof(FirebaseTrackingService);
                var stateType = serviceType.GetNestedType("State", BindingFlags.NonPublic);
                var state = Activator.CreateInstance(stateType, true);
                var previousRevision = Guid.NewGuid().ToString("N");
                var restoredRevision = Guid.NewGuid().ToString("N");
                ((string[])stateType.GetField("CloudHashes").GetValue(state))[slot - 1] = oldHash;
                ((string[])stateType.GetField("CloudRevisions").GetValue(state))[slot - 1] = previousRevision;
                ((string[])stateType.GetField("CloudAcknowledged").GetValue(state))[slot - 1] = previousRevision;
                ((bool[])stateType.GetField("CloudSeen").GetValue(state))[slot - 1] = true;
                stateType.GetField("RestoreSlot").SetValue(state, slot);
                stateType.GetField("RestoreHash").SetValue(state, newHash);
                stateType.GetField("RestoreRevision").SetValue(state, restoredRevision);
                var outbox = Path.Combine(root, "firebase-tracking-outbox-v1.json");
                File.WriteAllText(outbox, JsonUtility.ToJson(state));
                if (installed) disk.Save(restoredSave);

                var service = owner.AddComponent<FirebaseTrackingService>();
                serviceType.GetMethod("Start", privateInstance).Invoke(service, null);

                var recovered = JsonUtility.FromJson(File.ReadAllText(outbox), stateType);
                Assert.That(stateType.GetField("RestoreSlot").GetValue(recovered), Is.EqualTo(0));
                Assert.That(((string[])stateType.GetField("CloudHashes").GetValue(recovered))[slot - 1],
                    Is.EqualTo(installed ? newHash : oldHash));
                var expectedRevision = installed ? restoredRevision : previousRevision;
                Assert.That(((string[])stateType.GetField("CloudRevisions").GetValue(recovered))[slot - 1], Is.EqualTo(expectedRevision));
                Assert.That(((string[])stateType.GetField("CloudAcknowledged").GetValue(recovered))[slot - 1], Is.EqualTo(expectedRevision));
                Assert.That(FirebaseTrackingService.CloudPayloadChecksum(File.ReadAllText(file)), Is.EqualTo(installed ? newHash : oldHash));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void ConflictedSlotDoesNotBlockOtherSlotsOrItsOwnEarlierOrder()
        {
            var blocked = new System.Collections.Generic.HashSet<int>();
            Assert.That(FirebaseTrackingService.ShouldProcessTrackingSlot(blocked, 1, true), Is.False);
            Assert.That(FirebaseTrackingService.ShouldProcessTrackingSlot(blocked, 1, false), Is.False);
            Assert.That(FirebaseTrackingService.ShouldProcessTrackingSlot(blocked, 2, false), Is.True);
            Assert.That(FirebaseTrackingService.ShouldProcessTrackingSlot(blocked, 3, false), Is.True);
        }
        [Test]
        public void RevisionComparisonPreservesDivergenceAndAllowsIdempotentRetry()
        {
            Assert.That(FirebaseTrackingService.CanApplyCloudRevision(false, null, null, "a"), Is.True);
            Assert.That(FirebaseTrackingService.CanApplyCloudRevision(true, "a", "a", "b"), Is.True);
            Assert.That(FirebaseTrackingService.CanApplyCloudRevision(true, "b", "a", "b"), Is.True);
            Assert.That(FirebaseTrackingService.CanApplyCloudRevision(true, "other", "a", "b"), Is.False);
            Assert.That(FirebaseTrackingService.CanApplyCloudRevision(true, null, null, "b"), Is.False);
        }

        [Test]
        public void RestoreRejectsUnsavedLocalBytesUnacknowledgedRevisionsAndDivergentCloud()
        {
            Assert.That(FirebaseTrackingService.IsExistingRestoreLineageSafe("profile", "profile", "hash", "hash", "a", "a", "b", "a"), Is.True);
            Assert.That(FirebaseTrackingService.IsExistingRestoreLineageSafe("profile", "profile", "changed", "hash", "a", "a", "b", "a"), Is.False);
            Assert.That(FirebaseTrackingService.IsExistingRestoreLineageSafe("profile", "profile", "hash", "hash", "a", "local-pending", "b", "a"), Is.False);
            Assert.That(FirebaseTrackingService.IsExistingRestoreLineageSafe("profile", "profile", "hash", "hash", "a", "a", "b", "other"), Is.False);
            Assert.That(FirebaseTrackingService.IsExistingRestoreLineageSafe("profile", "other", "hash", "hash", "a", "a", "b", "a"), Is.False);
            Assert.That(FirebaseTrackingService.IsExistingRestoreLineageSafe("profile", "profile", "hash", "hash", "", "", "b", ""), Is.False);
        }

        [Test]
        public void CloudPayloadRoundTripsActiveWaveAndRejectsBadChecksumAndProfile()
        {
            var disk = new TestProgressionPersistence();
            var config = EconomyTestFixtures.Config(500);
            using (var game = new ResortProgressionRuntime(config, disk))
            {
                Assert.That(game.TryUpgradeBuilding(BuildingId.Reception), Is.True);
                Assert.That(game.TryStartWave(), Is.True);
                game.Waves.Advance(32);
                Assert.That(game.TrySaveProgress(), Is.True, game.LastCommandError);
            }
            var json = JsonUtility.ToJson(disk.Data, true);
            var hash = FirebaseTrackingService.CloudPayloadChecksum(json);
            var restored = FirebaseTrackingService.ValidateCloudPayload(json, hash, disk.Data.ProfileId, config);
            Assert.That(restored.Coins, Is.EqualTo(disk.Data.Coins));
            Assert.That(restored.Buildings[0].Level, Is.EqualTo(2));
            Assert.That(restored.Workers.Length, Is.EqualTo(disk.Data.Workers.Length));
            Assert.That(restored.ActiveWave.ClockTime, Is.EqualTo(disk.Data.ActiveWave.ClockTime));
            Assert.Throws<InvalidDataException>(() => FirebaseTrackingService.ValidateCloudPayload(json, "bad", disk.Data.ProfileId, config));
            Assert.Throws<InvalidDataException>(() => FirebaseTrackingService.ValidateCloudPayload(json, hash, "wrong-profile", config));
        }

        [Test]
        public void ClaimedRewardLedgerSurvivesValidationAndCannotBeClaimedTwice()
        {
            var disk = new TestProgressionPersistence();
            var config = EconomyTestFixtures.Config();
            using (var game = new ResortProgressionRuntime(config, disk))
            {
                EconomyTestFixtures.Complete(game);
                Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId), Is.True);
            }
            var json = JsonUtility.ToJson(disk.Data, true);
            var checksum = FirebaseTrackingService.CloudPayloadChecksum(json);
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var restored = FirebaseTrackingService.ValidateCloudPayload(json, checksum, disk.Data.ProfileId, config);
                var target = new TestProgressionPersistence { Data = restored };
                using (var game = new ResortProgressionRuntime(config, target))
                {
                    var coins = game.Resources.Coins;
                    Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId), Is.False);
                    Assert.That(game.Resources.Coins, Is.EqualTo(coins));
                }
            }
        }

        [Test]
        public void RepeatedCloudPayloadLoadsDoNotRepeatBuildingPurchase()
        {
            var disk = new TestProgressionPersistence();
            var config = EconomyTestFixtures.Config(10000);
            using (var game = new ResortProgressionRuntime(config, disk))
            {
                EconomyTestFixtures.FinishWaves(game, 3);
                Assert.That(game.TryPurchaseBuilding(BuildingId.Pool), Is.True);
            }
            var json = JsonUtility.ToJson(disk.Data, true);
            var hash = FirebaseTrackingService.CloudPayloadChecksum(json);
            var coins = disk.Data.Coins;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var restored = FirebaseTrackingService.ValidateCloudPayload(json, hash, disk.Data.ProfileId, config);
                var target = new TestProgressionPersistence { Data = restored };
                using (var game = new ResortProgressionRuntime(config, target))
                {
                    Assert.That(game.Buildings.States[3].IsOwned, Is.True);
                    Assert.That(game.Workers.WorkerCount, Is.EqualTo(3));
                    Assert.That(game.Resources.Coins, Is.EqualTo(coins));
                    Assert.That(game.TryPurchaseBuilding(BuildingId.Pool), Is.False);
                    Assert.That(game.Resources.Coins, Is.EqualTo(coins));
                    Assert.That(game.Workers.WorkerCount, Is.EqualTo(3));
                }
            }
        }

        [Test]
        public void MissingFieldsAndOversizedPayloadAreRejected()
        {
            var disk = new TestProgressionPersistence();
            var config = EconomyTestFixtures.Config(500);
            using (new ResortProgressionRuntime(config, disk)) { }
            var json = JsonUtility.ToJson(disk.Data, true);
            var incomplete = System.Text.RegularExpressions.Regex.Replace(json, "\\\"Coins\\\"\\s*:\\s*[0-9]+\\s*,", "");
            Assert.That(incomplete, Is.Not.EqualTo(json));
            Assert.Throws<InvalidDataException>(() => FirebaseTrackingService.ValidateCloudPayload(incomplete,
                FirebaseTrackingService.CloudPayloadChecksum(incomplete), disk.Data.ProfileId, config));
            var oversized = new string('x', 901 * 1024);
            Assert.Throws<InvalidDataException>(() => FirebaseTrackingService.ValidateCloudPayload(oversized,
                FirebaseTrackingService.CloudPayloadChecksum(oversized), disk.Data.ProfileId, config));
        }
        [Test]
        public void CloudOutboxPersistsPendingConflictAcrossRestart()
        {
            var serviceType = typeof(FirebaseTrackingService);
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var stateType = serviceType.GetNestedType("State", System.Reflection.BindingFlags.NonPublic);
            var itemType = serviceType.GetNestedType("CloudItem", System.Reflection.BindingFlags.NonPublic);
            var state = Activator.CreateInstance(stateType, true);
            var item = Activator.CreateInstance(itemType, true);
            stateType.GetField("Owner").SetValue(state, "test-owner");
            itemType.GetField("Slot").SetValue(item, 2);
            itemType.GetField("Revision").SetValue(item, "local-revision");
            itemType.GetField("Parent").SetValue(item, "parent-revision");
            itemType.GetField("Payload").SetValue(item, "pending-payload");
            itemType.GetField("Conflicted").SetValue(item, true);
            itemType.GetField("ConflictingRevision").SetValue(item, "server-revision");
            ((System.Collections.IList)stateType.GetField("CloudPending").GetValue(state)).Add(item);
            var target = Path.Combine(Path.GetTempPath(), "resort-cloud-outbox-test-" + Guid.NewGuid().ToString("N") + ".json");
            var go = new GameObject("CloudOutboxTest");
            try
            {
                var service = go.AddComponent<FirebaseTrackingService>();
                serviceType.GetField("state", flags).SetValue(service, state);
                serviceType.GetField("path", flags).SetValue(service, target);
                Assert.That(service.TryGetCloudConflict(1, out _, out _), Is.False);
                Assert.That(service.TryGetCloudConflict(2, out var local, out var remote), Is.True);
                Assert.That(local, Is.EqualTo("local-revision"));
                Assert.That(remote, Is.EqualTo("server-revision"));
                serviceType.GetMethod("Persist", flags).Invoke(service, null);
                var reloaded = JsonUtility.FromJson(File.ReadAllText(target), stateType);
                serviceType.GetField("state", flags).SetValue(service, reloaded);
                Assert.That(service.TryGetCloudConflict(2, out local, out remote), Is.True);
                Assert.That(local, Is.EqualTo("local-revision"));
                Assert.That(remote, Is.EqualTo("server-revision"));
                var pending = (System.Collections.IList)stateType.GetField("CloudPending").GetValue(reloaded);
                Assert.That(pending.Count, Is.EqualTo(1));
                Assert.That(itemType.GetField("Slot").GetValue(pending[0]), Is.EqualTo(2));
                Assert.That(itemType.GetField("Revision").GetValue(pending[0]), Is.EqualTo("local-revision"));
                Assert.That(itemType.GetField("Payload").GetValue(pending[0]), Is.EqualTo("pending-payload"));
                Assert.That(itemType.GetField("Conflicted").GetValue(pending[0]), Is.EqualTo(true));
                Assert.That(itemType.GetField("ConflictingRevision").GetValue(pending[0]), Is.EqualTo("server-revision"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                if (File.Exists(target)) File.Delete(target);
                if (File.Exists(target + ".tmp")) File.Delete(target + ".tmp");
            }
        }
        [Test]
        public void LegacyVersionOneSaveWithoutActiveWaveOrTutorialUsesCanonicalDefaults()
        {
            var disk = new TestProgressionPersistence();
            var config = EconomyTestFixtures.Config(500);
            using (new ResortProgressionRuntime(config, disk)) { }
            var json = JsonUtility.ToJson(disk.Data, true);
            var legacy = System.Text.RegularExpressions.Regex.Replace(json, @",\s*""Tutorial""\s*:\s*\d+", "");
            Assert.That(legacy, Is.Not.EqualTo(json));
            var earlier = System.Text.RegularExpressions.Regex.Replace(legacy, @",\s*""ActiveWave""\s*:\s*\{[^{}]*\}", "");
            Assert.That(earlier, Is.Not.EqualTo(legacy));
            legacy = earlier;
            var restored = FirebaseTrackingService.ValidateCloudPayload(legacy,
                FirebaseTrackingService.CloudPayloadChecksum(legacy), disk.Data.ProfileId, config);
            Assert.That(restored.Coins, Is.EqualTo(disk.Data.Coins));
            Assert.That(restored.Tutorial, Is.EqualTo(default(TutorialMilestone)));
        }
        [Test]
        public void InvalidActiveWaveIsRejectedBeforeLocalReplacement()
        {
            var disk = new TestProgressionPersistence();
            var config = EconomyTestFixtures.Config();
            using (var game = new ResortProgressionRuntime(config, disk))
            {
                Assert.That(game.TryStartWave(), Is.True);
                game.Waves.Advance(20);
                Assert.That(game.TrySaveProgress(), Is.True);
            }
            disk.Data.ActiveWave.NextUnitId = 0;
            var json = JsonUtility.ToJson(disk.Data, true);
            Assert.Catch(() => FirebaseTrackingService.ValidateCloudPayload(json, FirebaseTrackingService.CloudPayloadChecksum(json), disk.Data.ProfileId, config));
        }
    }
}
