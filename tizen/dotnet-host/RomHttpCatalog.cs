using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
namespace PcsxTizenTv;

/// <summary>Lista jogos a partir de index.json no servidor HTTP (NAS/PC).</summary>
internal static class RomHttpCatalog
{
    private static volatile bool _pagedCovers;
    private static string _catalogOrigin = "";
    // Manual refresh bypasses the TTL without erasing a working catalog on timeout.
    internal static void RequestRefresh()
    {
        _lastFetchMs = _lastStatusMs = 0;
        PsxDiscSerial.ClearCache();
        PsxCatalogClient.Invalidate();
    }

    private static long _lastFetchMs;
    private static long _lastStatusMs;
    private static IReadOnlyList<GameEntry> _cached = Array.Empty<GameEntry>();
    private static volatile System.Collections.Concurrent.ConcurrentDictionary<string, string> DataBinByCueUrl =
        new(StringComparer.OrdinalIgnoreCase);
    private static volatile System.Collections.Concurrent.ConcurrentDictionary<string, byte> CuesWithoutDataBin =
        new(StringComparer.OrdinalIgnoreCase);
    private static volatile System.Collections.Concurrent.ConcurrentDictionary<string, string> CoverByCueUrl =
        new(StringComparer.OrdinalIgnoreCase);
    private static volatile System.Collections.Concurrent.ConcurrentDictionary<string, GameCoverServerMeta> CoverMetaByCueUrl =
        new(StringComparer.OrdinalIgnoreCase);
    private static string _lastError = "";
    private static string _serverRoot = "";
    private static int _serverGames = -1;
    private static string _psxApiBaseUrl = "";
    private static string _coverMediaBase = "";

    /// <summary>Base para <c>/api/psx/*</c> (LAN ou VPS).</summary>
    internal static string? PsxApiBaseUrl =>
        string.IsNullOrEmpty(_psxApiBaseUrl) ? null : _psxApiBaseUrl;

    internal static string? CoverMediaBase =>
        string.IsNullOrEmpty(_coverMediaBase) ? null : _coverMediaBase;

    internal static string? TryGetDataBinUrl(string cueUrl) =>
        !string.IsNullOrEmpty(cueUrl) && DataBinByCueUrl.TryGetValue(cueUrl, out var u) ? u : null;

    internal static string? TryGetCoverUrl(string cueUrl) =>
        !string.IsNullOrEmpty(cueUrl) && CoverByCueUrl.TryGetValue(cueUrl, out var u) ? u : null;

    internal static GameCoverServerMeta TryGetServerCover(string cueUrl) =>
        !string.IsNullOrEmpty(cueUrl) && CoverMetaByCueUrl.TryGetValue(cueUrl, out var m) ? m : GameCoverServerMeta.None;

    internal static bool KnowsNoDataBin(string cueUrl) =>
        !string.IsNullOrEmpty(cueUrl) && CuesWithoutDataBin.ContainsKey(cueUrl);

    internal static string LastError => _lastError;
    internal static string ServerRoot => _serverRoot;
    internal static int ServerGameCount => _serverGames;

    internal static string StatusSummary()
    {
        if (!RomNetworkSettings.NetworkEnabled)
            return "";
        if (!string.IsNullOrEmpty(_lastError) && _serverGames < 0)
            return "";
        if (string.IsNullOrEmpty(_serverRoot) && _serverGames < 0)
            return "Servidor: ainda não testado.";
        var folder = ShortPath(_serverRoot);
        var n = _serverGames >= 0 ? _serverGames : _cached.Count;
        return string.IsNullOrEmpty(folder)
            ? $"Servidor: {n} jogos."
            : $"Servidor: {n} jogos · pasta {folder}";
    }

