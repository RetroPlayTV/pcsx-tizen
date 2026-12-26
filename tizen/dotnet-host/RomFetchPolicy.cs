using System;
using System.IO;
using System.Net.Http;
using System.Threading;

namespace PcsxTizenTv;

/// <summary>TV só fala com o mesmo host/porta que <see cref="RomNetworkSettings.BaseUrl"/>.</summary>
internal static class RomFetchPolicy
{
    internal const int MaxCoverBytes = 16 * 1024 * 1024;

    private static readonly HttpClient Http = new()
    {
        MaxResponseContentBufferSize = MaxCoverBytes,
    };

    private static Uri? ServerAuthority()
    {
        var baseUrl = RomNetworkSettings.BaseUrl;
        if (string.IsNullOrWhiteSpace(baseUrl))
            return null;
        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
            return null;
        if (uri.Scheme is not ("http" or "https"))
            return null;
        return uri;
    }

    internal static bool TryNormalize(string urlOrRelative, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(urlOrRelative))
            return false;
        var raw = urlOrRelative.Trim();
        if (!raw.Contains("://", StringComparison.Ordinal))
        {
            var authority = ServerAuthority();
            if (authority == null)
                return false;
            var basePath = authority.AbsoluteUri.TrimEnd('/');
            var rel = raw.TrimStart('/');
            if (!Uri.TryCreate(basePath + "/" + rel, UriKind.Absolute, out uri))
                return false;
        }
        else if (!Uri.TryCreate(raw, UriKind.Absolute, out uri))
        {
            return false;
        }

        if (uri.Scheme is not ("http" or "https"))
            return false;
        var server = ServerAuthority();
        if (server == null)
            return false;
        if (!SameAuthority(server, uri))
        {
            HostDiag.NoteOnce("fetch-policy-host", "URL rejeitada (host): " + uri.Host);
            return false;
        }

        return true;
    }

    internal static bool IsAllowedAbsolute(string url) =>
        TryNormalize(url, out _);

    private static bool SameAuthority(Uri server, Uri candidate) =>
        string.Equals(server.Scheme, candidate.Scheme, StringComparison.OrdinalIgnoreCase) &&
        server.Port == candidate.Port &&
        string.Equals(server.Host, candidate.Host, StringComparison.OrdinalIgnoreCase);

    internal static byte[]? GetBytes(string urlOrRelative, int timeoutMs, int maxBytes, bool validateCoverImage)
    {
        if (!TryNormalize(urlOrRelative, out var uri))
        {
            HostDiag.NoteOnce("fetch-policy", "URL inválida: " + Short(urlOrRelative));
            return null;
        }

        try
        {
            using var cancel = new CancellationTokenSource(Math.Clamp(timeoutMs, 3_000, 120_000));
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            req.Headers.UserAgent.ParseAdd("PcsxTizenTv/0.2");
            using var resp = Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancel.Token)
                .GetAwaiter().GetResult();
            if (resp.RequestMessage?.RequestUri is { } finalUri &&
                !SameAuthority(ServerAuthority()!, finalUri))
            {
                HostDiag.NoteOnce("fetch-policy-redirect", "redirect externo bloqueado → " + finalUri.Host);
                return null;
            }

            if (!resp.IsSuccessStatusCode)
                return null;
            var len = resp.Content.Headers.ContentLength;
            if (len.HasValue && (len.Value <= 0 || len.Value > maxBytes))
                return null;
            var data = resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            if (data.Length == 0 || data.Length > maxBytes)
                return null;
            if (validateCoverImage && !LooksLikeImage(data))
                return null;
            if (validateCoverImage && !CoverArtRaster.CanDecode(data))
                return null;
            return data;
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("fetch-policy-http", ex);
            return null;
        }
    }

    internal static string GetString(string urlOrRelative, int timeoutMs)
    {
        var data = GetBytes(urlOrRelative, timeoutMs, 8 * 1024 * 1024, validateCoverImage: false)
                   ?? throw new IOException("Pedido bloqueado ou indisponível.");
        return System.Text.Encoding.UTF8.GetString(data);
    }

    private static bool LooksLikeImage(byte[] data)
    {
        if (data.Length < 12)
            return false;
        if (data[0] == 0x89 && data[1] == 0x50)
            return true;
        if (data[0] == 0xFF && data[1] == 0xD8)
            return true;
        return data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F'
               && data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P';
    }

    private static string Short(string url) =>
        url.Length <= 64 ? url : url[..48] + "…";
}
