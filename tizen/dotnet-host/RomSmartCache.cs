using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PcsxTizenTv;

/// <summary>PCSX TV Smart Cache — índice LRU em net-cache.</summary>
internal static class RomSmartCache
{
    private static readonly object Gate = new();
    private static readonly Regex IdPattern = new("^[0-9a-f]{8}$", RegexOptions.Compiled);
    private static string _indexPath = "";

    internal sealed class CacheEntry
    {
        public string Id { get; set; } = "";
        public string Url { get; set; } = "";
        public string? Title { get; set; }
        public long Bytes { get; set; }
        public long LastUsedUtc { get; set; }
        public bool Complete { get; set; }
        public string Format { get; set; } = "cue";
    }

    private sealed class IndexFile
    {
        public int Version { get; set; } = 1;
        public List<CacheEntry> Entries { get; set; } = new();
    }

    internal static void Configure(string cacheRoot)
    {
        _indexPath = Path.Combine(cacheRoot, "smart-cache-index.json");
    }

    internal static long GetTotalBytes()
    {
        lock (Gate)
        {
            RefreshIndexUnlocked();
            return SumUsedBytesUnlocked();
        }
    }

    /// <summary>Uso em disco (completos + .part).</summary>
    internal static (long complete, long partial) GetUsageBreakdown()
    {
        lock (Gate)
        {
            RefreshIndexUnlocked();
            long complete = 0;
            long partial = 0;
            foreach (var e in _file.Entries)
            {
                if (e.Bytes <= 0)
                    continue;
                if (e.Complete)
                    complete += e.Bytes;
                else
                    partial += e.Bytes;
            }

            return (complete, partial);
        }
    }

    internal static long GetLimitBytes(string cacheRoot) => RomStorageSpace.GetEffectiveLimitBytes(cacheRoot);

    internal static IReadOnlyList<CacheEntry> ListEntries()
    {
        lock (Gate)
        {
            RefreshIndexUnlocked();
            return _file.Entries
                .OrderByDescending(e => e.LastUsedUtc)
                .ToList();
        }
    }

    internal static void Touch(string id, string url, string? title, long bytes, bool complete, string format)
    {
        if (string.IsNullOrEmpty(id))
            return;
        lock (Gate)
        {
            LoadUnlocked();
            var e = _file.Entries.FirstOrDefault(x => x.Id == id);
            if (e == null)
            {
                e = new CacheEntry { Id = id, Url = url };
                _file.Entries.Add(e);
            }

            e.Url = url;
            if (!string.IsNullOrEmpty(title))
                e.Title = title;
            if (bytes > 0)
                e.Bytes = bytes;
            e.Complete = complete;
            e.Format = format;
            e.LastUsedUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SaveUnlocked();
        }
    }

    internal static bool EnsureSpaceFor(string cacheRoot, long bytesNeeded, string keepId, out string note)
    {
        note = "";
        if (bytesNeeded <= 0)
            return true;

        lock (Gate)
        {
            Configure(cacheRoot);
            RefreshIndexUnlocked();
            var limit = GetLimitBytes(cacheRoot);
            var used = SumUsedBytesUnlocked();
            if (used + bytesNeeded <= limit)
                return true;

            if (!RomCacheSettings.LruEnabled)
            {
                note = UiLocale.Pick(
                    $"Sem espaço no Smart Cache (precisa {RomStorageSpace.FormatMegabytes(bytesNeeded)}, livre {RomStorageSpace.FormatMegabytes(Math.Max(0, limit - used))}).",
                    $"No Smart Cache space (need {RomStorageSpace.FormatMegabytes(bytesNeeded)}, free {RomStorageSpace.FormatMegabytes(Math.Max(0, limit - used))}).",
                    $"Sin espacio en Smart Cache.");
                return false;
            }

            EvictUntilSpaceUnlocked(cacheRoot, keepId, ref used, bytesNeeded, limitOrTarget: limit,
                incompleteFirst: true, targetMode: false);

            used = SumUsedBytesUnlocked();
            if (used + bytesNeeded <= limit)
                return true;

            note = UiLocale.Pick(
                "Smart Cache cheio mesmo após LRU. Libertar espaço ou aumentar limite.",
                "Smart Cache full after LRU. Free space or raise the limit.",
                "Smart Cache lleno.");
            return false;
        }
    }

    internal static bool EvictToHalf(string cacheRoot)
    {
        lock (Gate)
        {
            Configure(cacheRoot);
            RefreshIndexUnlocked();
            var limit = GetLimitBytes(cacheRoot);
            var target = limit / 2;
            var used = SumUsedBytesUnlocked();
            if (used <= target)
                return true;
            EvictUntilSpaceUnlocked(cacheRoot, keepId: "", ref used, bytesNeeded: 0, limitOrTarget: target,
                incompleteFirst: true, targetMode: true);

            return true;
        }
    }

    internal static int PruneStalePartials(string cacheRoot, TimeSpan maxAge, string? exceptId = null)
    {
        lock (Gate)
        {
            Configure(cacheRoot);
            RefreshIndexUnlocked();
            var cutoff = DateTimeOffset.UtcNow - maxAge;
            var pruned = 0;
            foreach (var e in _file.Entries.Where(x => !x.Complete).OrderBy(x => x.LastUsedUtc).ToList())
            {
                if (!string.IsNullOrEmpty(exceptId) &&
                    string.Equals(e.Id, exceptId, StringComparison.Ordinal))
                    continue;
                var dir = Path.Combine(cacheRoot, e.Id);
                if (!Directory.Exists(dir))
                    continue;
                if (!IsStalePartial(dir, cutoff))
                    continue;
                if (TryDeleteEntryUnlocked(cacheRoot, e))
                    pruned++;
            }

            return pruned;
        }
    }

