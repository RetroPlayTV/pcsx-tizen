using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Linq;

namespace PcsxTizenTv;

/// <summary>Baixa ROM (CUE/CHD) para PCSX TV Smart Cache antes do retro_load_game.</summary>
internal static class RomNetMaterializer
{
    /// <summary>HEAD/Range probe — curto.</summary>
    private static readonly HttpClient HttpProbe = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Download de faixas grandes; 8 min cortava ~500 MB em rede lenta.</summary>
    private static readonly HttpClient HttpDownload = new() { Timeout = TimeSpan.FromMinutes(90) };

    private static readonly TimeSpan DownloadDeadline = TimeSpan.FromMinutes(45);

    internal static string IdForUrl(string url) => ShortId(url);

    internal static bool IsChdUrl(string path)
    {
        if (!IsNetworkPath(path))
            return path.EndsWith(".chd", StringComparison.OrdinalIgnoreCase);
        return Path.GetFileName(new Uri(path).LocalPath)
            .EndsWith(".chd", StringComparison.OrdinalIgnoreCase);
    }

    internal static string? FindCachedArt(string remoteCueUrl)
    {
        if (!IsNetworkPath(remoteCueUrl))
            return null;
        try
        {
            var id = ShortId(remoteCueUrl);
            var dir = Path.Combine(RomNetworkSettings.CacheRoot, id);
            if (!Directory.Exists(dir))
                return null;
            var cueName = Path.GetFileName(new Uri(remoteCueUrl).LocalPath);
            var stem = Path.GetFileNameWithoutExtension(cueName);
            foreach (var name in new[] { stem, "front", "cover" })
            {
                foreach (var ext in new[] { "png", "jpg", "jpeg", "webp" })
                {
                    var path = Path.Combine(dir, name + "." + ext);
                    if (File.Exists(path) && new FileInfo(path).Length > 256)
                        return path;
                }
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("net-cover-local", ex);
        }

        return null;
    }

    internal static bool IsNetworkPath(string path) =>
        path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    internal static bool TryPrepare(string remoteUrl, out string localCuePath, out string note,
        CancellationToken cancellation = default, string? dataBinUrl = null)
    {
        localCuePath = "";
        note = "";
        if (!IsNetworkPath(remoteUrl))
        {
            localCuePath = remoteUrl;
            return File.Exists(localCuePath);
        }

        if (string.IsNullOrEmpty(dataBinUrl) && RomHttpCatalog.KnowsNoDataBin(remoteUrl))
        {
            note = UiStrings.MissingBinShort;
            return false;
        }

        try
        {
            var root = RomNetworkSettings.CacheRoot;
            var id = ShortId(remoteUrl);
            var dir = Path.Combine(root, id);
            Directory.CreateDirectory(dir);
            var name = SafeName(new Uri(remoteUrl).LocalPath);
            var local = Path.Combine(dir, name);
            var marker = local + ".complete-v2";
            var isChd = name.EndsWith(".chd", StringComparison.OrdinalIgnoreCase);
            var isCue = name.EndsWith(".cue", StringComparison.OrdinalIgnoreCase);

            if (File.Exists(marker) && File.Exists(local) && new FileInfo(local).Length > 0)
            {
                if (isChd || !isCue || CueComplete(dir, local))
                {
                    localCuePath = local;
                    note = "cache";
                    RomSmartCache.Touch(id, remoteUrl, name, RomSmartCache.MeasureDirectory(dir), true,
                        isChd ? "chd" : "cue");
                    return true;
                }
            }

            if (File.Exists(marker))
                File.Delete(marker);

            var need = RomStorageSpace.EstimateNetworkRomBytes(remoteUrl, dataBinUrl, cancellation);
            var reserve = Math.Max(need, 8L * 1024 * 1024);
            if (reserve <= 0)
                reserve = 200L * 1024 * 1024;
            if (!RomSmartCache.EnsureSpaceFor(root, reserve, id, out var spaceNote))
            {
                if (RomCacheSettings.LruEnabled)
                {
                    RomSmartCache.EvictToHalf(root);
                    RomSmartCache.EnsureSpaceFor(root, reserve, id, out spaceNote);
                }

                if (!RomCacheSettings.LruEnabled)
                {
                    note = string.IsNullOrEmpty(spaceNote)
                        ? "Smart Cache sem espaço (ative LRU ou aumente o limite)."
                        : spaceNote;
                    return false;
                }

                HostDiag.Note("smart-cache soft-fail: " + spaceNote + " — download na mesma");
            }

            RomNetDownloadProgress.Reset();
            if (isChd)
            {
                if (!Download(remoteUrl, local, cancellation, long.MaxValue))
                    throw new IOException("Não foi possível baixar o CHD.");
                File.WriteAllText(marker, "chd");
                localCuePath = local;
                note = "ok";
                RomSmartCache.Touch(id, remoteUrl, name, RomSmartCache.MeasureDirectory(dir), true, "chd");
                return true;
            }

            if (!Download(remoteUrl, local, cancellation, isCue ? 1024 * 1024 : long.MaxValue))
                throw new IOException("Não foi possível baixar o jogo.");
            if (isCue)
            {
                var text = File.ReadAllText(local);
                var files = RomCueSheet.DataBinFileNames(text).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (files.Count == 0)
                    throw new InvalidDataException("CUE sem arquivos FILE válidos.");
                var dataName = RomCueSheet.FirstDataBinFile(text);
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var safe = SafeName(file);
                    if (!used.Add(safe))
                        throw new InvalidDataException("CUE com nomes de faixa repetidos.");
                    var target = Path.Combine(dir, safe);
                    if (string.Equals(target, local, StringComparison.OrdinalIgnoreCase)
                        || safe.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Nome de faixa conflitante.");
                    var candidates = new List<string>();
                    if (string.Equals(file, dataName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrEmpty(dataBinUrl))
                            candidates.Add(dataBinUrl);
                        candidates.AddRange(NetBinUrlResolver.CandidateUrls(remoteUrl, file));
                    }

                    candidates.Add(NetBinUrlResolver.Combine(remoteUrl, file));
                    if (safe != file)
                        candidates.Add(NetBinUrlResolver.Combine(remoteUrl, safe));
                    var distinct = candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    var picked = ResolveBinUrl(distinct, remoteUrl, dataBinUrl, cancellation);
                    if (picked == null || !Download(picked, target, cancellation, long.MaxValue))
                        throw new IOException("Faixa ausente: " + safe);
                    text = text.Replace("\"" + file + "\"", "\"" + safe + "\"");
                }

                text = RomCueSheet.OmitAudioOnlyFiles(text);
                File.WriteAllText(local, text, new UTF8Encoding(false));
            }

            cancellation.ThrowIfCancellationRequested();
            File.WriteAllText(marker, "ok");
            localCuePath = local;
            note = "ok";
            RomSmartCache.Touch(id, remoteUrl, name, RomSmartCache.MeasureDirectory(dir), true, isCue ? "cue" : "file");
            return true;
        }
        catch (OperationCanceledException)
        {
            note = "Cancelado";
            return false;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("net-materialize", ex);
            note = ex.Message;
            if (ex is IOException && note.Contains("baixar", StringComparison.OrdinalIgnoreCase))
            {
                note += UiLocale.Pick(
                    " (possível tempo limite ou rede; reinicie o jogo para retomar.)",
                    " (possible timeout or network; launch the game again to resume.)",
                    " (posible tiempo límite; vuelva a iniciar el juego para reanudar.)");
            }

            return false;
        }
    }

    private static bool CueComplete(string dir, string cuePath)
    {
        try
        {
            var text = File.ReadAllText(cuePath);
            return RomCueSheet.DataBinFileNames(text).All(n =>
                File.Exists(Path.Combine(dir, SafeName(n))) &&
                new FileInfo(Path.Combine(dir, SafeName(n))).Length > 0);
        }
        catch
        {
            return false;
        }
    }

    private static string SafeName(string name)
    {
        var value = Path.GetFileName(name.Replace('\\', '/'));
        if (string.IsNullOrEmpty(value) || value == "." || value == ".." || value.Contains('\0'))
            throw new InvalidDataException("Nome de arquivo inválido.");
        return value;
    }

    private static string? ResolveBinUrl(IReadOnlyList<string> urls, string cueUrl, string? dataBinUrl,
        CancellationToken cancellation)
    {
        if (urls.Count == 0)
            return null;
        if (urls.Count == 1)
            return urls[0];

        foreach (var url in urls)
        {
            if (IsTrustedBinUrl(url, dataBinUrl, cueUrl))
                return url;
        }

        return PickReachableUrl(urls, cancellation);
    }

    private static bool IsTrustedBinUrl(string url, string? dataBinUrl, string cueUrl)
    {
        if (!string.IsNullOrEmpty(dataBinUrl) &&
            string.Equals(url, dataBinUrl, StringComparison.OrdinalIgnoreCase))
            return true;
        var catalog = RomHttpCatalog.TryGetDataBinUrl(cueUrl);
        return !string.IsNullOrEmpty(catalog) &&
               string.Equals(url, catalog, StringComparison.OrdinalIgnoreCase);
    }

    private static string? PickReachableUrl(IEnumerable<string> urls, CancellationToken cancellation)
    {
        foreach (var url in urls)
        {
            cancellation.ThrowIfCancellationRequested();
            if (ProbeReachable(url, cancellation))
                return url;
        }

        return null;
    }

    private static bool ProbeReachable(string url, CancellationToken cancellation)
    {
        if (!IsNetworkPath(url) || !RomFetchPolicy.IsAllowedAbsolute(url))
            return false;
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new RangeHeaderValue(0, 0);
            using var response = HttpProbe.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .GetAwaiter().GetResult();
            if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.PartialContent)
                return true;
        }
        catch
        {
            /* try HEAD */
        }

        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            using var head = new HttpRequestMessage(HttpMethod.Head, url);
            using var response = HttpProbe.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .GetAwaiter().GetResult();
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    internal static bool Download(string url, string destination, CancellationToken cancellation, long maxBytes)
    {
        var temp = destination + ".part";
        var completed = false;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (!IsNetworkPath(url) || !RomFetchPolicy.IsAllowedAbsolute(url))
                return false;

            long existing = 0;
            if (RomCacheSettings.ResumeEnabled && File.Exists(temp))
                existing = new FileInfo(temp).Length;

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(DownloadDeadline);

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (existing > 0)
                req.Headers.Range = new RangeHeaderValue(existing, null);

            using var response = HttpDownload.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .GetAwaiter().GetResult();

            if (existing > 0 && response.StatusCode == HttpStatusCode.OK)
            {
                existing = 0;
                try { File.Delete(temp); } catch { /* ok */ }
            }

            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.PartialContent)
                return false;