    internal static void RefreshStatus()
    {
        if (!RomNetworkSettings.NetworkEnabled)
        {
            _serverRoot = "";
            _serverGames = -1;
            return;
        }

        var baseUrl = RomNetworkSettings.BaseUrl;
        if (string.IsNullOrEmpty(baseUrl))
            return;

        var now = Environment.TickCount64;
        if (now - _lastStatusMs < 2000 && !string.IsNullOrEmpty(_serverRoot))
            return;

        try
        {
            var json = DownloadString(JoinUrl(baseUrl, "api/status"));
            using var doc = JsonDocument.Parse(json);
            _serverRoot = doc.RootElement.TryGetProperty("root", out var r) ? r.GetString() ?? "" : "";
            _serverGames = doc.RootElement.TryGetProperty("games", out var g) && g.TryGetInt32(out var n) ? n : -1;
            _lastStatusMs = now;
        }
        catch (Exception ex)
        {
            _lastStatusMs = now;
            if (_serverGames < 0)
                HostDiag.Fail("net-status", ex);
        }
    }

    internal static IReadOnlyList<GameEntry> FetchIfNeeded()
    {
        if (!RomNetworkSettings.NetworkEnabled)
            return Array.Empty<GameEntry>();
        var baseUrl = RomNetworkSettings.BaseUrl;
        if (string.IsNullOrEmpty(baseUrl))
        {
            _lastError = "url vazia";
            return Array.Empty<GameEntry>();
        }

        var now = Environment.TickCount64;
        if (_catalogOrigin != baseUrl)
        {
            Invalidate();
            _catalogOrigin = baseUrl;
        }
        if (_lastFetchMs != 0 && now - _lastFetchMs < 4000)
            return _cached;

        try
        {
            var indexUrl = JoinUrl(baseUrl, "index.json") + "?view=library";
            var json = DownloadString(indexUrl);
            if (baseUrl != RomNetworkSettings.BaseUrl) return Array.Empty<GameEntry>();
            _cached = ParseIndex(json, baseUrl);
            _lastFetchMs = now;
            _serverGames = _cached.Count;
            _lastError = "";
            RefreshStatus();
            HostDiag.Note($"net catalog {_cached.Count} @ {baseUrl}");
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            HostDiag.Fail("net-index", ex);
            _lastFetchMs = now;
            // Keep the last successful list for transient outages.
        }

        return _cached;
    }

    internal static void Invalidate()
    {
        _lastFetchMs = 0;
        _lastStatusMs = 0;
        _cached = Array.Empty<GameEntry>();
        _lastError = "";
        _serverRoot = "";
        _serverGames = -1;
        DataBinByCueUrl.Clear();
        CuesWithoutDataBin.Clear();
        CoverByCueUrl.Clear();
        _pagedCovers = false;
        CoverMetaByCueUrl.Clear();
        _psxApiBaseUrl = "";
        _coverMediaBase = "";
        PsxDiscSerial.ClearCache();
        PsxCatalogClient.Invalidate();
    }

    internal static void InvalidateStatus() => _lastStatusMs = 0;

    private static string ShortPath(string path)
    {
        if (string.IsNullOrEmpty(path))
            return "";
        if (path.Length <= 42)
            return path;
        var name = Path.GetFileName(path.TrimEnd('/', '\\'));
        if (name.Length > 8)
            return "…/" + name;
        return "…" + path.Substring(path.Length - 36);
    }

