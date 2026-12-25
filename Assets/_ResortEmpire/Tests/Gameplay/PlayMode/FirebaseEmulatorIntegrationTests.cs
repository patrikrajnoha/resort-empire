#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using Firebase;
using Firebase.Auth;
using Firebase.Firestore;
using NUnit.Framework;
using ResortEmpire.Gameplay;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;
using UnityEngine.TestTools;

namespace ResortEmpire.Gameplay.Tests
{
    /// <summary>Opt-in only: named demo apps and fixed loopback emulators; never uses the production default app.</summary>
    public sealed class FirebaseEmulatorIntegrationTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type ServiceType = typeof(FirebaseTrackingService);
        private static readonly Type StateType = ServiceType.GetNestedType("State", BindingFlags.NonPublic);
        private static readonly Type ItemType = ServiceType.GetNestedType("CloudItem", BindingFlags.NonPublic);

        [UnityTest]
        public IEnumerator GameplayCommandsSynchronizeAndRestoredRewardsStayClaimed()
        {
            RequireEmulator();
            var task = RunGameplayCommands();
            var deadline = Time.realtimeSinceStartup + 150f;
            while (!task.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(task.IsCompleted, Is.True, "Gameplay synchronization timed out.");
            task.GetAwaiter().GetResult();
        }

        private static async Task RunGameplayCommands()
        {
            var id = Guid.NewGuid().ToString("N");
            var options = new AppOptions { AppId = "1:123456789:android:0123456789abcdef", ApiKey = "demo-test-key", ProjectId = "demo-scrum77" };
            using (var app = FirebaseApp.Create(options, "scrum77-gameplay-" + id))
            {
                var auth = FirebaseAuth.GetAuth(app);
                auth.UseEmulator("127.0.0.1", 9199);
                var user = (await WithTimeout(auth.SignInAnonymouslyAsync())).User;
                var db = FirebaseFirestore.GetInstance(app);
                db.Settings.Host = "127.0.0.1:8181";
                db.Settings.SslEnabled = false;
                var root = Path.Combine(Application.temporaryCachePath, "scrum77-gameplay-" + id);
                var tracker = CreateClient(root, user.UserId, out var trackerObject);
                ServiceType.GetField("testFirestore", PrivateInstance).SetValue(tracker, db);
                var gameObject = new GameObject("SCRUM-77 gameplay trigger test");
                try
                {
                    using (ResortSaveLocation.Redirect(root))
                    {
                        var game = gameObject.AddComponent<ResortGameplayBootstrap>();
                        var config = Config();
                        config.InitialEnergy = 10;
                        var disk = SaveSlotStorage.CreatePersistence(root, 1);
                        Assert.That(game.TryConfigureProgression(config, disk), Is.True);
                        game.enabled = false;
                        var slot = db.Collection("players").Document(user.UserId).Collection("saves").Document("slot-1");
                        string previous = null;
                        async Task<ProgressionSaveData> VerifyCheckpoint()
                        {
                            var hash = FirebaseTrackingService.CloudPayloadChecksum(File.ReadAllText(SaveSlotStorage.GetSlotPath(root, 1)));
                            for (var attempt = 0; attempt < 30; attempt++)
                            {
                                ServiceType.GetField("nextScan", PrivateInstance).SetValue(tracker, 0f);
                                ServiceType.GetField("nextSend", PrivateInstance).SetValue(tracker, 0f);
                                ServiceType.GetMethod("Update", PrivateInstance).Invoke(tracker, null);
                                await Task.Delay(150);
                                var remote = await WithTimeout(slot.GetSnapshotAsync(Source.Server));
                                if (!remote.Exists || remote.GetValue<string>("checksum") != hash
                                    || (bool)ServiceType.GetField("sending", PrivateInstance).GetValue(tracker)) continue;
                                var revision = remote.GetValue<string>("revision");
                                Assert.That(revision, Is.Not.EqualTo(previous));
                                previous = revision;
                                return FirebaseTrackingService.ValidateCloudPayload(remote.GetValue<string>("payload"), hash, disk.Load().ProfileId, config);
                            }
                            throw new AssertionException("Committed gameplay checkpoint did not reach Firestore.");
                        }

                        await VerifyCheckpoint();
                        Assert.That(game.TryReassignWorker(BuildingId.Restaurant, BuildingId.BeachBar).Succeeded, Is.True);
                        Assert.That((await VerifyCheckpoint()).Workers, Has.Some.Matches<WorkerSaveData>(w => w.BuildingId == BuildingId.BeachBar));
                        for (var wave = 1; wave <= 3; wave++)
                        {
                            Assert.That(game.TryStartWave().Succeeded, Is.True);
                            game.AdvanceSimulation(20);
                            if (wave == 1)
                            {
                                Assert.That(game.TryUseEnergyBoost(BuildingId.Reception).Succeeded, Is.True);
                                Assert.That((await VerifyCheckpoint()).Energy, Is.EqualTo(7));
                            }
                            game.AdvanceSimulation(10000);
                            Assert.That((await VerifyCheckpoint()).Result.WaveId, Is.EqualTo(wave));
                            var rewardId = game.CurrentWaveResult.RewardId;
                            Assert.That(game.TryClaimWaveReward(rewardId).Succeeded, Is.True);
                            var reward = await VerifyCheckpoint();
                            Assert.That(reward.ClaimedRewardIds, Does.Contain(rewardId));
                            Assert.That(reward.Coins, Is.EqualTo(game.Resources.Coins));
                            if (wave == 3)
                            {
                                await WithTimeout(tracker.RestoreCloudSaveAsync(1, true));
                                Assert.That(tracker.LastCloudError, Is.Null);
                                Assert.That(game.CurrentWaveResult.RewardId, Is.EqualTo(rewardId));
                                Assert.That(game.CurrentWaveResult.Claimed, Is.True);
                                Assert.That(game.TryClaimWaveReward(rewardId).Succeeded, Is.False);
                                Assert.That(game.Resources.Coins, Is.EqualTo(reward.Coins));
                                Assert.That(game.Resources.Energy, Is.EqualTo(reward.Energy));
                                Assert.That(game.Resources.ResortValue, Is.EqualTo(reward.ResortValue));
                            }
                            Assert.That(game.TryContinueAfterResults().Succeeded, Is.True);
                        }
                        Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.True);
                        Assert.That((await VerifyCheckpoint()).Buildings[3].Level, Is.EqualTo(1));
                        Assert.That(game.TryUpgradeBuilding(BuildingId.Reception).Succeeded, Is.True);
                        var final = await VerifyCheckpoint();
                        Assert.That(final.Buildings[0].Level, Is.EqualTo(2));
                        for (var attempt = 0; attempt < 2; attempt++)
                        {
                            await WithTimeout(tracker.RestoreCloudSaveAsync(1, true));
                            Assert.That(tracker.LastCloudError, Is.Null);
                            Assert.That(game.TryClaimWaveReward(final.ClaimedRewardIds[0]).Succeeded, Is.False);
                            Assert.That(game.TryPurchaseBuilding(BuildingId.Pool).Succeeded, Is.False);
                            Assert.That(game.Resources.Coins, Is.EqualTo(final.Coins));
                            Assert.That(game.Resources.Energy, Is.EqualTo(final.Energy));
                            Assert.That(game.Resources.ResortValue, Is.EqualTo(final.ResortValue));
                            Assert.That(disk.Load().ClaimedRewardIds, Is.EqualTo(final.ClaimedRewardIds));
                            Assert.That(disk.Load().Workers.Length, Is.EqualTo(final.Workers.Length));
                            Assert.That(ScanSlot(tracker, root, 1), Is.EqualTo(previous));
                        }

                        UnityEngine.Object.DestroyImmediate(game);
                        var remoteCopy = (await WithTimeout(slot.GetSnapshotAsync(Source.Server))).ToDictionary();
                        remoteCopy["slotId"] = "slot-2";
                        await WithTimeout(slot.Parent.Document("slot-2").SetAsync(remoteCopy));
                        var restoreMenu = ServiceType.GetMethod("RestoreCloudSaveFromMenuAsync", PrivateInstance);
                        Assert.That(restoreMenu, Is.Not.Null);
                        var contextChecks = 0;
                        var cancelled = (Task<bool>)restoreMenu.Invoke(tracker, new object[] { 2, config, (Func<bool>)(() => ++contextChecks == 1) });
                        Assert.That(await WithTimeout(cancelled), Is.False);
                        Assert.That(SaveSlotStorage.CreatePersistence(root, 2).Load(), Is.Null);
                        var restored = (Task<bool>)restoreMenu.Invoke(tracker, new object[] { 2, config, (Func<bool>)(() => true) });
                        Assert.That(await WithTimeout(restored), Is.True, tracker.LastCloudError);
                        Assert.That(SaveSlotStorage.CreatePersistence(root, 2).Load().ClaimedRewardIds, Is.EqualTo(final.ClaimedRewardIds));
                        Assert.That(SaveSlotStorage.GetActiveSlot(root), Is.EqualTo(1));
                        await VerifyConflictRecovery(tracker, db, slot.Parent, root, config);

                        SaveSlotStorage.SetActiveSlot(root, 2);
                        Assert.That(SaveSlotStorage.TryDeleteInactiveSlot(root, 1), Is.True);
                        var progress = db.Collection("players").Document(user.UserId).Collection("progress").Document("slot-1");
                        DocumentSnapshot deletedProgress = null;
                        for (var attempt = 0; attempt < 30; attempt++)
                        {
                            ServiceType.GetField("nextScan", PrivateInstance).SetValue(tracker, 0f);
                            ServiceType.GetField("nextSend", PrivateInstance).SetValue(tracker, 0f);
                            ServiceType.GetMethod("Update", PrivateInstance).Invoke(tracker, null);
                            await Task.Delay(150);
                            var remoteProgress = await WithTimeout(progress.GetSnapshotAsync(Source.Server));
                            if (!remoteProgress.Exists || !remoteProgress.TryGetValue("deleted", out bool deleted) || !deleted) continue;
                            deletedProgress = remoteProgress;
                            break;
                        }
                        Assert.That(deletedProgress, Is.Not.Null, "Deleted local slots must clear stale cloud progression.");
                        Assert.That(deletedProgress.TryGetValue("coins", out long _), Is.False);
                        var deletedSave = await WithTimeout(slot.GetSnapshotAsync(Source.Server));
                        Assert.That(deletedSave.GetValue<bool>("deleted"), Is.True);
                        Assert.That(deletedSave.TryGetValue("payload", out string _), Is.False);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(gameObject);
                    UnityEngine.Object.DestroyImmediate(trackerObject);
                }
            }
        }

        private static async Task VerifyConflictRecovery(FirebaseTrackingService tracker, FirebaseFirestore db,
            CollectionReference cloudSlots, string root, ProgressionConfig config)
        {
            var slot = cloudSlots.Document("slot-2");
            var remote = await WithTimeout(slot.GetSnapshotAsync(Source.Server));
            var original = File.ReadAllText(SaveSlotStorage.GetSlotPath(root, 2));
            var record = remote.ToDictionary();
            var common = remote.GetValue<string>("revision");
            var local = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 2)).Load();
            var expectedRewards = local.ClaimedRewardIds.ToArray();
            local.Coins += 10;
            var payload = JsonUtility.ToJson(local, true);
            record["payload"] = payload;
            record["checksum"] = FirebaseTrackingService.CloudPayloadChecksum(payload);
            record["parentRevision"] = common;
            record["revision"] = Guid.NewGuid().ToString("N");
            await WithTimeout(slot.SetAsync(record));

