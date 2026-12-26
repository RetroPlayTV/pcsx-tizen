using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using System.Threading;

namespace PcsxTizenTv;

/// <summary>Cache e fetch opcional de <c>/api/psx/game</c> quando o index vem sem detalhe.</summary>
internal static class PsxCatalogClient
{
    private static readonly ConcurrentDictionary<string, PsxCatalogMeta> Cache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> InFlight = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    internal static PsxCatalogMeta Resolve(GameEntry entry)
    {
        var meta = entry.Catalog;
        if (!string.IsNullOrWhiteSpace(entry.Serial) &&
            Cache.TryGetValue(entry.Serial!, out var enriched))
            return meta.Merge(enriched);
        return meta;
    }

    internal static void Prefetch(GameEntry entry, Action? onDone)
    {
        var merged = Resolve(entry);
        if (merged.HasRichDetail)
            return;
        var serial = entry.Serial?.Trim();
        if (string.IsNullOrEmpty(serial))
            return;
        if (!RomNetworkSettings.NetworkEnabled)
            return;
        // Prefer LAN (index host); VPS fallback when PC index has cover_media_base only.
        var baseUrl = RomNetworkSettings.BaseUrl;
        if (string.IsNullOrEmpty(baseUrl))
            baseUrl = RomHttpCatalog.PsxApiBaseUrl ?? "";
        if (string.IsNullOrEmpty(baseUrl))
            return;
        if (!InFlight.TryAdd(serial, 0))
            return;

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                var url = baseUrl.TrimEnd('/') + "/api/psx/game?serial=" +
                          Uri.EscapeDataString(serial);
                if (!RomFetchPolicy.IsAllowedAbsolute(url))
                    return;
                var json = Http.GetStringAsync(url).GetAwaiter().GetResult();
                using var doc = JsonDocument.Parse(json);
                var parsed = PsxCatalogMeta.ParseApiGame(doc.RootElement);
                if (!parsed.IsEmpty)
                    Cache[serial] = parsed;
            }
            catch (Exception ex)
            {
                HostDiag.Fail("psx-catalog", ex);
            }
            finally
            {
                InFlight.TryRemove(serial, out byte _);
                try { onDone?.Invoke(); } catch { /* UI */ }
            }
        });
    }

    internal static void Invalidate() => Cache.Clear();
}
