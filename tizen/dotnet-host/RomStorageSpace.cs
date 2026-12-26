using System;
using System.IO;
using System.Net.Http;
using System.Threading;

namespace PcsxTizenTv;

internal static class RomStorageSpace
{
    internal const long AutoMarginBytes = 150L * 1024 * 1024;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    internal static long GetAvailableBytes(string pathForVolume)
    {
        try
        {
            var root = Path.GetPathRoot(pathForVolume);
            if (string.IsNullOrEmpty(root))
                root = pathForVolume;
            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace : 0;
        }
        catch
        {
            return 0;
        }
    }

    internal static long GetEffectiveLimitBytes(string cacheRoot)
    {
        var cap = RomCacheSettings.Limit switch
        {
            RomCacheLimitMode.Mb512 => 512L * 1024 * 1024,
            RomCacheLimitMode.Mb1024 => 1024L * 1024 * 1024,
            RomCacheLimitMode.Mb2048 => 2048L * 1024 * 1024,
            RomCacheLimitMode.Mb4096 => 4096L * 1024 * 1024,
            RomCacheLimitMode.Unlimited => long.MaxValue / 4,
            _ => 1024L * 1024 * 1024,
        };

        if (RomCacheSettings.Limit != RomCacheLimitMode.Auto)
            return cap;

        var free = GetAvailableBytes(cacheRoot);
        if (free <= 0)
            return Math.Min(cap, 1024L * 1024 * 1024);

        var auto = Math.Max(512L * 1024 * 1024, free - AutoMarginBytes);
        return Math.Min(cap, auto);
    }

    internal static long EstimateNetworkRomBytes(string remoteUrl, string? dataBinUrl, CancellationToken cancellation)
    {
        if (!RomNetMaterializer.IsNetworkPath(remoteUrl))
            return 0;
        var name = Path.GetFileName(new Uri(remoteUrl).LocalPath);
        long total = 0;
        if (name.EndsWith(".chd", StringComparison.OrdinalIgnoreCase))
            return TryContentLength(remoteUrl, cancellation);

        if (!name.EndsWith(".cue", StringComparison.OrdinalIgnoreCase))
            return TryContentLength(remoteUrl, cancellation);

        total += TryContentLength(remoteUrl, cancellation);
        total += 128L * 1024 * 1024;
        if (!string.IsNullOrEmpty(dataBinUrl))
            total += TryContentLength(dataBinUrl, cancellation);
        return Math.Max(total, 200L * 1024 * 1024);
    }

    internal static long TryContentLength(string url, CancellationToken cancellation)
    {
        try
        {
            cancellation.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            using var head = new HttpRequestMessage(HttpMethod.Head, url);
            using var response = Http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .GetAwaiter().GetResult();
            if (response.Content.Headers.ContentLength is > 0)
                return response.Content.Headers.ContentLength.Value;
        }
        catch
        {
            /* fallback */
        }

        return 0;
    }

    internal static string FormatMegabytes(long bytes)
    {
        if (bytes <= 0)
            return "?";
        return $"{bytes / (1024.0 * 1024.0):0.0} MB";
    }
}