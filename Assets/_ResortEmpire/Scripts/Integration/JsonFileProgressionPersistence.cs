using System;
using System.IO;
using System.Text;
using ResortEmpire.Gameplay.Progression;
using UnityEngine;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>One local checkpoint. A malformed save is reported, never silently reset.</summary>
    public sealed class JsonFileProgressionPersistence : IProgressionPersistence
    {
        private string path;
        public string FilePath => path;
        public JsonFileProgressionPersistence(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A save path is required.", nameof(path));
            this.path = Path.GetFullPath(path);
        }

        public ProgressionSaveData Load()
        {
            string json;
            try { json = File.ReadAllText(path, Encoding.UTF8); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            try
            {
                if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("Empty checkpoint.");
                var data = JsonUtility.FromJson<ProgressionSaveData>(json);
                if (data == null) throw new ArgumentException("Empty checkpoint.");
                // JsonUtility cannot store a null class field; it writes a default instance instead.
                // A real result always has a positive wave ID, so WaveId 0 means "no result".
                if (data.Result != null && data.Result.WaveId == 0) data.Result = null;
                if (data.ActiveWave != null && data.ActiveWave.WaveId == 0) data.ActiveWave = null;
                return data;
            }
            catch (ArgumentException exception) { throw new InvalidDataException("The local checkpoint is invalid; the file has been preserved.", exception); }
        }

        public void Save(ProgressionSaveData data)
        {
            var json = JsonUtility.ToJson(data, true);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var bytes = new UTF8Encoding(false).GetBytes(json);
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            catch (NotSupportedException exception)
            {
                throw new IOException("This filesystem does not support atomic checkpoint replacement.", exception);
            }
            finally
            {
                // Cleanup errors must not turn a successful atomic replacement into a reported failure.
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal void PromoteTo(string destination)
        {
            destination = Path.GetFullPath(destination);
            if (File.Exists(destination)) File.Replace(path, destination, null);
            else File.Move(path, destination);
            path = destination;
        }
    }
}
