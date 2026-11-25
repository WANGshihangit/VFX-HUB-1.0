using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace VFXHub
{
    internal static class LibraryFiles
    {
        internal static IDisposable Lock(string root)
        {
            var key = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (Path.DirectorySeparatorChar == '\\') key = key.ToUpperInvariant();
            using (var sha = SHA256.Create())
                return new LibraryLock("VFXHub-" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key))));
        }

        internal static string ReadText(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }

        internal static void WriteText(string path, string content)
        {
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, content);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private sealed class LibraryLock : IDisposable
        {
            private readonly Mutex mutex;

            internal LibraryLock(string name)
            {
                mutex = new Mutex(false, name);
                try
                {
                    if (!mutex.WaitOne(TimeSpan.FromSeconds(10)))
                        throw new IOException("资源库忙，请稍后重试。");
                }
                catch (AbandonedMutexException) { }
                catch
                {
                    mutex.Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                mutex.ReleaseMutex();
                mutex.Dispose();
            }
        }
    }
}
