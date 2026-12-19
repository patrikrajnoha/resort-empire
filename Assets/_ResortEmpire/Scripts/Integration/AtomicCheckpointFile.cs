using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>Serializes in-process access and publishes only fully flushed same-directory files.</summary>
    internal static class AtomicCheckpointFile
    {
        private static readonly object[] Gates = Enumerable.Range(0, 64).Select(_ => new object()).ToArray();

        internal static T WithPath<T>(string path, Func<T> operation)
        {
            var hash = StringComparer.OrdinalIgnoreCase.GetHashCode(Path.GetFullPath(path));
            var gate = Gates[(int)((uint)hash % (uint)Gates.Length)];
            if (!Monitor.TryEnter(gate, 75))
                throw new IOException("Another save operation is using " + Path.GetFileName(path) + ". Try again.");
            try { return operation(); }
            finally { Monitor.Exit(gate); }
        }

        internal static string ReadText(string path) => WithPath(path, () =>
        {
            using var stream = OpenRead(path);
            using var reader = new StreamReader(stream, Encoding.UTF8, true);
            return reader.ReadToEnd();
        });

        internal static byte[] ReadBytes(string path) => WithPath(path, () =>
        {
            using var stream = OpenRead(path);
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        });

        private static FileStream OpenRead(string path) =>
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

        internal static void WriteText(string path, string text) => WriteBytes(path, Encoding.UTF8.GetBytes(text));

        internal static void WriteBytes(string path, byte[] bytes, bool overwrite = true) => WithPath(path, () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            var staged = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                Publish(staged, path, overwrite);
                return true;
            }
            finally
            {
                // A failed cleanup must not mask a failed write or report a committed write as failed.
                try { File.Delete(staged); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        });

        internal static void Promote(string staged, string path) => WithPath(path, () =>
        {
            if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(staged)), Path.GetDirectoryName(Path.GetFullPath(path)),
                StringComparison.Ordinal))
                throw new IOException("An atomic checkpoint must be staged beside its destination.");
            Publish(staged, path, overwrite: true);
            return true;
        });

        private static void Publish(string staged, string path, bool overwrite)
        {
#if UNITY_EDITOR_WIN || (!UNITY_EDITOR && UNITY_STANDALONE_WIN)
            const uint replaceExisting = 1, writeThrough = 8;
            for (var attempt = 0; ; attempt++)
            {
                // Without COPY_ALLOWED this is a same-volume rename, not a copy followed by deletion.
                if (MoveFileEx(staged, path, writeThrough | (overwrite ? replaceExisting : 0))) return;
                var error = Marshal.GetLastWin32Error();
                if (attempt >= 3 || (error != 5 && error != 32 && error != 33 && error != 1175))
                    throw new IOException($"Could not publish {Path.GetFileName(path)} (Windows error {error}): "
                        + new Win32Exception(error).Message);
                Thread.Sleep(5 << attempt);
            }
#else
            if (overwrite && File.Exists(path)) File.Replace(staged, path, null);
            else File.Move(staged, path);
#endif
        }

#if UNITY_EDITOR_WIN || (!UNITY_EDITOR && UNITY_STANDALONE_WIN)
        [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileEx(string existingPath, string destinationPath, uint flags);
#endif
    }
}
