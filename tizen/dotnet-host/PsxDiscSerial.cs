using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PcsxTizenTv;

/// <summary>ID do disco PS1 (ex. SLUS-01120) para capas locais (sidecar).</summary>
internal static class PsxDiscSerial
{
    private static readonly Regex FilenameSerial = new(
        @"\b(SLUS|SCUS|SLES|SLPS|SLPM|SCES|SLKA|SLED|SCED|SCPS|PCPX|PBPX)[-_]?(\d{3})[.\-_]?(\d{2})\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, string?> Cache = new(StringComparer.OrdinalIgnoreCase);

    internal static string? TryGetCoverSerial(GameEntry game) =>
        TryGetCoverSerial(game.Path, game.Serial, game.DataBinUrl);

    internal static string? TryGetCoverSerial(string romPath, string? catalogSerial = null, string? catalogDataBinUrl = null)
    {
        if (string.IsNullOrWhiteSpace(romPath))
            return null;

        var fromCatalog = NormalizeSerialStem(catalogSerial);
        if (fromCatalog != null)
        {
            HostDiag.Note("serial catalog " + fromCatalog);
            return fromCatalog;
        }

        lock (Cache)
        {
            if (Cache.TryGetValue(romPath, out var hit))
                return hit;
        }

        string? serial = null;
        try
        {
            serial = TryFromFilename(romPath)
                     ?? TryFromDiscImage(romPath, catalogDataBinUrl);
        }
        catch (Exception ex)
        {
            HostDiag.Fail("psx-serial", ex);
        }

        lock (Cache)
            Cache[romPath] = serial;
        if (serial != null)
            HostDiag.Note("serial " + serial + " <- " + Path.GetFileName(romPath));

        return serial;
    }

    internal static string? NormalizeSerialStem(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        text = text.Trim().ToUpperInvariant().Replace("_", "-").Replace(".", "");
        var m = Regex.Match(text, @"^([A-Z]{4})-?(\d{5})$");
        if (!m.Success)
            return null;
        return m.Groups[1].Value + "-" + m.Groups[2].Value;
    }

    internal static void ClearCache()
    {
        lock (Cache)
            Cache.Clear();
    }

    /// <summary>9 chars internos (SLUS01120) → stem SLUS-01120.</summary>
    internal static string ToCoverFileStem(string cdromId9)
    {
        if (cdromId9.Length != 9)
            return cdromId9;
        return cdromId9[..4].ToUpperInvariant() + "-" + cdromId9[4..].ToUpperInvariant();
    }

    private static string? TryFromFilename(string romPath)
    {
        var name = romPath;
        if (romPath.Contains("://", StringComparison.Ordinal))
            name = Path.GetFileName(new Uri(romPath).LocalPath);
        else
            name = Path.GetFileName(romPath);
        if (string.IsNullOrEmpty(name))
            return null;
        var m = FilenameSerial.Match(name);
        if (!m.Success)
            return null;
        var id = (m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value).ToUpperInvariant();
        return id.Length == 9 ? ToCoverFileStem(id) : null;
    }

    private static string? TryFromDiscImage(string romPath, string? catalogDataBinUrl = null)
    {
        if (!TryResolveBinBytes(romPath, catalogDataBinUrl, out var binBytes) || binBytes.Length < 4096)
            return null;
        var boot = FindBootExecutable(binBytes);
        if (boot != null)
        {
            var id = CdromIdFromBootName(boot);
            if (id != null)
                return ToCoverFileStem(id);
        }

        return TryFromBinPattern(binBytes);
    }

    private static string? TryFromBinPattern(byte[] data)
    {
        var text = Encoding.ASCII.GetString(data);
        var m = Regex.Match(
            text,
            @"\b(SLUS|SCUS|SLES|SLPS|SLPM|SCES|SLKA|SLED|SCED|SCPS)[-_](\d{3})[.\-_](\d{2})\b",
            RegexOptions.IgnoreCase);
        if (!m.Success)
            return null;
        var id = (m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value).ToUpperInvariant();
        return id.Length == 9 ? ToCoverFileStem(id) : null;
    }

    private static bool TryResolveBinBytes(string romPath, string? catalogDataBinUrl, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (RomNetMaterializer.IsNetworkPath(romPath))
            return TryFetchNetworkHead(romPath, catalogDataBinUrl, out bytes);
        var local = romPath;
        if (local.EndsWith(".cue", StringComparison.OrdinalIgnoreCase))
            local = ResolveLocalBinFromCue(local) ?? "";
        if (string.IsNullOrEmpty(local) || !File.Exists(local))
            return false;
        return TryReadFileHead(local, 16 * 1024 * 1024, out bytes);
    }

    private static string? ResolveLocalBinFromCue(string cuePath)
    {
        if (!File.Exists(cuePath))
            return null;
        var dir = Path.GetDirectoryName(cuePath);
        if (string.IsNullOrEmpty(dir))
            return null;
        var cueText = File.ReadAllText(cuePath);
        var binName = RomCueSheet.FirstDataBinFile(cueText);
        return string.IsNullOrEmpty(binName) ? null : Path.Combine(dir, binName);
    }

    private static bool TryFetchNetworkHead(string remoteCueUrl, string? catalogDataBinUrl, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        try
        {
            if (RomHttpCatalog.KnowsNoDataBin(remoteCueUrl) && string.IsNullOrEmpty(catalogDataBinUrl))
                return false;

            if (!string.IsNullOrEmpty(catalogDataBinUrl))
            {
                if (TryFetchRange(catalogDataBinUrl, 0, 16 * 1024 * 1024 - 1, out bytes)
                    || TryFetchFull(catalogDataBinUrl, 8 * 1024 * 1024, out bytes))
                    return true;
            }

            var cueBytes = FetchUrl(remoteCueUrl, 30000);
            if (cueBytes == null || cueBytes.Length == 0)
                return false;
            var cueText = Encoding.ASCII.GetString(cueBytes);
            var binName = RomCueSheet.FirstDataBinFile(cueText);

            var cacheDir = Path.Combine(RomNetworkSettings.CacheRoot, ShortId(remoteCueUrl));
            Directory.CreateDirectory(cacheDir);
            if (!string.IsNullOrEmpty(binName))
            {
                var localBin = Path.Combine(cacheDir, Path.GetFileName(binName));
                if (File.Exists(localBin) && TryReadFileHead(localBin, 16 * 1024 * 1024, out bytes))
                    return true;
            }

            foreach (var url in NetBinUrlResolver.CandidateUrls(remoteCueUrl, binName))
            {
                if (TryFetchRange(url, 0, 16 * 1024 * 1024 - 1, out bytes) && bytes.Length > 0)
                    return true;
            }

            foreach (var url in NetBinUrlResolver.CandidateUrls(remoteCueUrl, binName))
            {
                if (TryFetchFull(url, 8 * 1024 * 1024, out bytes) && bytes.Length > 0)
                    return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("psx-serial-net", ex);
            return false;
        }
    }

    private static bool TryReadFileHead(string path, int maxBytes, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        try
        {
            using var fs = File.OpenRead(path);
            var len = (int)Math.Min(maxBytes, fs.Length);
            bytes = new byte[len];
            var read = fs.Read(bytes, 0, len);
            if (read < bytes.Length)
                Array.Resize(ref bytes, read);
            return bytes.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryFetchRange(string url, int from, int to, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.AddRange(from, to);
            req.Timeout = 45000;
            req.ReadWriteTimeout = 45000;
            req.UserAgent = "PcsxTizenTv";
            using var resp = (HttpWebResponse)req.GetResponse();
            if ((int)resp.StatusCode != 206 && (int)resp.StatusCode != 200)
                return false;
            using var stream = resp.GetResponseStream();
            if (stream == null)
                return false;
            using var mem = new MemoryStream();
            stream.CopyTo(mem);
            bytes = mem.ToArray();
            return bytes.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryFetchFull(string url, int maxBytes, out byte[] bytes)
    {
        bytes = FetchUrl(url, 120000, maxBytes) ?? Array.Empty<byte>();
        return bytes.Length > 0;
    }

    private static byte[]? FetchUrl(string url, int timeoutMs, int maxBytes = 512 * 1024)
    {
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.UserAgent = "PcsxTizenTv";
            using var resp = (HttpWebResponse)req.GetResponse();
            using var stream = resp.GetResponseStream();
            if (stream == null)
                return null;
            using var mem = new MemoryStream();
            var buf = new byte[8192];
            var total = 0;
            int n;
            while ((n = stream.Read(buf, 0, buf.Length)) > 0)
            {
                total += n;
                if (total > maxBytes)
                    break;
                mem.Write(buf, 0, n);
            }

            return mem.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static string? FindBootExecutable(byte[] data)
    {
        var text = Encoding.ASCII.GetString(data);
        var idx = text.IndexOf("BOOT = cdrom", StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return null;
        var lineEnd = text.IndexOf('\n', idx);
        if (lineEnd < 0)
            lineEnd = Math.Min(idx + 200, text.Length);
        var line = text[idx..lineEnd];
        var pathIdx = line.IndexOf("cdrom", StringComparison.OrdinalIgnoreCase);
        if (pathIdx < 0)
            return null;
        pathIdx = line.IndexOf(':', pathIdx);
        if (pathIdx < 0)
            return null;
        var start = pathIdx + 1;
        while (start < line.Length && (line[start] == '\\' || line[start] == '/'))
            start++;
        var end = start;
        while (end < line.Length && line[end] != ';' && line[end] != '\r' && !char.IsWhiteSpace(line[end]))
            end++;
        if (end <= start)
            return null;
        return line[start..end];
    }

    private static string? CdromIdFromBootName(string bootName)
    {
        var sb = new StringBuilder(12);
        foreach (var ch in bootName)
        {
            if (ch == ';')
                break;
            if (char.IsLetterOrDigit(ch))
                sb.Append(char.ToUpperInvariant(ch));
        }

        if (sb.Length < 9)
            return null;
        return sb.ToString(0, 9);
    }

    private static string ShortId(string url)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(url));
        return BitConverter.ToString(hash, 0, 4).Replace("-", "").ToLowerInvariant();
    }
}