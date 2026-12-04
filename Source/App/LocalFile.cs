using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CtrlDesk
{
    // Every settings and data file is saved the same way: write a uniquely named staging file next to the
    // target, flush it to disk, then swap it in with File.Replace so a crash never leaves a half-written file.
    internal static class LocalFile
    {
        internal static void Write<T>(string path, T data)
        {
            WriteText(path, CloudJson.Write(data));
        }

        internal static void WriteText(string path, string text)
        {
            WriteBytes(path, new UTF8Encoding(false).GetBytes(text));
        }

        internal static void WriteBytes(string path, byte[] data, string backup = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            var pending = StagingPath(path);
            try
            {
                using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(data, 0, data.Length);
                    output.Flush(true);
                }
                Commit(pending, path, backup);
            }
            finally { Discard(pending); }
        }

        // A unique sibling name, so two saves of the same file never share a staging file.
        internal static string StagingPath(string path)
        {
            return path + "." + Guid.NewGuid().ToString("N") + ".new";
        }

        // Moves a finished staging file over the target, keeping the old target as backup when one is named.
        internal static void Commit(string pending, string path, string backup = null)
        {
            if (File.Exists(path)) File.Replace(pending, path, backup);
            else File.Move(pending, path);
        }

        internal static void Discard(string pending)
        {
            try { if (File.Exists(pending)) File.Delete(pending); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
