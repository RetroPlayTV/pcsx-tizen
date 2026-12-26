using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PcsxTizenTv;

internal static class SettingsFile
{
    [ThreadStatic] private static Dictionary<string, string>? _pending;
    private const string Journal = "video-settings.pending";

    internal static void Write(string path, string value)
    {
        path = Path.GetFullPath(path);
        if (_pending != null)
        {
            _pending[path] = value;
            return;
        }
        WriteAtomic(path, value);
    }

    // A completed journal is replayed on startup if power is lost during a preset change.
    internal static void Batch(string? directory, Action change)
    {
        if (string.IsNullOrEmpty(directory) || _pending != null) { change(); return; }
        var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var writes = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            _pending = writes;
            try { change(); }
            finally { _pending = null; }
            var lines = new List<string>();
            foreach (var pair in writes)
            {
                if (Path.GetDirectoryName(pair.Key) != root)
                    throw new IOException("Settings must share one directory.");
                lines.Add(Encode(Path.GetFileName(pair.Key)) + ":" + Encode(pair.Value));
            }
            if (lines.Count == 0) return;
            var journal = Path.Combine(root, Journal);
            WriteAtomic(journal, string.Join("\n", lines));
            foreach (var pair in writes) WriteAtomic(pair.Key, pair.Value);
            File.Delete(journal);
        }
        catch (Exception ex) { HostDiag.Fail("video-settings-batch", ex); }
    }

    internal static void Recover(string directory)
    {
        var journal = Path.Combine(directory, Journal);
        if (!File.Exists(journal)) return;
        try
        {
            var writes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var line in File.ReadAllLines(journal))
            {
                var parts = line.Split(':');
                if (parts.Length != 2) throw new InvalidDataException("Invalid settings journal.");
                var name = Decode(parts[0]);
                if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name || !name.EndsWith(".txt", StringComparison.Ordinal))
                    throw new InvalidDataException("Invalid settings filename.");
                writes[Path.Combine(directory, name)] = Decode(parts[1]);
            }
            foreach (var pair in writes) WriteAtomic(pair.Key, pair.Value);
            File.Delete(journal);
        }
        catch (Exception ex) { HostDiag.Fail("video-settings-recovery", ex); }
    }

    private static string Encode(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
    private static string Decode(string text) => Encoding.UTF8.GetString(Convert.FromBase64String(text));

    private static void WriteAtomic(string path, string value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, value);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
