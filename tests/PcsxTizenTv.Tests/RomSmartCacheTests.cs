using PcsxTizenTv;

namespace PcsxTizenTv.Tests;

public sealed class RomSmartCacheTests
{
    private const long Mb = 1024L * 1024;

    [Fact]
    public void EnsureSpaceFor_EvictsLru_OldestFirst_KeepsKeepId()
    {
        var data = NewTempDir();
        var root = Path.Combine(data, "net-cache");
        WriteCacheSettings(data, "limit=512", "lru=on");
        RomCacheSettings.Load(data);
        RomSmartCache.ResetForTests(root);

        const string keep = "cccccccc";
        const string old = "aaaaaaaa";
        const string mid = "bbbbbbbb";

        RomSmartCache.InsertEntryForTests(new RomSmartCache.CacheEntry
        {
            Id = old, Bytes = 200 * Mb, Complete = true, LastUsedUtc = 1,
        });
        RomSmartCache.InsertEntryForTests(new RomSmartCache.CacheEntry
        {
            Id = mid, Bytes = 200 * Mb, Complete = true, LastUsedUtc = 2,
        });
        RomSmartCache.InsertEntryForTests(new RomSmartCache.CacheEntry
        {
            Id = keep, Bytes = 200 * Mb, Complete = true, LastUsedUtc = 3,
        });

        var ok = RomSmartCache.EnsureSpaceFor(root, 80 * Mb, keep, out var note);
        Assert.True(ok, note);
        var ids = RomSmartCache.ListEntries().Select(e => e.Id).ToList();
        Assert.DoesNotContain(old, ids);
        Assert.Contains(mid, ids);
        Assert.Contains(keep, ids);
    }

    [Fact]
    public void EnsureSpaceFor_LruDisabled_FailsWhenFull()
    {
        var data = NewTempDir();
        var root = Path.Combine(data, "net-cache");
        WriteCacheSettings(data, "limit=512", "lru=off");
        RomCacheSettings.Load(data);
        RomSmartCache.ResetForTests(root);

        RomSmartCache.InsertEntryForTests(new RomSmartCache.CacheEntry
        {
            Id = "aaaaaaaa", Bytes = 500 * Mb, Complete = true, LastUsedUtc = 1,
        });

        var ok = RomSmartCache.EnsureSpaceFor(root, 100 * Mb, "aaaaaaaa", out var note);
        Assert.False(ok);
        Assert.False(string.IsNullOrEmpty(note));
    }

    [Fact]
    public void IsChdUrl_DetectsChdPaths()
    {
        Assert.True(RomNetMaterializer.IsChdUrl("https://host/game.chd"));
        Assert.True(RomNetMaterializer.IsChdUrl("/tmp/foo.CHD"));
        Assert.False(RomNetMaterializer.IsChdUrl("https://host/game.cue"));
    }

    [Fact]
    public void EnsureSpaceFor_EvictsIncompleteBeforeComplete()
    {
        var data = NewTempDir();
        var root = Path.Combine(data, "net-cache");
        WriteCacheSettings(data, "limit=512", "lru=on");
        RomCacheSettings.Load(data);
        RomSmartCache.ResetForTests(root);

        RomSmartCache.InsertEntryForTests(new RomSmartCache.CacheEntry
        {
            Id = "dddddddd", Bytes = 400 * Mb, Complete = false, LastUsedUtc = 1,
        });
        RomSmartCache.InsertEntryForTests(new RomSmartCache.CacheEntry
        {
            Id = "aaaaaaaa", Bytes = 200 * Mb, Complete = true, LastUsedUtc = 2,
        });

        var ok = RomSmartCache.EnsureSpaceFor(root, 50 * Mb, keepId: "aaaaaaaa", out var note);
        Assert.True(ok, note);
        var ids = RomSmartCache.ListEntries().Select(e => e.Id).ToList();
        Assert.DoesNotContain("dddddddd", ids);
        Assert.Contains("aaaaaaaa", ids);
    }

    [Fact]
    public void MeasureDirectory_IncludesPartFiles()
    {
        var data = NewTempDir();
        var root = Path.Combine(data, "net-cache");
        var dir = Path.Combine(root, "eeeeeeee");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "track.bin.part"), new byte[1024]);
        RomSmartCache.ResetForTests(root);
        var bytes = RomSmartCache.MeasureDirectory(dir);
        Assert.True(bytes >= 1024);
    }

    [Fact]
    public void IdForUrl_IsStableEightHex()
    {
        var a = RomNetMaterializer.IdForUrl("http://example/a.cue");
        var b = RomNetMaterializer.IdForUrl("http://example/a.cue");
        Assert.Equal(a, b);
        Assert.Equal(8, a.Length);
        Assert.Matches("^[0-9a-f]{8}$", a);
    }

    private static void WriteCacheSettings(string data, params string[] lines)
    {
        var body = string.Join('\n', lines.Prepend("# test"));
        File.WriteAllText(Path.Combine(data, "rom-cache.txt"), body);
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcsx-smart-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}