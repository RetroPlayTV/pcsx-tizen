using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using ElmSharp;

namespace PcsxTizenTv;

/// <summary>Capas na TV: apenas tiers e URLs do PCSX TV Server (index.json).</summary>
internal static class CoverArtDownloader
{
    private static readonly Dictionary<string, long> RetryAfter = new(StringComparer.Ordinal);
    private static readonly object Gate = new();
    private static readonly object QueueGate = new();
    private static readonly List<CoverJob> Queue = new();
    private static int _busy, _cancel, _window;
    internal static void ChangeWindow() => Interlocked.Increment(ref _window);
    private static CancellationTokenSource? _activeRequest;

    private sealed class CoverJob
    {
        internal List<GameEntry> Games = null!;
        internal Action<string> OnDone = null!;
        internal Action? OnProgress;
        internal bool HighPriority;
        internal int? Window;
    }

    private const long GameBudgetMs = 45_000;

    internal static bool Busy => Volatile.Read(ref _busy) != 0;

    internal static void ResetIndex()
    {
        lock (Gate) RetryAfter.Clear();
    }

    internal static bool TryStart(
        IReadOnlyList<GameEntry> games,
        Action<string> onDone,
        bool automatic = false,
        Action? onProgress = null,
        bool highPriority = false)
    {
        if (games.Count == 0)
        {
            onDone("Sem jogos para procurar capa.");
            return false;
        }

        if (automatic && !highPriority)
        {
            var now = Environment.TickCount64;
            games = games.Where(g => (!RetryAfter.TryGetValue(g.Path, out var due) || now >= due)
                && (!RetryAfter.TryGetValue(g.Path + ":tier", out due) || now >= due)
                && !RomHttpCatalog.TryGetServerCover(g.Path).IsUnavailable).ToArray();
            if (games.Count == 0) return false;
        }

        if (automatic && !highPriority && Busy)
            return false;

        lock (QueueGate)
        {
            foreach (var queued in Queue)
            {
                foreach (var game in games)
                {
                    if (queued.Games.Exists(g => g.Path == game.Path))
                        return false;
                }
            }
        }

        var job = new CoverJob
        {
            Games = new List<GameEntry>(games),
            OnDone = onDone,
            OnProgress = onProgress,
            HighPriority = highPriority,
            Window = automatic && !highPriority ? Volatile.Read(ref _window) : null,
        };
        lock (QueueGate)
        {
            if (highPriority)
            {
                Volatile.Write(ref _cancel, 1);
                try { Volatile.Read(ref _activeRequest)?.Cancel(); } catch (ObjectDisposedException) { }
                Queue.Insert(0, job);
            }
            else
                Queue.Add(job);
        }

        PumpWorker();
        return true;
    }

    private static void PumpWorker()
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            return;

