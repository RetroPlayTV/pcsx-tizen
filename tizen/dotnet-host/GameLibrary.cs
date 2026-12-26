using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PcsxTizenTv;

internal readonly struct GameEntry
{
    internal GameEntry(
        string displayName,
        string path,
        string? coverUrl = null,
        string? serial = null,
        string? dataBinUrl = null,
        GameCoverServerMeta serverCover = default,
        PsxCatalogMeta catalog = default)
    {
        DisplayName = displayName;
        Path = path;
        CoverUrl = coverUrl;
        Serial = serial;
        DataBinUrl = dataBinUrl;
        ServerCover = serverCover;
        Catalog = catalog;
    }

    internal string DisplayName { get; }
    internal string Path { get; }
    internal string? CoverUrl { get; }
    internal string? Serial { get; }
    /// <summary>.bin/.img real no servidor (index.json), quando o FILE do .cue não bate.</summary>
    internal string? DataBinUrl { get; }
    internal GameCoverServerMeta ServerCover { get; }
    internal PsxCatalogMeta Catalog { get; }
}

internal static class GameLibrary
{
    private static readonly string[] Extensions =
    {
        ".cue", ".bin", ".img", ".iso", ".chd", ".pbp", ".exe", ".m3u",
    };

    private static readonly Dictionary<string, int> ExtRank = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cue"] = 0,
        [".chd"] = 1,
        [".pbp"] = 2,
        [".m3u"] = 3,
        [".bin"] = 4,
        [".img"] = 5,
        [".iso"] = 6,
        [".exe"] = 7,
    };

    internal static IReadOnlyList<GameEntry> Scan(string? dataGamesDir)
    {
        var best = new Dictionary<string, (string path, int rank, string label, string? cover, string? serial, string? dataBin, GameCoverServerMeta serverCover, PsxCatalogMeta catalog)>(StringComparer.OrdinalIgnoreCase);
        var mode = RomNetworkSettings.Mode;
        if (mode is RomSourceMode.Network or RomSourceMode.Mixed)
        {
            foreach (var e in RomHttpCatalog.FetchIfNeeded())
            {
                var label = NetworkTitleKey(e.DisplayName);
                var key = GameTitleKey(label);
                if (!best.TryGetValue(key, out var cur) || Prefer(e.Path, -1, cur.path, cur.rank))
                    best[key] = (e.Path, -1, e.DisplayName, e.CoverUrl, e.Serial, e.DataBinUrl, e.ServerCover, e.Catalog);
            }
            var mount = RomNetworkSettings.MountPath;
            if (!string.IsNullOrEmpty(mount) && Directory.Exists(mount))
                ScanRoot(best, mount, external: true);
        }

        if (mode == RomSourceMode.Network)
            return ToSortedList(best);

        foreach (var root in EnumerateRoots(dataGamesDir))
        {
            ScanRoot(best, root, ExternalStorageRoots.IsMountRoot(root));
        }

        return ToSortedList(best);
    }

    private static IReadOnlyList<GameEntry> ToSortedList(
        Dictionary<string, (string path, int rank, string label, string? cover, string? serial, string? dataBin, GameCoverServerMeta serverCover, PsxCatalogMeta catalog)> best) =>
        best.Values
            .OrderBy(v => v.label, StringComparer.OrdinalIgnoreCase)
            .Select(v => new GameEntry(v.label, v.path, v.cover, v.serial, v.dataBin, v.serverCover, v.catalog))
            .ToList();

    private static void ScanRoot(
        Dictionary<string, (string path, int rank, string label, string? cover, string? serial, string? dataBin, GameCoverServerMeta serverCover, PsxCatalogMeta catalog)> best,
        string root,
        bool external)
    {
        try
        {
            var option = external ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            foreach (var path in Directory.EnumerateFiles(root, "*", option))
            {
                var ext = Path.GetExtension(path);
                if (string.IsNullOrEmpty(ext))
                    continue;
                if (Array.FindIndex(Extensions, e => e.Equals(ext, StringComparison.OrdinalIgnoreCase)) < 0)
                    continue;

                var stem = Path.GetFileNameWithoutExtension(path);
                if (string.IsNullOrEmpty(stem))
                    continue;
                var rank = ExtRank.TryGetValue(ext, out var r) ? r : 99;
                var file = Path.GetFileName(path) ?? path;
                var label = external ? $"usb {file}" : file;
                var key = GameTitleKey(stem);
                if (!best.TryGetValue(key, out var cur) || Prefer(path, rank, cur.path, cur.rank))
                    best[key] = (path, rank, label, null, null, null, GameCoverServerMeta.None, PsxCatalogMeta.None);
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("scan-games", ex);
        }
    }

    private static string NetworkTitleKey(string displayName)
    {
        if (displayName.StartsWith("net ", StringComparison.OrdinalIgnoreCase))
            displayName = displayName[4..];
        return displayName.Trim();
    }

    /// <summary>Mesma regra que <c>serve-rom-index.py</c> (<c>_title_key</c>): um jogo por stem.</summary>
    internal static string GameTitleKey(string titleOrStem)
    {
        var s = string.Join(' ', titleOrStem.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        while (true)
        {
            var m = System.Text.RegularExpressions.Regex.Match(s, @"\s+\(\d+\)$");
            if (!m.Success)
                break;
            s = s[..m.Index];
        }
        return s;
    }

    private static bool Prefer(string path, int rank, string curPath, int curRank)
    {
        if (rank != curRank)
            return rank < curRank;
        return path.Length < curPath.Length;
    }

    private static IEnumerable<string> EnumerateRoots(string? dataGamesDir)
    {
        foreach (var ext in ExternalStorageRoots.MountRoots())
            yield return ext;
        if (!string.IsNullOrEmpty(dataGamesDir) && Directory.Exists(dataGamesDir))
            yield return dataGamesDir;
        var bundled = NativeCore.ResolveBundledGamesDir();
        if (!string.IsNullOrEmpty(bundled) && Directory.Exists(bundled))
            yield return bundled;
    }
}