    private static IReadOnlyList<GameEntry> ParseIndex(string json, string baseUrl)
    {
        using var doc = JsonDocument.Parse(json);
        string mediaBase = "";
        if (doc.RootElement.TryGetProperty("cover_media_base", out var mb) &&
            mb.ValueKind == JsonValueKind.String)
        {
            var media = mb.GetString()?.Trim();
            if (!string.IsNullOrEmpty(media))
            {
                mediaBase = media!.TrimEnd('/');

            }
        }

        if (!doc.RootElement.TryGetProperty("games", out var games) || games.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Índice sem lista de jogos");

        var paged = doc.RootElement.TryGetProperty("cover_pages", out var flag) && flag.ValueKind == JsonValueKind.True;
        var best = new Dictionary<string, (int depth, int len, GameEntry entry)>(StringComparer.OrdinalIgnoreCase);
        var nextDataBinByCueUrl = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var nextCuesWithoutDataBin = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var nextCoverByCueUrl = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var nextCoverMetaByCueUrl = new System.Collections.Concurrent.ConcurrentDictionary<string, GameCoverServerMeta>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in games.EnumerateArray())
        {
            var title = g.TryGetProperty("title", out var t) ? t.GetString() : null;
            var cue = g.TryGetProperty("cue", out var c) ? c.GetString() : null;
            if (string.IsNullOrWhiteSpace(cue))
                continue;
            if (string.IsNullOrWhiteSpace(title))
                title = Path.GetFileNameWithoutExtension(cue);
            var url = cue!.Contains("://", StringComparison.Ordinal)
                ? cue
                : JoinUrl(baseUrl, cue!);
            string? cover = null;
            if (g.TryGetProperty("cover", out var cov))
                cover = cov.GetString();
            if (!string.IsNullOrWhiteSpace(cover) && !cover.Contains("://", StringComparison.Ordinal))
                cover = JoinUrl(baseUrl, cover!);
            if (!string.IsNullOrWhiteSpace(cover) && RomFetchPolicy.IsAllowedAbsolute(cover))
                nextCoverByCueUrl[url] = cover!;
            var catalogId = g.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            var coverStatus = g.TryGetProperty("cover_status", out var stEl) ? stEl.GetString()
                : paged && catalogId != null ? "pending" : null;
            var revision = g.TryGetProperty("cover_revision", out var revEl) && revEl.TryGetInt32(out var rev) ? rev : 0;
            string? thumb = null, front = null, disc = null, jewel = null, back = null;
            if (g.TryGetProperty("covers", out var coversEl) && coversEl.ValueKind == JsonValueKind.Object)
            {
                thumb = JoinCoverTier(baseUrl, coversEl, "thumb");
                front = JoinCoverTier(baseUrl, coversEl, "front");
                disc = JoinCoverTier(baseUrl, coversEl, "disc");
                jewel = JoinCoverTier(baseUrl, coversEl, "jewel");
                back = JoinCoverTier(baseUrl, coversEl, "back");
                if (!string.IsNullOrWhiteSpace(front))
                {
                    cover = front;
                    nextCoverByCueUrl[url] = front;
                }
            }

            var serverCover = new GameCoverServerMeta(catalogId, coverStatus, revision, thumb, front, disc, jewel, back);
            if (serverCover.HasTierUrls || !string.IsNullOrWhiteSpace(coverStatus) || revision > 0)
                nextCoverMetaByCueUrl[url] = serverCover;
            string? serial = null;
            if (g.TryGetProperty("serial", out var ser))
                serial = ser.GetString()?.Trim();
            string? dataBin = null;
            if (g.TryGetProperty("bin", out var binEl))
                dataBin = binEl.GetString();
            var hasBinField = g.TryGetProperty("bin", out _);
            if (!string.IsNullOrWhiteSpace(dataBin))
            {
                if (!dataBin.Contains("://", StringComparison.Ordinal))
                    dataBin = JoinUrl(baseUrl, dataBin!);
                if (RomFetchPolicy.IsAllowedAbsolute(dataBin))
                    nextDataBinByCueUrl[url] = dataBin;
            }
            else if (cue!.EndsWith(".cue", StringComparison.OrdinalIgnoreCase)
                     && (g.TryGetProperty("missing_bin", out var miss) && miss.ValueKind == JsonValueKind.True
                         || !hasBinField))
                nextCuesWithoutDataBin[url] = 0;

            PsxCatalogMeta catalog = PsxCatalogMeta.None;
            if (g.TryGetProperty("psx_catalog", out var catEl) && catEl.ValueKind == JsonValueKind.Object)
                catalog = PsxCatalogMeta.ParseIndex(catEl);
            else if (!string.IsNullOrWhiteSpace(serial))
                catalog = new PsxCatalogMeta(serial, title, null, null, null, null, null, null, null, null, null, null,
                    null, null, null, null);
            var entry = new GameEntry("net " + title!, url, cover, serial, dataBin, serverCover, catalog);
            var key = GameLibrary.GameTitleKey(title!);
            var depth = cue.Count(c => c == '/');
            var len = cue.Length;
            if (!best.TryGetValue(key, out var cur) || depth < cur.depth
                || (depth == cur.depth && len < cur.len))
                best[key] = (depth, len, entry);
        }

        if (baseUrl != RomNetworkSettings.BaseUrl) throw new InvalidDataException("Servidor alterado");
        _coverMediaBase = _psxApiBaseUrl = mediaBase;
        DataBinByCueUrl = nextDataBinByCueUrl;
        CuesWithoutDataBin = nextCuesWithoutDataBin;
        CoverByCueUrl = nextCoverByCueUrl;
        CoverMetaByCueUrl = nextCoverMetaByCueUrl;
        _pagedCovers = paged;
        return best.Values
            .Select(v => v.entry)
            .OrderBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // A page follows the current projection (search, favorites, mixed USB/network).
    // Merge only matching IDs, leaving the full library and other pages intact.
    internal static void RefreshCoverPage(IEnumerable<GameEntry> page)
    {
        if (!_pagedCovers) return;
        var origin = RomNetworkSettings.BaseUrl;
        var target = CoverMetaByCueUrl;
        var requested = page.Select(g => (game: g, meta: TryGetServerCover(g.Path)))
            .Where(x => x.meta.Status == "pending" && !x.meta.HasTierUrls && !string.IsNullOrEmpty(x.meta.Id))
            .ToLookup(x => x.meta.Id!, x => x.game);
        if (requested.Count == 0) return;
        var ids = string.Join(",", requested.Select(group => Uri.EscapeDataString(group.Key)));
        using var doc = JsonDocument.Parse(DownloadString(JoinUrl(origin, "api/covers") + "?ids=" + ids));
        if (origin != RomNetworkSettings.BaseUrl || target != CoverMetaByCueUrl) return;
        foreach (var row in doc.RootElement.GetProperty("games").EnumerateArray())
        {
            var id = row.GetProperty("id").GetString();
            if (id == null || !requested.Contains(id)) continue;
            var status = row.GetProperty("cover_status").GetString();
            var revision = row.TryGetProperty("cover_revision", out var rev) ? rev.GetInt32() : 0;
            string? Tier(string name) => row.TryGetProperty("covers", out var covers)
                ? JoinCoverTier(origin, covers, name) : null;
            var meta = new GameCoverServerMeta(id, status, revision, Tier("thumb"), Tier("front"),
                Tier("disc"), Tier("jewel"), Tier("back"));
            foreach (var game in requested[id])
                target[game.Path] = meta;
        }
    }

    private static string? JoinCoverTier(string baseUrl, JsonElement covers, string key)
    {
        if (!covers.TryGetProperty(key, out var el))
            return null;
        var rel = el.GetString();
        if (string.IsNullOrWhiteSpace(rel))
            return null;
        var resolved = rel.Contains("://", StringComparison.Ordinal) ? rel : JoinUrl(baseUrl, rel);
        return RomFetchPolicy.IsAllowedAbsolute(resolved) ? resolved : null;
    }

    private static string JoinUrl(string baseUrl, string rel)
    {
        baseUrl = baseUrl.TrimEnd('/');
        var encoded = string.Join("/", rel.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => Uri.EscapeDataString(Uri.UnescapeDataString(part))));
        return baseUrl + "/" + encoded;
    }

    private static string DownloadString(string url) => RomFetchPolicy.GetString(url, 12_000);
}
