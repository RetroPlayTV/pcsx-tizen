using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PcsxTizenTv;

/// <summary>Single writer: CoverArtDownloader. UI reads only completed, small PNG variants.</summary>
internal static class NetCoverCache
{
    private static readonly Dictionary<string, (long stamp, bool ok)> DisplayProbe = new();

    internal enum Tier { Thumb, Preview, Disc, Jewel }
    private static string Stem(string path)
    {
        using var sha = SHA256.Create();
        var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(path));
        return Path.Combine(RomNetworkSettings.CacheRoot, "covers", "game-" +
            BitConverter.ToString(hash, 0, 6).Replace("-", "").ToLowerInvariant());
    }
    private static string Variant(string path, Tier tier) => Stem(path) + (tier switch
    {
        Tier.Thumb => "-thumb.png", Tier.Disc => "-disc.png", Tier.Jewel => "-jewel.png", _ => "-preview.png"
    });
    internal static bool HasBoxCache(GameEntry entry) =>
        ValidPng(Variant(entry.Path, Tier.Preview)) || ValidPng(Variant(entry.Path, Tier.Thumb));

    /// <summary>PNG em disco que o decoder da TV consegue abrir (não só magic bytes).</summary>
    internal static bool HasDisplayableBoxCache(GameEntry entry)
    {
        var prev = ResolveCached(entry, Tier.Preview);
        if (prev != null && ProbeDisplayable(prev))
            return true;
        var thumb = ResolveCached(entry, Tier.Thumb);
        return thumb != null && ProbeDisplayable(thumb);
    }

    private static bool ProbeDisplayable(string path)
    {
        try
        {
            if (!File.Exists(path))
                return false;
            var stamp = File.GetLastWriteTimeUtc(path).Ticks;
            if (DisplayProbe.TryGetValue(path, out var hit) && hit.stamp == stamp)
                return hit.ok;
            var ok = CoverArtPixmap.TryProbeDecode(path);
            DisplayProbe[path] = (stamp, ok);
            return ok;
        }
        catch
        {
            return false;
        }
    }

    internal static void InvalidateDisplayProbe() => DisplayProbe.Clear();

    internal static bool NeedsBoxDownload(GameEntry entry) => !HasBoxCache(entry);
    internal static bool NeedsDiscRaster(GameEntry entry) =>
        LibraryUiStore.CoverLayout == CoverArtLayout.Disc &&
        HasBoxCache(entry) && !ValidPng(Variant(entry.Path, Tier.Disc));
    internal static bool NeedsJewelRaster(GameEntry entry) =>
        LibraryUiStore.CoverLayout == CoverArtLayout.JewelCase &&
        HasBoxCache(entry) && !ValidPng(Variant(entry.Path, Tier.Jewel));
    internal static bool NeedsRasterUpgrade(GameEntry entry) => NeedsBoxDownload(entry);
    internal static string? ResolveCached(GameEntry entry, Tier tier)
    {
        if (!LibraryUiStore.CoverArtEnabled || !HasBoxCache(entry)) return null;
        var path = Variant(entry.Path, tier);
        if (ValidPng(path))
            return Path.GetFullPath(path);
        if (tier == Tier.Preview && ValidPng(Variant(entry.Path, Tier.Thumb)))
            return Path.GetFullPath(Variant(entry.Path, Tier.Thumb));
        return null;
    }
    internal static string? ResolveDisc(GameEntry entry) => ResolveCached(entry, Tier.Disc);
    internal static string? ResolveJewel(GameEntry entry) => ResolveCached(entry, Tier.Jewel);
    internal static string? Resolve(GameEntry entry, Tier tier) => ResolveCached(entry, tier);

    internal static bool TryUpgradeFromLegacy(string gamePath)
    {
        var stem = Stem(gamePath);
        var preview = stem + "-preview.png";
        try
        {
            if (ValidPng(preview)) return EnsureDiscRaster(gamePath);
            var legacy = stem + ".png";
            if (File.Exists(legacy) && new FileInfo(legacy).Length <= 12 * 1024 * 1024)
                return Store(gamePath, File.ReadAllBytes(legacy));
        }
        catch (Exception ex) { HostDiag.Fail("cover-upgrade", ex); }
        return false;
    }
    internal static string? PreviewOrThumbPath(string gamePath)
    {
        var preview = Variant(gamePath, Tier.Preview);
        if (ValidPng(preview))
            return preview;
        var thumb = Variant(gamePath, Tier.Thumb);
        return ValidPng(thumb) ? thumb : null;
    }

    internal static bool EnsureDiscRaster(string gamePath)
    {
        var disc = Variant(gamePath, Tier.Disc);
        if (ValidPng(disc))
            return true;
        var source = PreviewOrThumbPath(gamePath);
        if (source == null)
            return false;
        try
        {
            CoverArtRaster.WriteDiscFromFile(source, disc);
            return ValidPng(disc);
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-disc", ex);
            return false;
        }
    }
    internal static bool EnsureJewelRaster(string gamePath)
    {
        var jewel = Variant(gamePath, Tier.Jewel);
        if (ValidPng(jewel))
            return true;
        var preview = PreviewOrThumbPath(gamePath);
        if (preview == null)
            return false;
        try
        {
            var back = Stem(gamePath) + "-back-preview.png";
            CoverArtRaster.WriteJewelCase(jewel, preview, ValidPng(back) ? back : null);
            return ValidPng(jewel);
        }
        catch (Exception ex) { HostDiag.Fail("cover-jewel", ex); return false; }
    }
    internal static bool HasBackCache(string path) => ValidPng(Stem(path) + "-back-preview.png");
    internal static bool NeedsBackDownload(GameEntry entry) => !HasBackCache(entry.Path);
    internal static void StoreBack(string path, byte[] bytes)
    {
        CoverArtRaster.WriteBack(Stem(path) + "-back-preview.png", bytes);
        DeleteIfExists(Variant(path, Tier.Jewel));
    }
    internal static bool StoreTier(string path, Tier tier, byte[] bytes)
    {
        try
        {
            if (bytes == null || bytes.Length < 256)
                return false;
            var dest = Variant(path, tier);
            if (tier is Tier.Preview or Tier.Thumb && LooksLikePng(bytes))
            {
                if (tier == Tier.Preview && CoverArtRaster.TryWritePngRaw(dest, bytes))
                {
                    DeleteIfExists(Variant(path, Tier.Jewel));
                    return ValidPng(dest);
                }

                if (tier == Tier.Thumb && CoverArtRaster.TryWriteThumbRaw(dest, bytes))
                    return ValidPng(dest);
            }

            var png = CoverArtRaster.NormalizeToPngBytes(bytes) ?? bytes;
            if (!CoverArtRaster.CanDecode(png))
                return false;
            if (tier == Tier.Preview)
            {
                if (!CoverArtRaster.TryWritePngRaw(dest, png))
                    CoverArtRaster.SaveCoverBytes(dest, png);
                DeleteIfExists(Variant(path, Tier.Jewel));
            }
            else if (tier == Tier.Thumb)
            {
                if (!CoverArtRaster.TryWriteThumbRaw(dest, png))
                    CoverArtRaster.SaveThumbBytes(dest, png);
            }
            else
                CoverArtRaster.SavePngBytes(dest, png);
            return ValidPng(dest);
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-tier", ex);
            return false;
        }
    }

    private static bool LooksLikePng(byte[] bytes) =>
        bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == (byte)'P' && bytes[2] == (byte)'N' && bytes[3] == (byte)'G';

    internal static bool StoreServerTiers(string path, byte[]? thumb, byte[]? front, byte[]? disc, byte[]? jewel)
    {
        var ok = false;
        if (thumb != null && StoreTier(path, Tier.Thumb, thumb)) ok = true;
        if (front != null && StoreTier(path, Tier.Preview, front)) ok = true;
        if (disc != null && StoreTier(path, Tier.Disc, disc)) ok = true;
        if (jewel != null && StoreTier(path, Tier.Jewel, jewel)) ok = true;
        if (front != null && thumb == null && HasBoxCache(new GameEntry("", path)))
        {
            try
            {
                if (!ValidPng(Variant(path, Tier.Thumb)))
                    CoverArtRaster.WriteThumbFromPreviewFile(Variant(path, Tier.Preview), Variant(path, Tier.Thumb));
            }
            catch (Exception ex) { HostDiag.Fail("cover-thumb", ex); }
        }

        return ok && HasBoxCache(new GameEntry("", path));
    }

    internal static int ReadRevision(string path) =>
        int.TryParse(ReadMeta(path, "rev"), out var rev) ? rev : 0;

    internal static void WriteRevision(string path, int revision) =>
        WriteMeta(path, "rev", revision.ToString());

    internal static bool Store(string path, byte[] bytes)
    {
        try
        {
            CoverArtRaster.WriteVariants(Stem(path), bytes);
            DeleteIfExists(Variant(path, Tier.Jewel));
            DeleteIfExists(Stem(path) + ".png");
            return ValidPng(Variant(path, Tier.Preview));
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-store", ex);
            HostDiag.Note("cover-store fail " + path + " " + ex.Message);
            return false;
        }
    }
    internal static void ClearAllCovers()
    {
        var dir = Path.Combine(RomNetworkSettings.CacheRoot, "covers");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        InvalidateDisplayProbe();
        GameCoverResolver.ClearCache();
        PsxDiscSerial.ClearCache();
        CoverNegativeCache.Clear();
    }

    private static string MetaPath(string path, string kind) => Stem(path) + "." + kind;

    private static string? ReadMeta(string path, string kind)
    {
        try
        {
            var p = MetaPath(path, kind);
            return File.Exists(p) ? File.ReadAllText(p).Trim() : null;
        }
        catch { return null; }
    }

    private static void WriteMeta(string path, string kind, string value)
    {
        try
        {
            var p = MetaPath(path, kind);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, value);
        }
        catch (Exception ex) { HostDiag.Fail("cover-meta", ex); }
    }
    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
    internal static bool ValidPng(string path)
    {
        try
        {
            if (!File.Exists(path))
                return false;
            var len = new FileInfo(path).Length;
            if (len < 64 || len > 12 * 1024 * 1024)
                return false;
            using var f = File.OpenRead(path);
            // Cheap signature and IEND checks without invoking the ARM decoder.
            if (f.ReadByte() != 0x89 || f.ReadByte() != 80 || f.ReadByte() != 78 || f.ReadByte() != 71 ||
                f.ReadByte() != 13 || f.ReadByte() != 10 || f.ReadByte() != 26 || f.ReadByte() != 10)
                return false;
            f.Seek(-12, SeekOrigin.End);
            return f.ReadByte() == 0 && f.ReadByte() == 0 && f.ReadByte() == 0 && f.ReadByte() == 0 &&
                f.ReadByte() == 73 && f.ReadByte() == 69 && f.ReadByte() == 78 && f.ReadByte() == 68 &&
                f.ReadByte() == 174 && f.ReadByte() == 66 && f.ReadByte() == 96 && f.ReadByte() == 130;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
