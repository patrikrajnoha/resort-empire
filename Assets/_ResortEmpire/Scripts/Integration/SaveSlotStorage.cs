using System;
using System.IO;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    public enum SaveSlotStatus
    {
        Empty,
        Occupied,
        Corrupted
    }

    /// <summary>Read-only summary for a single persisted progression checkpoint.</summary>
    public readonly struct SaveSlotMetadata
    {
        public SaveSlotMetadata(int slotNumber, SaveSlotStatus status, int currentWave, DateTime lastSavedUtc, bool isActive,
            int coins = 0, int resortValue = 0)
        {
            SlotNumber = slotNumber;
            Status = status;
            CurrentWave = currentWave;
            LastSavedUtc = lastSavedUtc;
            IsActive = isActive;
            Coins = coins;
            ResortValue = resortValue;
        }

        public int SlotNumber { get; }
        public SaveSlotStatus Status { get; }
        public int CurrentWave { get; }
        public DateTime LastSavedUtc { get; }
        public bool IsActive { get; }
        public int Coins { get; }
        public int ResortValue { get; }
    }

    /// <summary>
    /// Owns the slot-to-file mapping only. The canonical progression serializer remains
    /// <see cref="JsonFileProgressionPersistence"/> so each slot retains the existing schema,
    /// validation and atomic replacement behavior.
    /// </summary>
    public static class SaveSlotStorage
    {
        public const int SlotCount = 3;
        private const string FolderName = "save-slots";
        private const string ActiveSlotFileName = "active-slot.json";
        private const string LegacyFileName = "resort-progress-v1.json";
        private const string RetiredLegacyFileName = "legacy-slot-retired";

        [Serializable]
        private sealed class ActiveSlotRecord
        {
            public int SlotNumber = 1;
        }

        public static IProgressionPersistence CreateActivePersistence(string persistentDataPath)
        {
            var slot = GetActiveSlot(persistentDataPath);
            return OpenSlot(persistentDataPath, slot);
        }

        public static IProgressionPersistence CreatePersistence(string persistentDataPath, int slotNumber)
        {
            ValidateSlotNumber(slotNumber);
            return OpenSlot(persistentDataPath, slotNumber);
        }

        public static int GetActiveSlot(string persistentDataPath)
        {
            var activePath = Path.Combine(GetFolderPath(persistentDataPath), ActiveSlotFileName);
            try
            {
                var record = JsonUtility.FromJson<ActiveSlotRecord>(AtomicCheckpointFile.ReadText(activePath));
                return record != null && IsValidSlotNumber(record.SlotNumber) ? record.SlotNumber : 1;
            }
            catch (IOException) { return 1; }
            catch (UnauthorizedAccessException) { return 1; }
            catch (ArgumentException) { return 1; }
        }

        public static void SetActiveSlot(string persistentDataPath, int slotNumber)
        {
            ValidateSlotNumber(slotNumber);
            var folder = GetFolderPath(persistentDataPath);
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, ActiveSlotFileName);
            AtomicCheckpointFile.WriteText(path, JsonUtility.ToJson(new ActiveSlotRecord { SlotNumber = slotNumber }, true));
        }

        public static SaveSlotMetadata GetMetadata(string persistentDataPath, int slotNumber, ProgressionConfig configuration)
        {
            ValidateSlotNumber(slotNumber);
            var active = GetActiveSlot(persistentDataPath) == slotNumber;
            var persistence = OpenSlot(persistentDataPath, slotNumber);

            try
            {
                var data = persistence.Load();
                if (data == null) return new SaveSlotMetadata(slotNumber, SaveSlotStatus.Empty, 0, default, active);
                ResortProgressionRuntime.ValidateSave(data, configuration);
                if (data.ActiveWave != null)
                {
                    // The runtime also validates queued guests, worker assignments and timers.
                    using (new ResortProgressionRuntime(configuration, new ReadOnlyCheckpoint(data))) { }
                }
                var wave = data.ActiveWave != null ? data.ActiveWave.WaveId
                    : data.Result != null ? data.Result.WaveId : data.ClaimedWaves + 1;
                return new SaveSlotMetadata(slotNumber, SaveSlotStatus.Occupied, wave,
                    File.GetLastWriteTimeUtc(persistence.LoadedPath), active, data.Coins, data.ResortValue);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is ArgumentException || exception is InvalidDataException || exception is InvalidOperationException)
            {
                return new SaveSlotMetadata(slotNumber, SaveSlotStatus.Corrupted, 0,
                    File.GetLastWriteTimeUtc(persistence.LoadedPath ?? persistence.FilePath), active);
            }
        }

        private sealed class ReadOnlyCheckpoint : IProgressionPersistence
        {
            private readonly ProgressionSaveData data;
            public ReadOnlyCheckpoint(ProgressionSaveData data) => this.data = data;
            public ProgressionSaveData Load() => data.Copy();
            public void Save(ProgressionSaveData ignored) { }
        }

        /// <summary>Deletes only a non-active slot after the UI has obtained explicit confirmation.</summary>
        public static bool TryDeleteInactiveSlot(string persistentDataPath, int slotNumber)
        {
            ValidateSlotNumber(slotNumber);
            var path = GetSlotPath(persistentDataPath, slotNumber);
            return AtomicCheckpointFile.WithPath(path, () =>
            {
                if (GetActiveSlot(persistentDataPath) == slotNumber) return false;
                RetireLegacySlot(persistentDataPath, slotNumber);
                if (File.Exists(path)) File.Delete(path);
                return true;
            });
        }

        /// <summary>Clears a slot only when the caller has already confirmed an overwrite.</summary>
        public static void ClearSlotForConfirmedOverwrite(string persistentDataPath, int slotNumber)
        {
            ValidateSlotNumber(slotNumber);
            var path = GetSlotPath(persistentDataPath, slotNumber);
            AtomicCheckpointFile.WithPath(path, () =>
            {
                RetireLegacySlot(persistentDataPath, slotNumber);
                if (File.Exists(path)) File.Delete(path);
                SetActiveSlot(persistentDataPath, slotNumber);
                return true;
            });
        }

        public static string GetSlotPath(string persistentDataPath, int slotNumber)
        {
            ValidateSlotNumber(slotNumber);
            return Path.Combine(GetFolderPath(persistentDataPath), "slot-" + slotNumber + "-progress-v1.json");
        }

        internal static string GetSnapshotPath(string root, int slot)
        {
            var numbered = GetSlotPath(root, slot);
            if (slot != 1 || File.Exists(numbered)) return numbered;
            var legacy = Path.Combine(root, LegacyFileName);
            return !File.Exists(Path.Combine(GetFolderPath(root), RetiredLegacyFileName)) && File.Exists(legacy)
                ? legacy : numbered;
        }

        private static JsonFileProgressionPersistence OpenSlot(string root, int slot)
        {
            var path = GetSlotPath(root, slot);
            return slot == 1
                ? new JsonFileProgressionPersistence(path, Path.Combine(root, LegacyFileName),
                    Path.Combine(GetFolderPath(root), RetiredLegacyFileName))
                : new JsonFileProgressionPersistence(path);
        }

        private static void RetireLegacySlot(string root, int slot)
        {
            if (slot == 1 && File.Exists(Path.Combine(root, LegacyFileName)))
                AtomicCheckpointFile.WriteText(Path.Combine(GetFolderPath(root), RetiredLegacyFileName), "1");
        }

        private static string GetFolderPath(string persistentDataPath)
        {
            if (string.IsNullOrWhiteSpace(persistentDataPath)) throw new ArgumentException("A persistent data path is required.", nameof(persistentDataPath));
            return Path.Combine(persistentDataPath, FolderName);
        }

        private static bool IsValidSlotNumber(int slotNumber) => slotNumber >= 1 && slotNumber <= SlotCount;
        private static void ValidateSlotNumber(int slotNumber)
        {
            if (!IsValidSlotNumber(slotNumber)) throw new ArgumentOutOfRangeException(nameof(slotNumber));
        }
    }
}