            var stale = await WithTimeout(tracker.PrepareCloudRecoveryAsync(2, config, () => true));
            Assert.That(stale, Is.Not.Null, tracker.LastCloudError);
            Assert.That(stale.IsIdentical, Is.False);
            record["revision"] = Guid.NewGuid().ToString("N");
            await WithTimeout(slot.SetAsync(record));
            Assert.That(await WithTimeout(tracker.ApplyPreparedCloudRecoveryAsync(stale, config, () => true)), Is.False);
            Assert.That(File.ReadAllText(SaveSlotStorage.GetSlotPath(root, 2)), Is.EqualTo(original));

            var current = await WithTimeout(tracker.PrepareCloudRecoveryAsync(2, config, () => true));
            Assert.That(current, Is.Not.Null, tracker.LastCloudError);
            Assert.That(await WithTimeout(tracker.ApplyPreparedCloudRecoveryAsync(current, config, () => true)),
                Is.True, tracker.LastCloudError);
            var installed = new JsonFileProgressionPersistence(SaveSlotStorage.GetSlotPath(root, 2)).Load();
            Assert.That(installed.Coins, Is.EqualTo(local.Coins));
            Assert.That(installed.ClaimedRewardIds, Is.EqualTo(expectedRewards));

            var illegal = cloudSlots.Document("slot-4").SetAsync(record);
            await Task.WhenAny(illegal, Task.Delay(15000));
            Assert.That(illegal.IsFaulted, Is.True, "An authenticated client must not write an unrelated slot path.");
            var unrelated = db.Collection("players").Document("another-emulator-player")
                .Collection("saves").Document("slot-1").GetSnapshotAsync(Source.Server);
            await Task.WhenAny(unrelated, Task.Delay(15000));
            Assert.That(unrelated.IsFaulted, Is.True, "The authenticated client must not read another player's slot.");

