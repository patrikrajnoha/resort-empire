using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Firebase.Firestore;
using ResortEmpire.Gameplay.Progression;
using ResortEmpire.Gameplay.Waves;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>Derived telemetry only. The local progression files remain authoritative.</summary>
    public sealed partial class FirebaseTrackingService : MonoBehaviour
    {
        [Serializable] private sealed class Item
        {
            public int Slot;
            public string Revision;
            public string Parent;
            public string Hash;
            public string SaveJson;
            public bool Deleted;
            public bool Attempted;
            public bool Conflicted;
            public string ConflictingRevision;
        }
        [Serializable] private sealed class State
        {
            public string Owner;
            public string DeviceId;
            public string FirstPlayedUtc;
            public long Sessions;
            public long PlaySeconds;
            public long DeviceRevision;
            public long DeviceAcknowledgedRevision;
            public string[] LastHashes = new string[3];
            public string[] LastRevisions = new string[3];
            public List<Item> Pending = new List<Item>();
            public string[] CloudHashes = new string[3];
            public string[] CloudRevisions = new string[3];
            public string[] CloudAcknowledged = new string[3];
            public bool[] CloudSeen = new bool[3];
            public List<CloudItem> CloudPending = new List<CloudItem>();
            public int RestoreSlot;
            public string RestoreHash, RestoreRevision;
        }

        [Serializable] private sealed class ProgressFingerprint
        {
            public string ProfileId;
            public int Coins, Energy, ResortValue, ClaimedWaves, CurrentWave, Arrived, Served;
            public double WaveElapsed;
            public bool HasActiveWave, TutorialWorkerPracticed;
            public string Tutorial, IslandTutorialTips;
            public List<string> Buildings = new List<string>();
            public List<string> Workers = new List<string>();
            public List<string> ClaimedRewards;
        }
        /// <summary>Returns a retained progression-summary conflict without altering either copy.</summary>
        public bool TryGetProgressConflict(int slot, out string localRevision, out string serverRevision)
        {
            localRevision = null;
            serverRevision = null;
            if (state?.Pending == null) return false;
            foreach (var item in state.Pending)
            {
                if (item.Slot != slot || !item.Conflicted) continue;
                localRevision = item.Revision;
                serverRevision = item.ConflictingRevision;
                return true;
            }
            return false;
        }
        private FirebaseInitializationService identity;
#if UNITY_EDITOR
        // Test harness only: lets isolated named emulator apps exercise the normal scheduler.
        private FirebaseFirestore testFirestore;
#endif
        private FirebaseFirestore Firestore
        {
            get
            {
#if UNITY_EDITOR
                if (testFirestore != null) return testFirestore;
#endif
                return FirebaseFirestore.DefaultInstance;
            }
        }
        private State state;
        private string path;
        private bool sending;
        private bool paused;
        private bool blocked;
        private bool outboxWritePending;
        private float nextOutboxRetryAt;
        private float nextScan;
        private float nextSend;
        private float lastTick;
        private double fractionalSeconds;
        private const float ScanInterval = 5f;
        private const float SendInterval = 30f;

        private void Start()
        {
            identity = GetComponent<FirebaseInitializationService>();
            path = Path.Combine(ResortSaveLocation.Root, "firebase-tracking-outbox-v1.json");
            lastTick = Time.realtimeSinceStartup;
            try
            {
                state = File.Exists(path) ? JsonUtility.FromJson<State>(File.ReadAllText(path)) : new State();
                if (state == null || state.Pending == null || state.LastHashes == null || state.LastHashes.Length != 3
                    || state.LastRevisions == null || state.LastRevisions.Length != 3)
                    throw new InvalidDataException("Invalid tracking outbox; original file preserved.");
                InitializeCloudState();
                RecoverRestoreIntent();
                if (string.IsNullOrEmpty(state.DeviceId)) state.DeviceId = Guid.NewGuid().ToString("N");
                if (string.IsNullOrEmpty(state.FirstPlayedUtc)) state.FirstPlayedUtc = DateTime.UtcNow.ToString("o");
                state.Sessions = checked(state.Sessions + 1);
                state.DeviceRevision = checked(state.DeviceRevision + 1);
                Persist();
            }
            catch (Exception e) { if (!outboxWritePending) blocked = true; Debug.LogWarning("[Firebase Tracking] Local tracking unavailable: " + e.Message); }
        }

        private void Update()
        {
            if (blocked || state == null) return;
            var now = Time.realtimeSinceStartup;
            if (outboxWritePending || state.RestoreSlot != 0)
            {
                if (now < nextOutboxRetryAt) return;
                nextOutboxRetryAt = now + 5f;
                try { RecoverRestoreIntent(); Persist(); nextScan = 0f; nextSend = 0f; }
                catch (Exception e) { Debug.LogWarning("[Firebase Tracking] Local outbox retry deferred: " + e.Message); }
                return;
            }
            if (!paused) fractionalSeconds += Math.Max(0, now - lastTick);
            lastTick = now;
            if (now >= nextScan)
            {
                nextScan = now + ScanInterval;
                try { RecordElapsed(); }
                catch (Exception e) { Debug.LogWarning("[Firebase Tracking] Local update deferred: " + e.Message); }
                try { BindAndScan(); }
                catch (Exception e) { Debug.LogWarning("[Firebase Tracking] Progress scan deferred: " + e.Message); }
                try { ScanCloudSlots(); }
                catch (Exception e) { Debug.LogWarning("[Cloud Save] Local scan deferred: " + e.Message); }
            }
            if (!sending && !cloudOperation && now >= nextSend && identity != null && !string.IsNullOrEmpty(identity.AuthenticatedUid)
                && identity.AuthenticatedUid == state.Owner)
            {
                nextSend = now + SendInterval;
                SendPending();
            }
        }

        private void OnApplicationPause(bool value)
        {
            if (state == null || blocked) return;
            if (outboxWritePending || state.RestoreSlot != 0) { paused = value; lastTick = Time.realtimeSinceStartup; return; }
            if (value && !paused) fractionalSeconds += Math.Max(0, Time.realtimeSinceStartup - lastTick);
            paused = value;
            lastTick = Time.realtimeSinceStartup;
            try { RecordElapsed(); if (!value) { BindAndScan(); ScanCloudSlots(); nextSend = 0; } }
            catch (Exception e) { Debug.LogWarning("[Firebase Tracking] Local update deferred: " + e.Message); }
        }

        private void OnApplicationQuit()
        {
            if (state == null || blocked || outboxWritePending) return;
            if (!paused) fractionalSeconds += Math.Max(0, Time.realtimeSinceStartup - lastTick);
            try { RecordElapsed(); } catch (Exception e) { Debug.LogWarning("[Firebase Tracking] Local update deferred: " + e.Message); }
        }

        private void RecordElapsed()
        {
            var seconds = (long)fractionalSeconds;
            if (seconds <= 0) return;
            state.PlaySeconds = checked(state.PlaySeconds + seconds);
            state.DeviceRevision = checked(state.DeviceRevision + 1);
            fractionalSeconds -= seconds;
            Persist();
        }

        private void BindAndScan()
        {
            var uid = identity != null ? identity.AuthenticatedUid : null;
            if (string.IsNullOrEmpty(uid)) return;
            if (string.IsNullOrEmpty(state.Owner)) { state.Owner = uid; Persist(); }
            if (state.Owner != uid) { blocked = true; Debug.LogError("[Firebase Tracking] Identity mismatch; pending records preserved locally."); return; }
            for (var slot = 1; slot <= SaveSlotStorage.SlotCount; slot++)
            {
              try
              {
                var savePath = SaveSlotStorage.GetSlotPath(ResortSaveLocation.Root, slot);
                var index = slot - 1;
                string json;
                try { json = File.ReadAllText(savePath, Encoding.UTF8); }
                catch (FileNotFoundException) { json = null; }
                catch (DirectoryNotFoundException) { json = null; }
                var deleted = json == null;
                if (deleted && string.IsNullOrEmpty(state.LastRevisions[index])) continue;
                var hash = "deleted";
                if (!deleted)
                {
                    var data = JsonUtility.FromJson<ProgressionSaveData>(json);
                    if (data == null || data.Version != 1 || string.IsNullOrEmpty(data.ProfileId)
                        || data.Buildings == null || data.Workers == null || data.ClaimedRewardIds == null) continue;
                    hash = CloudPayloadChecksum(ProgressFingerprintJson(data));
                }
                if (state.LastHashes[index] == hash) continue;
                var item = new Item { Slot = slot, Revision = Guid.NewGuid().ToString("N"), Parent = state.LastRevisions[index],
                    Hash = hash, SaveJson = json, Deleted = deleted };
                if (!sending && state.Pending.Count > 0 && !state.Pending[state.Pending.Count - 1].Attempted
                    && state.Pending[state.Pending.Count - 1].Slot == slot)
                {
                    var previous = state.Pending[state.Pending.Count - 1];
                    item.Parent = previous.Parent;
                    state.Pending[state.Pending.Count - 1] = item;
                }
                else state.Pending.Add(item);
                state.LastHashes[index] = hash;
                state.LastRevisions[index] = item.Revision;
                Persist();
                if (!sending) nextSend = Mathf.Min(nextSend, Time.realtimeSinceStartup + 1f);
              }
              catch (Exception e)
              {
                  Debug.LogWarning("[Firebase Tracking] Slot " + slot + " scan deferred: " + e.Message);
                  if (outboxWritePending) break;
              }
            }
        }

        private void Persist()
        {
            try
            {
                var tmp = path + ".tmp";
                var bytes = new UTF8Encoding(false).GetBytes(JsonUtility.ToJson(state));
                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                outboxWritePending = false;
            }
            catch { outboxWritePending = true; throw; }
        }

        private async void SendPending()
        {
            sending = true;
            try
            {
                var uid = state.Owner;
                var db = Firestore;
                var player = db.Collection("players").Document(uid);
                try { await SendCloudPending(db, player, uid); }
                catch (Exception e)
                {
                    LastCloudError = e.Message;
                    if (Application.internetReachability == NetworkReachability.NotReachable)
                        Debug.LogWarning("[Cloud Save] Offline");
                    else Debug.LogWarning("[Cloud Save] Synchronization failed; snapshots remain pending: " + e.Message);
                }
                if (outboxWritePending || identity.AuthenticatedUid != uid) return;
                if (state.DeviceRevision != state.DeviceAcknowledgedRevision)
                {
                    try
                    {
                        var device = player.Collection("devices").Document(state.DeviceId);
                        var deviceRevision = state.DeviceRevision;
                        var values = new Dictionary<string, object> {
                            {"installationId", state.DeviceId}, {"firstPlayedLocalUtc", state.FirstPlayedUtc}, {"model", SystemInfo.deviceModel}, {"operatingSystem", SystemInfo.operatingSystem},
                            {"platform", Application.platform.ToString()}, {"applicationVersion", Application.version}, {"unityVersion", Application.unityVersion},
                            {"processorType", SystemInfo.processorType}, {"systemMemoryMB", SystemInfo.systemMemorySize}, {"graphicsDevice", SystemInfo.graphicsDeviceName},
                            {"screenWidth", Screen.width}, {"screenHeight", Screen.height}, {"sessions", state.Sessions}, {"playSeconds", state.PlaySeconds},
                            {"revision", deviceRevision}, {"lastActive", FieldValue.ServerTimestamp} };
                        var deviceAccepted = await db.RunTransactionAsync(async transaction => {
                            var remote = await transaction.GetSnapshotAsync(device);
                            if (identity.AuthenticatedUid != uid) throw new InvalidOperationException("Player session changed.");
                            if (remote.Exists && remote.TryGetValue("revision", out long previous))
                            {
                                if (previous > deviceRevision) return false;
                                if (previous == deviceRevision) return true;
                            }
                            if (!remote.Exists) values["firstPlayed"] = FieldValue.ServerTimestamp;
                            else values.Remove("firstPlayed");
                            transaction.Set(device, values, SetOptions.MergeAll);
                            return true;
                        });
                        if (deviceAccepted && !outboxWritePending && identity.AuthenticatedUid == uid)
                        {
                            state.DeviceAcknowledgedRevision = deviceRevision;
                            Persist();
                        }
                        else if (!deviceAccepted)
                            Debug.LogWarning("[Firebase Tracking] Device revision is newer on the server; local state was preserved.");
                    }
                    catch (Exception e) { Debug.LogWarning("[Firebase Tracking] Device update deferred: " + e.Message); }
                }
                if (outboxWritePending || identity.AuthenticatedUid != uid) return;
                var conflictedSlots = new HashSet<int>();
                for (var index = 0; !outboxWritePending && index < state.Pending.Count && identity.AuthenticatedUid == uid;)
                {
                    var item = state.Pending[index];
                    if (!ShouldProcessTrackingSlot(conflictedSlots, item.Slot, item.Conflicted)) { index++; continue; }
                    try
                    {
                    if (!item.Attempted) { item.Attempted = true; Persist(); }
                    var doc = player.Collection("progress").Document("slot-" + item.Slot);
                    var summary = Summary(item, state.DeviceId);
                    string conflictingRevision = null;
                    var accepted = await db.RunTransactionAsync(async transaction => {
                        var remote = await transaction.GetSnapshotAsync(doc);
                        if (identity.AuthenticatedUid != uid) throw new InvalidOperationException("Player session changed.");
                        var current = remote.Exists && remote.TryGetValue("revision", out string r) ? r : null;
                        if (remote.Exists && string.IsNullOrEmpty(current)) return false;
                        if (current == item.Revision) return true;
                        if ((current ?? string.Empty) != (item.Parent ?? string.Empty))
                        { conflictingRevision = current; return false; }
                        transaction.Set(doc, summary, SetOptions.Overwrite);
                        return true;
                    });
                    if (!accepted)
                    {
                        item.Conflicted = true;
                        item.ConflictingRevision = conflictingRevision;
                        Persist();
                        Debug.LogWarning("[Firebase Tracking] Progress conflict in slot " + item.Slot + "; both records are preserved.");
                        conflictedSlots.Add(item.Slot);
                        index++;
                        continue;
                    }
                    if (identity.AuthenticatedUid != uid || outboxWritePending) break;
                    state.Pending.RemoveAt(index);
                    Persist();
                    Debug.Log("[Firebase Tracking] Progress synchronized successfully (slot " + item.Slot + ").");
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[Firebase Tracking] Slot " + item.Slot + " progress update deferred: " + e.Message);
                        if (outboxWritePending || identity.AuthenticatedUid != uid) return;
                        conflictedSlots.Add(item.Slot);
                        index++;
                    }
                }
            }
            catch (Exception e)
            {
                if (Application.internetReachability == NetworkReachability.NotReachable)
                {
                    Debug.LogWarning("[Firebase Tracking] Offline - changes pending");
                    if (state.CloudPending.Count > 0) Debug.LogWarning("[Cloud Save] Offline");
                }
                else Debug.LogWarning("[Firebase Tracking] Sync deferred; changes pending: " + e.Message);
                if (state.CloudPending.Count > 0) Debug.LogWarning("[Cloud Save] Synchronization failed; snapshots remain pending: " + e.Message);
            }
            finally { sending = false; }
        }

        private static string ProgressFingerprintJson(ProgressionSaveData data)
        {
            var active = data.ActiveWave != null && data.ActiveWave.WaveId > 0;
            var f = new ProgressFingerprint
            {
                ProfileId = data.ProfileId, Coins = data.Coins, Energy = data.Energy,
                ResortValue = data.ResortValue, ClaimedWaves = data.ClaimedWaves,
                CurrentWave = active ? data.ActiveWave.WaveId : data.Result != null && data.Result.WaveId > 0 ? data.Result.WaveId : data.ClaimedWaves + 1,
                HasActiveWave = active, WaveElapsed = active ? data.ActiveWave.ArrivalElapsed : 0,
                Tutorial = data.Tutorial.ToString(), TutorialWorkerPracticed = data.TutorialWorkerPracticed,
                IslandTutorialTips = data.SeenIslandTutorialTips.ToString(), ClaimedRewards = data.ClaimedRewardIds
            };
            foreach (var b in data.Buildings) if (b.Level > 0) f.Buildings.Add(b.BuildingId + ":" + b.Level);
            foreach (var w in data.Workers) f.Workers.Add(w.WorkerId + ":" + w.BuildingId);
            if (active)
            {
                var units = data.ActiveWave.Units ?? Array.Empty<WaveUnitCheckpoint>();
                f.Arrived = units.Length;
                foreach (var unit in units) if (unit.State == NeedUnitState.COMPLETED) f.Served++;
            }
            return JsonUtility.ToJson(f);
        }
        private static Dictionary<string, object> Summary(Item item, string deviceId)
        {
            if (item.Deleted)
                return new Dictionary<string, object> {
                    {"slot", item.Slot}, {"deleted", true}, {"revision", item.Revision}, {"parentRevision", item.Parent ?? ""},
                    {"lastDeviceInstallationId", deviceId}, {"lastUpdated", FieldValue.ServerTimestamp}
                };
            var d = JsonUtility.FromJson<ProgressionSaveData>(item.SaveJson);
            var buildings = new List<Dictionary<string, object>>();
            foreach (var b in d.Buildings) if (b.Level > 0) buildings.Add(new Dictionary<string, object> { {"id", b.BuildingId.ToString()}, {"level", b.Level} });
            var workers = new List<Dictionary<string, object>>();
            foreach (var w in d.Workers) workers.Add(new Dictionary<string, object> { {"id", w.WorkerId}, {"building", w.BuildingId.ToString()} });
            var currentWave = d.ActiveWave != null && d.ActiveWave.WaveId > 0 ? d.ActiveWave.WaveId : d.Result != null && d.Result.WaveId > 0 ? d.Result.WaveId : d.ClaimedWaves + 1;
            var summary = new Dictionary<string, object> {
                {"profileId", d.ProfileId}, {"slot", item.Slot}, {"completedWaves", d.ClaimedWaves}, {"currentWave", currentWave},
                {"coins", d.Coins}, {"energy", d.Energy}, {"resortValue", d.ResortValue}, {"buildings", buildings},
                {"workerCount", d.Workers.Length}, {"workers", workers}, {"claimedRewards", d.ClaimedRewardIds},
                {"tutorial", d.Tutorial.ToString()}, {"tutorialWorkerPracticed", d.TutorialWorkerPracticed}, {"islandTutorialTips", d.SeenIslandTutorialTips.ToString()},
                {"revision", item.Revision}, {"parentRevision", item.Parent ?? ""}, {"lastDeviceInstallationId", deviceId}, {"lastUpdated", FieldValue.ServerTimestamp} };
            if (d.ActiveWave != null && d.ActiveWave.WaveId > 0)
            {
                var completed = 0;
                var units = d.ActiveWave.Units ?? Array.Empty<WaveUnitCheckpoint>();
                foreach (var unit in units) if (unit.State == NeedUnitState.COMPLETED) completed++;
                summary["waveElapsedSeconds"] = d.ActiveWave.ArrivalElapsed;
                summary["arrivedUnits"] = units.Length;
                summary["servedUnits"] = completed;
            }
            return summary;
        }
    }
}
