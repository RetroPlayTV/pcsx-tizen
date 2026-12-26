using System;
using System.Collections.Generic;
using System.IO;

namespace PcsxTizenTv;

/// <summary>URLs de .bin/.img ao lado do .cue na rede (evita 404 por encoding/nome no FILE).</summary>
internal static class NetBinUrlResolver
{
    internal static IEnumerable<string> CandidateUrls(string cueUrl, string? binNameFromCue)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var url in Enumerate(cueUrl, binNameFromCue))
        {
            if (!string.IsNullOrEmpty(url) && seen.Add(url))
                yield return url;
        }
    }

    internal static string? FirstReachable(string cueUrl, string? binNameFromCue, Func<string, bool> probe)
    {
        foreach (var url in CandidateUrls(cueUrl, binNameFromCue))
        {
            if (probe(url))
                return url;
        }

        return null;
    }

    private static IEnumerable<string> Enumerate(string cueUrl, string? binNameFromCue)
    {
        var fromIndex = RomHttpCatalog.TryGetDataBinUrl(cueUrl);
        if (!string.IsNullOrEmpty(fromIndex))
            yield return fromIndex!;

        if (!string.IsNullOrWhiteSpace(binNameFromCue))
        {
            yield return Combine(cueUrl, binNameFromCue);
            foreach (var alt in FilenameVariants(binNameFromCue))
                yield return Combine(cueUrl, alt);
        }

        if (RomHttpCatalog.KnowsNoDataBin(cueUrl))
            yield break;

        var stem = Path.GetFileNameWithoutExtension(LocalName(cueUrl));
        if (!string.IsNullOrEmpty(stem))
        {
            yield return Combine(cueUrl, stem + ".bin");
            yield return Combine(cueUrl, stem + ".BIN");
            yield return Combine(cueUrl, stem + ".img");
            yield return Combine(cueUrl, stem + ".IMG");
        }
    }

    private static IEnumerable<string> FilenameVariants(string binName)
    {
        yield return binName;
        var fileOnly = Path.GetFileName(binName.Replace('\\', '/'));
        if (!string.Equals(fileOnly, binName, StringComparison.Ordinal))
            yield return fileOnly;
    }

    internal static string Combine(string cueUrl, string fileName)
    {
        fileName = fileName.Replace('\\', '/');
        if (fileName.Contains("://", StringComparison.Ordinal))
            return fileName;

        var slash = cueUrl.LastIndexOf('/');
        if (slash < 0)
            return Uri.EscapeDataString(fileName);

        var baseDir = cueUrl[..(slash + 1)];
        if (fileName.Contains('/'))
        {
            var parts = fileName.Split('/', StringSplitOptions.RemoveEmptyEntries);
            return baseDir + string.Join("/", Array.ConvertAll(parts, Uri.EscapeDataString));
        }

        return baseDir + Uri.EscapeDataString(fileName);
    }

    private static string LocalName(string url)
    {
        try
        {
            return Path.GetFileName(new Uri(url).LocalPath);
        }
        catch
        {
            return Path.GetFileName(url);
        }
    }
}
