using System;
using System.IO;
using System.Text;

namespace GameData;

/// <summary>
/// Writes a file beside its target, then renames it over the target. A crash, a full disk or Android
/// closing the app mid-write leaves the old file whole, never a half-written one.
/// </summary>
public static class SafeFile {
    public static void WriteAllBytes(string path, byte[] bytes) {
        string tmp = path + ".tmp";
        try {
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write)) {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true); // on disk before the rename, or a power loss can leave the renamed file empty
            }
            // With no backup file, Replace is one rename: atomic on the same volume (IL2CPP and .NET alike).
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        } catch {
            // A cleanup that fails must not replace the error that stopped the write.
            try {
                File.Delete(tmp);
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            }
            throw;
        }
    }

    /// <summary>UTF-8 without a byte order mark, as <see cref="File.WriteAllText(string, string)"/> writes.</summary>
    public static void WriteAllText(string path, string text) => WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));
}