            var startBytes = existing > 0 && response.StatusCode == HttpStatusCode.PartialContent ? existing : 0;
            var expected = response.Content.Headers.ContentLength;
            if (expected.HasValue && startBytes == 0 && (expected.Value <= 0 || expected.Value > maxBytes))
                return false;

            RomNetDownloadProgress.BeginFile(Path.GetFileName(destination),
                expected.HasValue ? expected.Value + startBytes : null);

            return StreamToFile(response, destination, temp, ref completed, maxBytes, startBytes, deadline.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            HostDiag.NoteOnce("rom-http-deadline", "download tempo limite (" + (int)DownloadDeadline.TotalMinutes + " min)");
            return false;
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("rom-http", ex);
            return false;
        }
        finally
        {
            if (completed)
            {
                try
                {
                    if (File.Exists(temp))
                        File.Delete(temp);
                }
                catch
                {
                    /* ok */
                }
            }
        }
    }

    private static bool StreamToFile(HttpResponseMessage response, string destination, string temp,
        ref bool completed, long maxBytes, long startBytes, CancellationToken token)
    {
        var expected = response.Content.Headers.ContentLength;
        using var input = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
        long total = startBytes;
        var mode = startBytes > 0 ? FileMode.Append : FileMode.Create;
        using (var output = new FileStream(temp, mode, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[256 * 1024];
            while (true)
            {
                var n = input.ReadAsync(buffer, 0, buffer.Length, token).GetAwaiter().GetResult();
                if (n == 0)
                    break;
                total += n;
                if (total > maxBytes)
                    throw new IOException("Arquivo excede o limite.");
                output.Write(buffer, 0, n);
                RomNetDownloadProgress.AddBytes(n);
            }
        }

        if (total == 0)
            return false;
        if (expected.HasValue && startBytes == 0 && expected.Value != total)
            return false;
        if (startBytes > 0 && expected.HasValue && expected.Value + startBytes != total)
            return false;

        File.Move(temp, destination, true);
        completed = true;
        return true;
    }

    private static string ShortId(string url)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(url));
        return BitConverter.ToString(hash, 0, 4).Replace("-", "").ToLowerInvariant();
    }
}