    /// <summary>Remove transferências interrompidas (não recentes).</summary>
    internal static int PruneAllIncomplete(string cacheRoot, string? exceptId = null)
    {
        lock (Gate)
        {
            Configure(cacheRoot);
            RefreshIndexUnlocked();
            var pruned = 0;
            foreach (var e in _file.Entries.Where(x => !x.Complete).ToList())
            {
                if (!string.IsNullOrEmpty(exceptId) &&
                    string.Equals(e.Id, exceptId, StringComparison.Ordinal))
                    continue;
                if (TryDeleteEntryUnlocked(cacheRoot, e))
                    pruned++;
            }

            return pruned;
        }
    }

    internal static void MaintainOnStartup(string cacheRoot)
    {
        try
        {
            Configure(cacheRoot);
            var pruned = PruneStalePartials(cacheRoot, TimeSpan.FromDays(7));
            if (pruned > 0)
                HostDiag.Note("smart-cache prune startup=" + pruned);
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("smart-cache-maintain", ex);
        }
    }

    internal static long MeasureDirectory(string dir)
    {
        if (!Directory.Exists(dir))
            return 0;
        long sum = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { sum += new FileInfo(f).Length; } catch { /* ok */ }
            }
        }
        catch
        {
            /* ok */
        }

        return sum;
    }

    private static IndexFile _file = new();

    private static void LoadUnlocked()
    {
        if (string.IsNullOrEmpty(_indexPath) || !File.Exists(_indexPath))
        {
            _file = new IndexFile();
            return;
        }

        try
        {
            var json = File.ReadAllText(_indexPath);
            _file = JsonSerializer.Deserialize<IndexFile>(json) ?? new IndexFile();
        }
        catch
        {
            _file = new IndexFile();
        }
    }

    private static void SaveUnlocked()
    {
        if (string.IsNullOrEmpty(_indexPath))
            return;
        try
        {
            var dir = Path.GetDirectoryName(_indexPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(_file, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_indexPath, json);
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("smart-cache-index", ex);
        }
    }

    private static void RefreshIndexUnlocked()
    {
        LoadUnlocked();
        if (string.IsNullOrEmpty(_indexPath))
            return;
        var root = Path.GetDirectoryName(_indexPath);
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            return;

        foreach (var sub in Directory.GetDirectories(root))
        {
            var id = Path.GetFileName(sub);
            if (!IdPattern.IsMatch(id))
                continue;
            var bytes = MeasureDirectory(sub);
            var e = _file.Entries.FirstOrDefault(x => x.Id == id);
            if (e == null && bytes > 0)
            {
                e = new CacheEntry { Id = id, Bytes = bytes, LastUsedUtc = 0, Complete = HasCompleteMarker(sub) };
                _file.Entries.Add(e);
            }
            else if (e != null)
            {
                if (bytes > 0)
                    e.Bytes = bytes;
                e.Complete = HasCompleteMarker(sub);
            }
        }

        SaveUnlocked();
    }

    private static bool HasCompleteMarker(string dir)
    {
        try
        {
            foreach (var f in Directory.GetFiles(dir))
            {
                var n = Path.GetFileName(f);
                if (n.EndsWith(".complete-v2", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch { /* ok */ }

        return false;
    }

    private static long SumUsedBytesUnlocked() => _file.Entries.Sum(e => Math.Max(0, e.Bytes));

    private static void EvictUntilSpaceUnlocked(string cacheRoot, string keepId, ref long used, long bytesNeeded,
        long limitOrTarget, bool incompleteFirst, bool targetMode)
    {
        IEnumerable<CacheEntry> Victims(bool complete) =>
            _file.Entries
                .Where(e => e.Complete == complete && !string.Equals(e.Id, keepId, StringComparison.Ordinal))
                .OrderBy(e => e.LastUsedUtc);

        var passes = incompleteFirst ? new[] { false, true, false } : new[] { true };
        var done = false;
        foreach (var completeFlag in passes)
        {
            if (done)
                break;
            foreach (var victim in Victims(completeFlag))
            {
                if (targetMode && used <= limitOrTarget)
                {
                    done = true;
                    break;
                }

                if (!targetMode && used + bytesNeeded <= limitOrTarget)
                {
                    done = true;
                    break;
                }

                if (!TryDeleteEntryUnlocked(cacheRoot, victim))
                    continue;
                used -= victim.Bytes;
            }
        }
    }

    private static bool IsStalePartial(string dir, DateTimeOffset cutoff)
    {
        try
        {
            var newest = DateTime.MinValue;
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                var t = File.GetLastWriteTimeUtc(f);
                if (t > newest)
                    newest = t;
            }

            if (newest == DateTime.MinValue)
                return true;
            return newest < cutoff.UtcDateTime;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryDeleteEntryUnlocked(string cacheRoot, CacheEntry victim)
    {
        try
        {
            var dir = Path.Combine(cacheRoot, victim.Id);
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
            _file.Entries.Remove(victim);
            SaveUnlocked();
            HostDiag.Note("smart-cache evict " + victim.Id);
            return true;
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("smart-cache-evict", ex);
            return false;
        }
    }

    /// <summary>Testes: injeta raiz temporária.</summary>
    internal static void ResetForTests(string cacheRoot)
    {
        lock (Gate)
        {
            Configure(cacheRoot);
            Directory.CreateDirectory(cacheRoot);
            _file = new IndexFile();
            SaveUnlocked();
        }
    }

    internal static void InsertEntryForTests(CacheEntry entry)
    {
        lock (Gate)
        {
            LoadUnlocked();
            _file.Entries.Add(entry);
            SaveUnlocked();
        }
    }
}