using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>Writes ordered local records off the simulation thread.</summary>
    internal sealed class GameplayAnalyticsJournal
    {
        private const int PendingLimit = 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false);
        private readonly object gate = new object();
        private readonly Queue<string> pending = new Queue<string>();
        private readonly string path;
        private bool writing;
        private string error;

        public GameplayAnalyticsJournal(string path) { this.path = path; }

        public string Error
        {
            get { lock (gate) return error; }
        }

        public void Append(string record)
        {
            lock (gate)
            {
                if (error != null || pending.Count >= PendingLimit) return;
                pending.Enqueue(record);
                if (writing) return;
                writing = true;
                _ = Task.Run(WritePending);
            }
        }

        private void WritePending()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                while (true)
                {
                    string[] batch;
                    lock (gate)
                    {
                        if (pending.Count == 0)
                        {
                            writing = false;
                            return;
                        }
                        batch = pending.ToArray();
                        pending.Clear();
                    }
                    File.AppendAllLines(path, batch, Utf8);
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is ArgumentException || exception is NotSupportedException)
            {
                lock (gate)
                {
                    error = exception.Message;
                    pending.Clear();
                    writing = false;
                }
            }
        }
    }
}
