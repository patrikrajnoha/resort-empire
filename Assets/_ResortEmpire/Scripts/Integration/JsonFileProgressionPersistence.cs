using System;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>One local checkpoint. Invalid data is reported and kept for recovery.</summary>
    public sealed class JsonFileProgressionPersistence : IProgressionPersistence, ILegacyProgressionSource
    {
        private readonly object sessionGate = new object();
        private readonly string legacyPath;
        private readonly string retirementPath;
        private string path;
        private byte[] migrationOriginal;
        public string FilePath => path;
        internal string LoadedPath { get; private set; }
        public bool LoadedFromLegacyLocation => LoadedPath != null && LoadedPath == legacyPath;

        public JsonFileProgressionPersistence(string path) : this(path, null, null) { }

        internal JsonFileProgressionPersistence(string path, string legacyPath, string retirementPath)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A save path is required.", nameof(path));
            this.path = Path.GetFullPath(path);
            this.legacyPath = legacyPath == null ? null : Path.GetFullPath(legacyPath);
            this.retirementPath = retirementPath;
        }

        public ProgressionSaveData Load()
        {
            lock (sessionGate)
                return AtomicCheckpointFile.WithPath(path, () =>
                {
                    LoadedPath = null;
                    migrationOriginal = null;
                    var source = path;
                    var bytes = ReadIfPresent(path);
                    if (bytes == null && legacyPath != null && !File.Exists(retirementPath))
                    {
                        source = legacyPath;
                        bytes = ReadIfPresent(source);
                    }
                    if (bytes == null) return null;
                    LoadedPath = source;
                    using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true);
                    var data = Deserialize(reader.ReadToEnd());
                    if (data.Version == ProgressionSaveData.LegacyVersion || LoadedFromLegacyLocation)
                        migrationOriginal = bytes;
                    return data;
                });
        }

        public void Save(ProgressionSaveData data)
        {
            if (data == null || data.Version != ProgressionSaveData.CurrentVersion)
                throw new IOException("Only the current checkpoint schema can be written.");
            if (!Guid.TryParseExact(data.ProfileId, "N", out _) || data.Buildings == null || data.Buildings.Length == 0
                || data.Workers == null || data.ClaimedRewardIds == null)
                throw new IOException("The checkpoint is incomplete and cannot replace the saved game.");
            lock (sessionGate)
                AtomicCheckpointFile.WithPath(path, () =>
                {
                    var fromLegacyLocation = LoadedFromLegacyLocation;
                    if (migrationOriginal != null)
                    {
                        var existing = ReadIfPresent(LoadedPath);
                        if (existing == null || !existing.SequenceEqual(migrationOriginal)
                            || (fromLegacyLocation && (File.Exists(path) || File.Exists(retirementPath))))
                            throw new IOException("The legacy checkpoint changed during migration. Reload the save and try again.");
                        // The original pre-slot file already serves as its own recovery copy.
                        var backup = path + ".v1-backup";
                        if (!fromLegacyLocation && !File.Exists(backup))
                            AtomicCheckpointFile.WriteBytes(backup, migrationOriginal, overwrite: false);
                    }
                    AtomicCheckpointFile.WriteBytes(path, Encoding.UTF8.GetBytes(JsonUtility.ToJson(data, true)), !fromLegacyLocation);
                    LoadedPath = path;
                    migrationOriginal = null;
                    return true;
                });
        }

        internal void PromoteTo(string destination)
        {
            lock (sessionGate)
            {
                destination = Path.GetFullPath(destination);
                AtomicCheckpointFile.Promote(path, destination);
                path = destination;
                LoadedPath = null;
            }
        }

        private static byte[] ReadIfPresent(string name)
        {
            try { return AtomicCheckpointFile.ReadBytes(name); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        internal static ProgressionSaveData Deserialize(string json)
        {
            try
            {
                using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None, MaxDepth = 64 };
                var root = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (reader.Read()) throw new InvalidDataException("Unexpected content after the checkpoint.");
                Require(root, JTokenType.Integer, "Version");
                var version = (long)root["Version"];
                if (version != ProgressionSaveData.LegacyVersion && version != ProgressionSaveData.CurrentVersion)
                    throw new InvalidDataException($"Unsupported save schema version {version}.");
                Require(root, JTokenType.String, "ProfileId");
                Require(root, JTokenType.Integer, "Coins", "Energy", "ResortValue", "ClaimedWaves", "Phase");
                Require(root, JTokenType.Array, "Buildings", "Workers", "ClaimedRewardIds");
                if (version == ProgressionSaveData.CurrentVersion)
                    Require(root, JTokenType.Integer, "Materials", "Gems", "Reputation");
                else if (root["Reputation"] != null)
                    Require(root, JTokenType.Integer, "Reputation");
                foreach (var building in root["Buildings"]) Require(building, JTokenType.Integer, "BuildingId", "Level");
                foreach (var worker in root["Workers"]) Require(worker, JTokenType.Integer, "WorkerId", "BuildingId");
                foreach (var id in root["ClaimedRewardIds"])
                    if (id.Type != JTokenType.String) throw new InvalidDataException("Invalid reward claim identifier.");
                if (!root.TryGetValue("Result", out var result))
                    throw new InvalidDataException("Missing checkpoint field: Result.");
                if (result.Type != JTokenType.Null)
                {
                    Require(result, JTokenType.Integer, "WaveId");
                    if ((long)result["WaveId"] != 0)
                    {
                        Require(result, JTokenType.String, "RewardId");
                        Require(result, JTokenType.Integer, "ServedUnits", "Stars", "Coins", "Energy", "ResortValue");
                        Require(result, JTokenType.Boolean, "Perfect", "Claimed");
                        Require(result, JTokenType.Array, "Waiting");
                        RequireNumber(result, "Satisfaction");
                        foreach (var wait in result["Waiting"])
                        {
                            Require(wait, JTokenType.Integer, "BuildingId", "ServedUnits");
                            RequireNumber(wait, "TotalWait");
                            RequireNumber(wait, "MaxWait");
                        }
                    }
                }
                if (root.TryGetValue("ActiveWave", out var wave) && wave.Type != JTokenType.Null)
                {
                    Require(wave, JTokenType.Integer, "WaveId");
                    if ((long)wave["WaveId"] != 0)
                        Require(wave, JTokenType.Array, "BaseArrivals", "ScheduledArrivals", "Units", "Boosts");
                }

                var data = JsonUtility.FromJson<ProgressionSaveData>(json);
                if (data == null || data.Version != version) throw new InvalidDataException("Invalid checkpoint version.");
                // Unity serializes null class fields as empty records in some saves.
                if (data.Result?.WaveId == 0) data.Result = null;
                if (data.ActiveWave?.WaveId == 0) data.ActiveWave = null;
                if (version == ProgressionSaveData.LegacyVersion) data.Materials = data.Gems = 0;
                return data;
            }
            catch (Exception exception) when (exception is JsonException || exception is ArgumentException || exception is OverflowException)
            {
                throw new InvalidDataException("The checkpoint format is invalid. The original file was kept.", exception);
            }
        }

        private static void Require(JToken parent, JTokenType type, params string[] fields)
        {
            foreach (var field in fields)
                if (!(parent is JObject record) || record[field]?.Type != type)
                    throw new InvalidDataException($"Missing or invalid checkpoint field: {field}.");
        }

        private static void RequireNumber(JToken parent, string field)
        {
            var type = parent[field]?.Type;
            if (type != JTokenType.Integer && type != JTokenType.Float)
                throw new InvalidDataException($"Missing or invalid checkpoint field: {field}.");
        }
    }
}
