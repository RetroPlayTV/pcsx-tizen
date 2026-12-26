using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace PcsxTizenTv;

/// <summary>Evita repetir buscas externas para o mesmo jogo.</summary>
internal static class CoverNegativeCache
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, long> Entries = new(StringComparer.OrdinalIgnoreCase);
    private static string StorePath => Path.Combine(RomNetworkSettings.CacheRoot, "covers", "negative.json");

    internal static void LoadIfNeeded()
    {
        lock (Gate)
        {
            if (Entries.Count == 0)
                Load();
        }
    }

    internal static bool IsBlocked(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return false;
        lock (Gate)
        {
            if (Entries.Count == 0)
                Load();
            return Entries.TryGetValue(gamePath, out var until) && Environment.TickCount64 < until;
        }
    }

    internal static void Mark(string gamePath) => Record(gamePath);

    internal static void Record(string gamePath, int minutes = 120)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return;
        lock (Gate)
        {
            Entries[gamePath] = Environment.TickCount64 + minutes * 60_000L;
            if (Entries.Count > 2048)
            {
                var now = Environment.TickCount64;
                var dead = new List<string>();
                foreach (var kv in Entries)
                {
                    if (kv.Value < now)
                        dead.Add(kv.Key);
                }
                foreach (var key in dead)
                    Entries.Remove(key);
            }
            TryPersist();
        }
    }

    internal static void Clear()
    {
        lock (Gate)
        {
            Entries.Clear();
            try
            {
                if (File.Exists(StorePath))
                    File.Delete(StorePath);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void Load()
    {
        try
        {
            if (!File.Exists(StorePath))
                return;
            var raw = File.ReadAllText(StorePath);
            var data = JsonSerializer.Deserialize<Dictionary<string, long>>(raw);
            if (data == null)
                return;
            Entries.Clear();
            foreach (var kv in data)
                Entries[kv.Key] = kv.Value;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-negative-load", ex);
        }
    }

    private static void TryPersist()
    {
        try
        {
            var dir = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(StorePath, JsonSerializer.Serialize(Entries));
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-negative-save", ex);
        }
    }
}