            record["parentRevision"] = record["revision"];
            record["revision"] = Guid.NewGuid().ToString("N");
            record["deleted"] = true;
            record["checksum"] = "deleted";
            record.Remove("payload");
            await WithTimeout(slot.SetAsync(record));
            var tombstone = await WithTimeout(tracker.PrepareCloudRecoveryAsync(2, config, () => true));
            Assert.That(tombstone, Is.Not.Null, tracker.LastCloudError);
            Assert.That(tombstone.NeedsPublication, Is.True);
            Assert.That(await WithTimeout(tracker.ApplyPreparedCloudRecoveryAsync(tombstone, config, () => true)),
                Is.True, tracker.LastCloudError);
            await WithTimeout(Send(tracker, db, tombstone.Head.Owner));
            var published = await WithTimeout(slot.GetSnapshotAsync(Source.Server));
            Assert.That(published.GetValue<string>("parentRevision"), Is.EqualTo(tombstone.Head.Revision));
            Assert.That(published.GetValue<bool>("deleted"), Is.False);
            Assert.That(published.GetValue<string>("checksum"), Is.EqualTo(
                FirebaseTrackingService.CloudPayloadChecksum(File.ReadAllText(SaveSlotStorage.GetSlotPath(root, 2)))));
        }

        private static void RequireEmulator()
        {
            if (Environment.GetEnvironmentVariable("RESORT_FIREBASE_EMULATOR_TESTS") != "1")
                Assert.Ignore("Set RESORT_FIREBASE_EMULATOR_TESTS=1 in an isolated editor with local Auth and Firestore emulators.");
            Assert.That(Application.productName, Is.EqualTo("ResortEmpireSCRUM77IsolatedTests"), "Emulator tests require the isolated test product.");
        }

        [UnityTest]
        public IEnumerator TwoSdkClientsPreserveConflictsAndRetryAfterNetworkRecovery()
        {
            RequireEmulator();
            var task = RunScenario();
            var deadline = Time.realtimeSinceStartup + 120f;
            while (!task.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(task.IsCompleted, Is.True, "Emulator test timed out.");
            task.GetAwaiter().GetResult();
        }

        private static async Task RunScenario()
        {
            var id = Guid.NewGuid().ToString("N");
            var options = new AppOptions { AppId = "1:123456789:android:0123456789abcdef", ApiKey = "demo-test-key", ProjectId = "demo-scrum77" };
            var appA = FirebaseApp.Create(options, "scrum77-a-" + id);
            var appB = FirebaseApp.Create(options, "scrum77-b-" + id);
            var proxyA = new EmulatorProxy();
            var proxyB = new EmulatorProxy();
            GameObject objectA = null, objectB = null;
            try
            {
                var authA = FirebaseAuth.GetAuth(appA);
                var authB = FirebaseAuth.GetAuth(appB);
                authA.UseEmulator("127.0.0.1", 9199);
                authB.UseEmulator("127.0.0.1", 9199);
                var email = "scrum77-" + id + "@example.invalid";
                const string password = "emulator-only-password";
                var first = await authA.CreateUserWithEmailAndPasswordAsync(email, password);
                var second = await authB.SignInWithEmailAndPasswordAsync(email, password);
                var uid = first.User.UserId;
                Assert.That(second.User.UserId, Is.EqualTo(uid));
                var dbA = FirebaseFirestore.GetInstance(appA);
                var dbB = FirebaseFirestore.GetInstance(appB);
                dbA.Settings.Host = "127.0.0.1:" + proxyA.Port; dbA.Settings.SslEnabled = false;
                dbB.Settings.Host = "127.0.0.1:" + proxyB.Port; dbB.Settings.SslEnabled = false;
                var root = Path.Combine(Application.temporaryCachePath, "scrum77-sdk-" + id);
                var clientA = CreateClient(Path.Combine(root, "a"), uid, out objectA);
                var clientB = CreateClient(Path.Combine(root, "b"), uid, out objectB);
                ServiceType.GetField("testFirestore", PrivateInstance).SetValue(clientA, dbA);
                ServiceType.GetField("testFirestore", PrivateInstance).SetValue(clientB, dbB);
                var payloadA = CreatePayload(Path.Combine(root, "a"), BuildingId.Reception, id);
                var payloadB = CreatePayload(Path.Combine(root, "b"), BuildingId.Restaurant, id);
                var a = Enqueue(clientA, 1, null, payloadA);
                var b = Enqueue(clientB, 1, null, payloadB);
                await WithTimeout(Task.WhenAll(Send(clientA, dbA, uid), Send(clientB, dbB, uid)));
                var conflictA = clientA.TryGetCloudConflict(1, out _, out _);
                var conflictB = clientB.TryGetCloudConflict(1, out _, out _);
                Assert.That(conflictA ^ conflictB, Is.True, "Exactly one concurrent client must retain its conflict.");
                var losing = conflictA ? clientA : clientB;
                var winningRevision = conflictA ? b : a;
                var losingRevision = conflictA ? a : b;
                Assert.That(losing.TryGetCloudConflict(1, out var local, out var remote), Is.True);
                Assert.That(local, Is.EqualTo(losingRevision));
                Assert.That(remote, Is.EqualTo(winningRevision));
                var server1 = await WithTimeout(dbA.Collection("players").Document(uid).Collection("saves").Document("slot-1").GetSnapshotAsync(Source.Server));
                Assert.That(server1.GetValue<string>("revision"), Is.EqualTo(winningRevision));
                var outboxJson = File.ReadAllText((string)ServiceType.GetField("path", PrivateInstance).GetValue(losing));
                Assert.That(outboxJson, Does.Contain(losingRevision));
                var stateAfterRestart = JsonUtility.FromJson(outboxJson, StateType);
                var retained = ((IList)StateType.GetField("CloudPending").GetValue(stateAfterRestart))
                    .Cast<object>().Single(item => (string)ItemType.GetField("Revision").GetValue(item) == losingRevision);
                var retainedRemote = (CloudCheckpoint)ItemType.GetField("RetainedRemote").GetValue(retained);
                Assert.That(retainedRemote.Revision, Is.EqualTo(winningRevision));
                Assert.That(retainedRemote.Payload, Is.EqualTo(server1.GetValue<string>("payload")));
                Assert.That(ItemType.GetField("Payload").GetValue(retained), Is.EqualTo(conflictA ? payloadA : payloadB));
                var losingRoot = Path.GetDirectoryName((string)ServiceType.GetField("path", PrivateInstance).GetValue(losing));
                using (ResortSaveLocation.Redirect(losingRoot))
                {
                    SaveSlotStorage.SetActiveSlot(losingRoot, 1);
                    var bootstrapObject = new GameObject("isolated-restore-guard");
                    try
                    {
                        var bootstrap = bootstrapObject.AddComponent<ResortGameplayBootstrap>();
                        Assert.That(bootstrap.TryConfigureProgression(Config(), SaveSlotStorage.CreatePersistence(losingRoot, 1)), Is.True);
                        var localFile = SaveSlotStorage.GetSlotPath(losingRoot, 1);
                        var before = File.ReadAllText(localFile);
                        await WithTimeout(losing.RestoreCloudSaveAsync(1, true));
                        Assert.That(losing.LastCloudError, Does.Contain("Local changes are pending"));
                        Assert.That(File.ReadAllText(localFile), Is.EqualTo(before), "A conflicting local slot must remain unchanged.");
                    }
                    finally { UnityEngine.Object.DestroyImmediate(bootstrapObject); }
                }
                File.WriteAllText(SaveSlotStorage.GetSlotPath(losingRoot, 2), payloadA);
                File.WriteAllText(SaveSlotStorage.GetSlotPath(losingRoot, 3), payloadB);
                var slot2Revision = Enqueue(losing, 2, null, payloadA);
                var slot3Revision = Enqueue(losing, 3, null, payloadB);
                await WithTimeout(Send(losing, conflictA ? dbA : dbB, uid));
                MarkScanned(losing, 2, slot2Revision, payloadA);
                MarkScanned(losing, 3, slot3Revision, payloadB);
                Assert.That(losing.TryGetCloudConflict(1, out _, out _), Is.True);
                foreach (var slot in new[] { 2, 3 })
                {
                    var snapshot = await WithTimeout(dbA.Collection("players").Document(uid).Collection("saves").Document("slot-" + slot).GetSnapshotAsync(Source.Server));
                    Assert.That(snapshot.Exists, Is.True, "Conflict in slot 1 must not block slot " + slot);
                }
                var losingDb = conflictA ? dbA : dbB;
                var losingProxy = conflictA ? proxyA : proxyB;
                losingProxy.SetOnline(false);
                var localPath = SaveSlotStorage.GetSlotPath(losingRoot, 3);
                using (var game = new ResortProgressionRuntime(Config(), new JsonFileProgressionPersistence(localPath)))
                {
                    for (var wave = 0; wave < 3; wave++)
                    {
                        Assert.That(game.TryStartWave(), Is.True, game.LastCommandError);
                        game.Waves.Advance(10000);
                        Assert.That(game.TryClaimWaveReward(game.CurrentWaveResult.RewardId), Is.True, game.LastCommandError);
                        Assert.That(game.TryContinueAfterResults(), Is.True, game.LastCommandError);
                    }
                    Assert.That(game.TryPurchaseBuilding(BuildingId.Pool), Is.True, game.LastCommandError);
                    var workerCount = game.Workers.WorkerCount;
                    var rewardCount = new JsonFileProgressionPersistence(localPath).Load().ClaimedRewardIds.Count;
                    Assert.That(game.TryStartWave(), Is.True, game.LastCommandError);
                    game.Waves.Advance(20);
                    Assert.That(game.State.CurrentState, Is.EqualTo(GamePhase.WAVE_ACTIVE));
                    var coins = game.Resources.Coins;
                    var energy = game.Resources.Energy;
                    var resortValue = game.Resources.ResortValue;
                    Assert.That(game.TrySaveProgress(), Is.True, game.LastCommandError);
                    var offlineRevision = ScanSlot(losing, losingRoot, 3);
                    Assert.That(IsPending(losing, offlineRevision), Is.True);
                    var offlineSend = Send(losing, losingDb, uid);
                    await Task.WhenAny(offlineSend, Task.Delay(3000));
                    Assert.That(IsPending(losing, offlineRevision), Is.True, "Offline transaction must remain pending.");
                    var unchanged = await WithTimeout((conflictA ? dbB : dbA).Collection("players").Document(uid).Collection("saves").Document("slot-3").GetSnapshotAsync(Source.Server));
                    Assert.That(unchanged.GetValue<string>("revision"), Is.EqualTo(slot3Revision));
                    var time = game.Clock.CurrentTime;
                    game.Waves.Advance(5);
                    Assert.That(game.Clock.CurrentTime, Is.GreaterThan(time));
                    Assert.That(game.Resources.Coins, Is.EqualTo(coins));
                    Assert.That(game.TrySaveProgress(), Is.True, game.LastCommandError);
                    var latestRevision = ScanSlot(losing, losingRoot, 3);
                    Assert.That(latestRevision, Is.Not.EqualTo(offlineRevision));
                    losingProxy.SetOnline(true);
                    await WithTimeout(offlineSend);
                    // Exercise the real 30-second Update/SendPending scheduler, not a direct retry.
                    ServiceType.GetField("nextScan", PrivateInstance).SetValue(losing, float.MaxValue);
                    ServiceType.GetField("nextSend", PrivateInstance).SetValue(losing, 0f);
                    var retryUntil = DateTime.UtcNow.AddSeconds(75);
                    while ((IsPending(losing, offlineRevision) || IsPending(losing, latestRevision)) && DateTime.UtcNow < retryUntil)
                    {
                        ServiceType.GetMethod("Update", PrivateInstance).Invoke(losing, null);
                        await Task.Delay(1000);
                    }
                    Assert.That(IsPending(losing, offlineRevision), Is.False);
                    Assert.That(IsPending(losing, latestRevision), Is.False);
                    var server3 = await WithTimeout(dbA.Collection("players").Document(uid).Collection("saves").Document("slot-3").GetSnapshotAsync(Source.Server));
                    Assert.That(server3.GetValue<string>("revision"), Is.EqualTo(latestRevision));
                    await WithTimeout(Send(losing, losingDb, uid));
                    Assert.That(game.Resources.Coins, Is.EqualTo(coins));
                    Assert.That(game.Resources.Energy, Is.EqualTo(energy));
                    Assert.That(game.Resources.ResortValue, Is.EqualTo(resortValue));
                    Assert.That(game.Workers.WorkerCount, Is.EqualTo(workerCount));
                    Assert.That(new JsonFileProgressionPersistence(localPath).Load().ClaimedRewardIds.Count, Is.EqualTo(rewardCount));
                }
                Assert.That(losing.TryGetCloudConflict(1, out _, out _), Is.True);
            }
            finally
            {
                if (objectA != null) UnityEngine.Object.DestroyImmediate(objectA);
                if (objectB != null) UnityEngine.Object.DestroyImmediate(objectB);
                proxyA.Dispose(); proxyB.Dispose();
                appA.Dispose(); appB.Dispose();
            }
        }

        private static FirebaseTrackingService CreateClient(string root, string uid, out GameObject owner)
        {
            Directory.CreateDirectory(root);
            owner = new GameObject("isolated-emulator-client"); owner.SetActive(false);
            var identity = owner.AddComponent<FirebaseInitializationService>();
            typeof(FirebaseInitializationService).GetField("authenticatedUid", PrivateInstance).SetValue(identity, uid);
            var service = owner.AddComponent<FirebaseTrackingService>();
            var state = Activator.CreateInstance(StateType, true);
            StateType.GetField("Owner").SetValue(state, uid);
            StateType.GetField("DeviceId").SetValue(state, Guid.NewGuid().ToString("N"));
            ServiceType.GetField("identity", PrivateInstance).SetValue(service, identity);
            ServiceType.GetField("state", PrivateInstance).SetValue(service, state);
            ServiceType.GetField("path", PrivateInstance).SetValue(service, Path.Combine(root, "outbox.json"));
            return service;
        }

        private static string Enqueue(FirebaseTrackingService service, int slot, string parent, string payload)
        {
            var data = JsonUtility.FromJson<ProgressionSaveData>(payload);
            Assert.That(data, Is.Not.Null);
            Assert.That(FirebaseTrackingService.ValidateCloudPayload(payload, FirebaseTrackingService.CloudPayloadChecksum(payload), data.ProfileId, Config()), Is.Not.Null);
            var state = ServiceType.GetField("state", PrivateInstance).GetValue(service);
            var item = Activator.CreateInstance(ItemType, true);
            var revision = Guid.NewGuid().ToString("N");
            ItemType.GetField("Slot").SetValue(item, slot);
            ItemType.GetField("Revision").SetValue(item, revision);
            ItemType.GetField("Parent").SetValue(item, parent);
            ItemType.GetField("Payload").SetValue(item, payload);
            ItemType.GetField("Hash").SetValue(item, FirebaseTrackingService.CloudPayloadChecksum(payload));
            ItemType.GetField("ProfileId").SetValue(item, data.ProfileId);
            ((IList)StateType.GetField("CloudPending").GetValue(state)).Add(item);
            ServiceType.GetMethod("Persist", PrivateInstance).Invoke(service, null);
            return revision;
        }

        private static string CreatePayload(string root, BuildingId building, string profileId)
        {
            var path = SaveSlotStorage.GetSlotPath(root, 1);
            var persistence = new JsonFileProgressionPersistence(path);
            using (var game = new ResortProgressionRuntime(Config(), persistence))
                Assert.That(game.TryUpgradeBuilding(building), Is.True, game.LastCommandError);
            var data = persistence.Load();
            data.ProfileId = profileId;
            persistence.Save(data);
            return File.ReadAllText(path);
        }

        private static Task Send(FirebaseTrackingService service, FirebaseFirestore db, string uid) =>
            (Task)ServiceType.GetMethod("SendCloudPending", PrivateInstance).Invoke(service,
                new object[] { db, db.Collection("players").Document(uid), uid });
        private static bool IsPending(FirebaseTrackingService service, string revision)
        {
            var state = ServiceType.GetField("state", PrivateInstance).GetValue(service);
            foreach (var item in (IList)StateType.GetField("CloudPending").GetValue(state))
                if ((string)ItemType.GetField("Revision").GetValue(item) == revision) return true;
            return false;
        }
        private static void MarkScanned(FirebaseTrackingService service, int slot, string revision, string payload)
        {
            var state = ServiceType.GetField("state", PrivateInstance).GetValue(service);
            ((string[])StateType.GetField("CloudHashes").GetValue(state))[slot - 1] = FirebaseTrackingService.CloudPayloadChecksum(payload);
            ((string[])StateType.GetField("CloudRevisions").GetValue(state))[slot - 1] = revision;
            ((string[])StateType.GetField("CloudAcknowledged").GetValue(state))[slot - 1] = revision;
            ((bool[])StateType.GetField("CloudSeen").GetValue(state))[slot - 1] = true;
        }
        private static string ScanSlot(FirebaseTrackingService service, string root, int slot)
        {
            using (ResortSaveLocation.Redirect(root)) ServiceType.GetMethod("ScanCloudSlots", PrivateInstance).Invoke(service, null);
            var state = ServiceType.GetField("state", PrivateInstance).GetValue(service);
            return ((string[])StateType.GetField("CloudRevisions").GetValue(state))[slot - 1];
        }
        private static ProgressionConfig Config() => new ProgressionConfig
        {
            InitialCoins = 10000, Capacities = new[] { 3, 5, 7 }, UpgradeCosts = new[] { 200, 400 },
            PurchaseCosts = new[] { 0, 0, 0, 400, 700 }, UnlockWaves = new[] { 0, 0, 0, 3, 6 },
            ServiceDurations = new[] { 12d, 12d, 12d, 12d, 12d }, InitialWorkers = new[] { BuildingId.Reception, BuildingId.Restaurant },
            BaseDemand = new[] { 12, 15, 18, 18, 21, 24, 24, 27 }, IncomingDuration = 2, ArrivalDuration = 90,
            UtilizationStaffed = 1, UtilizationEmpty = 0.33, PatienceGrace = 10, PatienceLimit = 30, UnitFloor = 25,
            WaveFloor = 40, OceanViewWeight = 2, StarThresholds = new[] { 40d, 55d, 70d, 80d, 90d }, CoinsPerUnit = 5,
            CoinMultipliers = new[] { 0.6, 0.8, 1, 1.2, 1.5 }, EnergyRewards = new[] { 0, 0, 1, 2, 3 },
            ResortValueRewards = new[] { 1, 2, 3, 4, 5 }, RushStart = 45, RushDuration = 10, RushUnits = 6, DebutDemandFactor = 0.5
        };
        // A loopback-only transport switch: it can forward solely to this test's local Firestore emulator.
        private sealed class EmulatorProxy : IDisposable
        {
            private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly List<TcpClient> clients = new List<TcpClient>();
            private bool online = true, stopped;
            public int Port { get; }
            public EmulatorProxy()
            {
                listener.Start(); Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                _ = Accept();
            }
            public void SetOnline(bool value)
            {
                lock (clients)
                {
                    online = value;
                    if (!value) { foreach (var client in clients) client.Close(); clients.Clear(); }
                }
            }
            private async Task Accept()
            {
                while (!stopped)
                {
                    TcpClient incoming;
                    try { incoming = await listener.AcceptTcpClientAsync(); }
                    catch (ObjectDisposedException) { return; }
                    catch (SocketException) { if (stopped) return; continue; }
                    lock (clients) { if (!online) { incoming.Close(); continue; } clients.Add(incoming); }
                    _ = Forward(incoming);
                }
            }
            private async Task Forward(TcpClient incoming)
            {
                var upstream = new TcpClient();
                try
                {
                    await upstream.ConnectAsync(IPAddress.Loopback, 8181);
                    lock (clients) { if (!online) return; clients.Add(upstream); }
                    var a = incoming.GetStream().CopyToAsync(upstream.GetStream());
                    var b = upstream.GetStream().CopyToAsync(incoming.GetStream());
                    await Task.WhenAny(a, b);
                }
                catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException) { }
                finally { incoming.Close(); upstream.Close(); lock (clients) { clients.Remove(incoming); clients.Remove(upstream); } }
            }
            public void Dispose() { stopped = true; SetOnline(false); listener.Stop(); }
        }
        private static async Task WithTimeout(Task task) { if (await Task.WhenAny(task, Task.Delay(15000)) != task) throw new TimeoutException("Local emulator operation timed out."); await task; }
        private static async Task<T> WithTimeout<T>(Task<T> task) { await WithTimeout((Task)task); return await task; }
    }
}
#endif
