using System;
using System.Collections.Generic;

namespace PcsxTizenTv;

/// <summary>Pipeline único para capas locais e do servidor.</summary>
internal static class CoverPipeline
{
    internal static bool Busy => CoverArtDownloader.Busy;

    internal static void ResetIndex() => CoverArtDownloader.ResetIndex();

    internal static void Cancel() => CoverArtDownloader.Cancel();

    internal static bool TryStart(
        IReadOnlyList<GameEntry> games,
        Action<string> onDone,
        bool automatic = false,
        Action? onProgress = null,
        bool highPriority = false)
    {
        return CoverArtDownloader.TryStart(games, onDone, automatic, onProgress, highPriority);
    }

    internal static bool TryClear(Action<bool> onDone)
    {
        return CoverArtDownloader.TryClear(onDone);
    }

    internal static void QueueLocalRaster(GameEntry entry)
    {
        if (NetCoverCache.NeedsDiscRaster(new GameEntry("", entry.Path)))
            NetCoverCache.EnsureDiscRaster(entry.Path);
        if (NetCoverCache.NeedsJewelRaster(new GameEntry("", entry.Path)))
            NetCoverCache.EnsureJewelRaster(entry.Path);
    }
}