        new Thread(WorkerLoop) { IsBackground = true, Name = "cover-dl" }.Start();
    }

    private static void WorkerLoop()
    {
        try
        {
            while (true)
            {
                CoverJob? job;
                lock (QueueGate)
                {
                    if (Queue.Count == 0)
                        break;
                    job = Queue[0];
                    Queue.RemoveAt(0);
                }

                Volatile.Write(ref _cancel, 0);
                Run(job.Games, job.OnDone, job.OnProgress, job.Window);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            lock (QueueGate)
            {
                if (Queue.Count > 0)
                    PumpWorker();
            }
        }
    }

    internal static void Cancel()
    {
        Volatile.Write(ref _cancel, 1);
        try { Volatile.Read(ref _activeRequest)?.Cancel(); } catch (ObjectDisposedException) { }
    }

    internal static bool TryClear(Action<bool> onDone)
    {
        Volatile.Write(ref _cancel, 1);
        lock (QueueGate) Queue.Clear();
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            Interlocked.Exchange(ref _busy, 0);
        }

        new Thread(() =>
        {
            var ok = false;
            try { NetCoverCache.ClearAllCovers(); ok = true; }
            catch (Exception ex) { HostDiag.Fail("cover-clear", ex); }
            EcoreMainloop.PostAndWakeUp(() =>
            {
                ResetIndex();
                onDone(ok);
            });
        }) { IsBackground = true, Name = "cover-clear" }.Start();
        return true;
    }

    private static void Run(List<GameEntry> games, Action<string> onDone, Action? onProgress, int? window)
    {
        bool Stale() => window.HasValue && window.Value != Volatile.Read(ref _window);
        var processed = 0;
        var saved = 0;
        var missed = 0;
        string? error = null;
        try
        {
            var size = LibraryUiStore.ListView ? TvNavigation.ListRows : TvNavigation.GridSize;
            for (int i = 0; i < games.Count; i++)
            {
                var game = games[i];
                if (Stale() || Volatile.Read(ref _cancel) != 0 || !LibraryUiStore.CoverArtEnabled) break;
                if (i % size == 0)
                {
                    try { RomHttpCatalog.RefreshCoverPage(games.GetRange(i, Math.Min(size, games.Count - i))); }
                    catch (Exception ex) { HostDiag.Fail("cover-page", ex); }
                }
                if (Stale()) break;
                processed++;
                try
                {
                    var changed = false;
                    if (NetCoverCache.NeedsBoxDownload(game))
                    {
                        changed = NetCoverCache.TryUpgradeFromLegacy(game.Path);
                        if (!NetCoverCache.HasBoxCache(game))
                        {
                            var local = GameCoverResolver.Find(game.Path) ?? RomNetMaterializer.FindCachedArt(game.Path);
                            if (local != null && File.Exists(local) && new FileInfo(local).Length <= 12 * 1024 * 1024)
                            {
                                var bytes = File.ReadAllBytes(local);
                                changed = NetCoverCache.Store(game.Path, bytes);
                            }
                            if (!NetCoverCache.HasBoxCache(game)) changed = TryDownload(game) || changed;
                        }
                    }
                    if (LibraryUiStore.CoverLayout == CoverArtLayout.Disc && NetCoverCache.NeedsDiscRaster(game))
                    {
                        changed = NetCoverCache.EnsureDiscRaster(game.Path) || changed;
                        if (NetCoverCache.NeedsDiscRaster(game) && RomNetMaterializer.IsNetworkPath(game.Path))
                            changed = TryDownloadServerTiers(game, Environment.TickCount64 + GameBudgetMs) || changed;
                        changed = NetCoverCache.EnsureDiscRaster(game.Path) || changed;
                    }
                    else if (LibraryUiStore.CoverLayout == CoverArtLayout.JewelCase && NetCoverCache.NeedsJewelRaster(game)
                             && RomNetMaterializer.IsNetworkPath(game.Path))
                    {
                        changed = TryDownloadServerTiers(game, Environment.TickCount64 + GameBudgetMs) || changed;
                    }
                    if (LibraryUiStore.CoverLayout == CoverArtLayout.JewelCase && NetCoverCache.ResolveJewel(game) == null)
                    {
                        // Front cover is available immediately; back art is optional.
                        changed = NetCoverCache.EnsureJewelRaster(game.Path) || changed;
                        if (onProgress != null && changed) EcoreMainloop.PostAndWakeUp(onProgress);
                        if (NetCoverCache.HasBoxCache(game) && !NetCoverCache.HasBackCache(game.Path) &&
                            Volatile.Read(ref _cancel) == 0 && TryDownloadBack(game))
                            changed = NetCoverCache.EnsureJewelRaster(game.Path) || changed;
                    }
                    if (changed) { saved++; if (onProgress != null) EcoreMainloop.PostAndWakeUp(onProgress); }
                    else if (!NetCoverCache.HasBoxCache(game)) missed++;
                }
                catch (Exception ex) { missed++; HostDiag.Fail("cover-one", ex); }
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            HostDiag.Fail("cover-dl", ex);
        }

        var msg = Volatile.Read(ref _cancel) != 0 ? "Download cancelado." : error != null
            ? "Capas: " + error
            : saved == 0
                ? "Nenhuma capa nova" + (missed > 0 ? " (" + missed + " sem correspondencia)." : ".")
                : saved + " capa(s) gravada(s).";
        HostDiag.Note("capas run saved=" + saved + " missed=" + missed + (error != null ? " err=" + error : ""));
        EcoreMainloop.PostAndWakeUp(() =>
        {
            if (RetryAfter.Count > 4096) RetryAfter.Clear();
            var now = Environment.TickCount64;
            foreach (var game in games.Take(processed))
            {
                if (!NetCoverCache.HasBoxCache(game))
                {
                    var meta = game.ServerCover.HasTierUrls
                        ? game.ServerCover
                        : RomHttpCatalog.TryGetServerCover(game.Path);
                    RetryAfter[game.Path] = now + (meta.HasTierUrls ? 8_000 : meta.Status == "pending" ? 30_000 : 120_000);
                }
                else if (NetCoverCache.NeedsDiscRaster(game) || NetCoverCache.NeedsJewelRaster(game))
                {
                    var meta = game.ServerCover.HasTierUrls
                        ? game.ServerCover
                        : RomHttpCatalog.TryGetServerCover(game.Path);
                    if (meta.HasTierUrls)
                        RetryAfter[game.Path + ":tier"] = now + 300_000;
                }
            }
            onDone(msg);
        });
    }

    private static bool TryDownload(GameEntry game)
    {
        var deadline = Environment.TickCount64 + GameBudgetMs;
        var serverMeta = game.ServerCover.HasTierUrls || !string.IsNullOrWhiteSpace(game.ServerCover.Status)
            ? game.ServerCover
            : RomHttpCatalog.TryGetServerCover(game.Path);

        if (TryDownloadServerTiers(game, deadline))
            return true;
        if (TryDownloadCatalogCover(game, deadline))
            return true;

        if (RomNetMaterializer.IsNetworkPath(game.Path))
        {
            if (serverMeta.IsUnavailable)
                return false;
            var pending = serverMeta;
            if (!pending.HasTierUrls && string.IsNullOrWhiteSpace(pending.Status))
                pending = RomHttpCatalog.TryGetServerCover(game.Path);
            if (string.Equals(pending.Status, "pending", StringComparison.OrdinalIgnoreCase) && !pending.HasTierUrls)
            {
                HostDiag.Note("capa aguarda servidor: " + Friendly(game.DisplayName));
                return false;
            }
        }

        HostDiag.NoteOnce("capa-server", "capa indisponível no servidor: " + Friendly(game.DisplayName));
        return false;
    }

    private static string? ResolveCatalogCoverUrl(GameEntry game)
    {
        if (!string.IsNullOrWhiteSpace(game.CoverUrl) && RomFetchPolicy.IsAllowedAbsolute(game.CoverUrl))
            return game.CoverUrl;
        return RomNetMaterializer.IsNetworkPath(game.Path)
            ? RomHttpCatalog.TryGetCoverUrl(game.Path)
            : null;
    }

    private static bool TryDownloadBack(GameEntry game)
    {
        if (!NetCoverCache.NeedsBackDownload(game))
            return false;

        var meta = game.ServerCover.HasTierUrls
            ? game.ServerCover
            : RomHttpCatalog.TryGetServerCover(game.Path);
        if (string.IsNullOrWhiteSpace(meta.BackUrl))
            return false;

        var webp = GetBytes(meta.BackUrl!, 20_000);
        if (!LooksLikeWebp(webp))
            return false;

        NetCoverCache.StoreBack(game.Path, webp!);
        HostDiag.Note("contracapa servidor " + Friendly(game.DisplayName));
        return true;
    }

    private static bool TryDownloadServerTiers(GameEntry game, long deadline)
    {
        var meta = game.ServerCover.HasTierUrls
            ? game.ServerCover
            : RomHttpCatalog.TryGetServerCover(game.Path);
        if (!meta.HasTierUrls)
            return false;
        var localRev = NetCoverCache.ReadRevision(game.Path);
        var needsRevUpgrade = meta.Revision > 0 && localRev < meta.Revision;
        if (NetCoverCache.HasBoxCache(game) && !needsRevUpgrade)
        {
            var revOk = meta.Revision <= 0 || localRev >= meta.Revision;
            if (LibraryUiStore.CoverLayout == CoverArtLayout.Front && revOk)
                return true;
            if (revOk && !NetCoverCache.NeedsDiscRaster(game) && !NetCoverCache.NeedsJewelRaster(game))
                return true;
        }
        if (PastDeadline(deadline))
            return false;

        var needFront = NetCoverCache.NeedsBoxDownload(game) || needsRevUpgrade;
        var needDisc = LibraryUiStore.CoverLayout == CoverArtLayout.Disc && NetCoverCache.NeedsDiscRaster(game) && !string.IsNullOrWhiteSpace(meta.DiscUrl);
        var needJewel = LibraryUiStore.CoverLayout == CoverArtLayout.JewelCase && NetCoverCache.NeedsJewelRaster(game) && !string.IsNullOrWhiteSpace(meta.JewelUrl);
        if (!needFront && !needDisc && !needJewel)
            return NetCoverCache.HasBoxCache(game);

        byte[]? thumb = needFront && !string.IsNullOrWhiteSpace(meta.ThumbUrl)
            ? GetBytes(meta.ThumbUrl!, BudgetMs(deadline, 20_000))
            : null;
        byte[]? front = needFront && !string.IsNullOrWhiteSpace(meta.FrontUrl)
            ? GetBytes(meta.FrontUrl!, BudgetMs(deadline, 25_000))
            : null;
        byte[]? disc = needDisc
            ? GetBytes(meta.DiscUrl!, BudgetMs(deadline, 20_000))
            : null;
        byte[]? jewel = needJewel
            ? GetBytes(meta.JewelUrl!, BudgetMs(deadline, 20_000))
            : null;

        if (needFront && front == null && thumb == null)
            return false;
        if (!NetCoverCache.StoreServerTiers(game.Path, thumb, front, disc, jewel))
        {
            HostDiag.NoteOnce("capa-store", "capa store falhou " + ShortPath(game.Path));
            return false;
        }
        if (meta.Revision > 0)
            NetCoverCache.WriteRevision(game.Path, meta.Revision);
        if (!NetCoverCache.HasBoxCache(game))
        {
            HostDiag.NoteOnce("capa-store", "capa sem cache apos store " + ShortPath(game.Path));
            return false;
        }
        HostDiag.NoteOnce("capa-ok", "capa servidor " + Friendly(game.DisplayName));
        return true;
    }

    private static bool PastDeadline(long deadline) => Environment.TickCount64 >= deadline;

    private static int BudgetMs(long deadline, int requestMs)
    {
        var left = (int)Math.Max(0, deadline - Environment.TickCount64);
        return Math.Clamp(Math.Min(left, requestMs), 2_000, 45_000);
    }

    private static bool TryDownloadCatalogCover(GameEntry game, long deadline)
    {
        var coverUrl = ResolveCatalogCoverUrl(game);
        if (string.IsNullOrWhiteSpace(coverUrl))
            return false;
        if (PastDeadline(deadline))
            return false;
        var bytes = GetBytes(coverUrl, BudgetMs(deadline, 60_000));
        if (bytes == null || bytes.Length < 256)
        {
            HostDiag.Note("capa index vazia " + coverUrl);
            return false;
        }

        var png = CoverArtRaster.NormalizeToPngBytes(bytes);
        if (png == null)
        {
            // Sem ImageSharp utilizável na TV: grava o PNG do servidor como veio (decodificado pelo Stb ao exibir).
            if (LooksLikePng(bytes) && NetCoverCache.StoreServerTiers(game.Path, null, bytes, null, null))
            {
                HostDiag.Note("capa index ok (raw) " + Friendly(game.DisplayName));
                return true;
            }
            HostDiag.Note("capa index decode fail " + bytes.Length + " " + coverUrl);
            return false;
        }

        if (!NetCoverCache.Store(game.Path, png))
        {
            HostDiag.Note("capa index store fail " + coverUrl);
            return false;
        }

        HostDiag.Note("capa index ok " + Friendly(game.DisplayName));
        return true;
    }

    private static bool LooksLikePng(byte[]? bytes) =>
        bytes != null && bytes.Length >= 256 && bytes[0] == 0x89 && bytes[1] == 0x50;

    private static bool LooksLikeWebp(byte[]? bytes)
    {
        if (bytes == null || bytes.Length < 256)
            return false;
        if (bytes[0] != (byte)'R' || bytes[1] != (byte)'I' || bytes[2] != (byte)'F' || bytes[3] != (byte)'F')
            return false;
        if (bytes.Length < 12)
            return false;
        return bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P';
    }

    private static string ShortPath(string path) =>
        path.Length <= 72 ? path : "..." + path[^64..];

    private static string Friendly(string displayName)
    {
        if (displayName.StartsWith("net ", StringComparison.OrdinalIgnoreCase))
            return displayName[4..];
        if (displayName.StartsWith("usb ", StringComparison.OrdinalIgnoreCase))
            return displayName[4..];
        return displayName;
    }

    private static byte[]? GetBytes(string url, int timeoutMs)
    {
        if (Volatile.Read(ref _cancel) != 0)
            return null;
        using var cancel = new CancellationTokenSource(Math.Clamp(timeoutMs, 3_000, 45_000));
        Volatile.Write(ref _activeRequest, cancel);
        try
        {
            if (Volatile.Read(ref _cancel) != 0)
                return null;
            return RomFetchPolicy.GetBytes(url, timeoutMs, RomFetchPolicy.MaxCoverBytes, validateCoverImage: true);
        }
        finally
        {
            Volatile.Write(ref _activeRequest, null);
        }
    }

}
