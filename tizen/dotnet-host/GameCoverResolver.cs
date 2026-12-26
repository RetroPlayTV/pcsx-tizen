using System;
using System.Collections.Generic;
using System.IO;

namespace PcsxTizenTv;

/// <summary>Local box art next to ROM (same folder or covers/).</summary>
internal static class GameCoverResolver
{
    private static readonly string[] ArtNames =
    {
        "", "-cover", "_cover", "-boxart", "_boxart", ".front", "-front",
    };

    private static readonly string[] ArtExts = { ".png", ".jpg", ".jpeg", ".webp" };

    private static readonly Dictionary<string, string?> Cache = new(StringComparer.OrdinalIgnoreCase);

    internal static string? Find(string romPath)
    {
        if (string.IsNullOrWhiteSpace(romPath))
            return null;
        if (romPath.Contains("://", StringComparison.Ordinal))
            return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(romPath, out var hit))
                return hit;
        }

        string? found = null;
        try
        {
            var dir = Path.GetDirectoryName(romPath);
            var stem = Path.GetFileNameWithoutExtension(romPath);
            if (!string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(stem))
            {
                found = ProbeStem(dir, stem);
                if (found == null)
                    found = ProbeStem(Path.Combine(dir, "covers"), stem);
                if (found == null)
                    found = ProbeStem(Path.Combine(dir, "boxart"), stem);
                if (found == null)
                    found = ProbeGeneric(dir);
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-resolve", ex);
        }

        lock (Cache)
            Cache[romPath] = found;
        return found;
    }

    internal static void ClearCache()
    {
        lock (Cache)
            Cache.Clear();
    }

    private static string? ProbeStem(string dir, string stem)
    {
        if (!Directory.Exists(dir))
            return null;
        foreach (var name in ArtNames)
        {
            foreach (var ext in ArtExts)
            {
                var path = Path.Combine(dir, stem + name + ext);
                if (File.Exists(path))
                    return path;
            }
        }

        foreach (var ext in ArtExts)
        {
            var path = Path.Combine(dir, "cover" + ext);
            if (File.Exists(path))
                return path;
        }

        return null;
    }

    private static string? ProbeGeneric(string dir)
    {
        foreach (var name in new[] { "front.png", "cover.png", "front.jpg", "cover.jpg", "boxart.png" })
        {
            var path = Path.Combine(dir, name);
            if (File.Exists(path))
                return path;
        }

        return null;
    }
}