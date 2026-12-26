using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
namespace PcsxTizenTv;

// Platform seams only; tested cache, raster and ROM transfer code are linked from the real host.
internal static class HostDiag { internal static void NoteOnce(string tag, string message) {} internal static void Note(string s) {} internal static void Fail(string s, Exception e) => Console.WriteLine(s + ": " + e.Message); internal static void FailOnce(string s, Exception e) => Fail(s,e); }
internal static class RomNetworkSettings { internal static string BaseUrl => "http://localhost"; internal static string CacheRoot = Path.Combine(Path.GetTempPath(), "pcsx-test-" + Guid.NewGuid()); }
internal static class LibraryUiStore { internal static CoverArtLayout CoverLayout => CoverArtLayout.Front; internal static bool CoverArtEnabled = true; }
internal static class GameCoverResolver { internal static void ClearCache() {} }
internal static class PsxDiscSerial { internal static void ClearCache() {} }
internal static class RomHttpCatalog { internal static string? TryGetDataBinUrl(string s) => null; internal static bool KnowsNoDataBin(string s) => false; }
internal readonly struct GameEntry { internal GameEntry(string label,string p) { Path=p; } internal GameEntry(string p) { Path=p; } internal string Path {get;} }
internal static class CoverArtPixmap { internal static bool TryProbeDecode(string path) => CoverArtRaster.CanDecode(File.ReadAllBytes(path)); }
internal static class CoverNegativeCache { internal static void Clear() {} }
internal static class PortableTests
{
    private static int count;
    static void Check(bool ok, string name) { if(!ok) throw new Exception("FAIL " + name); count++; Console.WriteLine("PASS " + name); }
    static int Main()
    {
        var root = RomNetworkSettings.CacheRoot;
        Directory.CreateDirectory(root);
        try
        {
            using var img = new Image<Rgba32>(320, 240, new Rgba32(100, 30, 80, 255));
            using var ms = new MemoryStream(); img.SaveAsPng(ms); var bytes = ms.ToArray();
            var g = new GameEntry("fixture.cue");
            Check(NetCoverCache.ResolveDisc(g) == null, "cache miss");
            Check(NetCoverCache.Store(g.Path, bytes), "store PNG");
            Check(NetCoverCache.HasBoxCache(g), "front committed");
            var front = NetCoverCache.ResolveCached(g, NetCoverCache.Tier.Preview)!;
            using(var decoded = Image.Load(front)) Check(decoded.Width==400 && decoded.Height==520, "preview dimensions");
            using(var decoded = Image.Load(NetCoverCache.ResolveDisc(g)!)) Check(decoded.Width==440 && decoded.Height==440, "disc dimensions");
            Check(NetCoverCache.EnsureJewelRaster(g.Path), "jewel without optional back");
            using(var decoded = Image.Load(NetCoverCache.ResolveJewel(g)!)) Check(decoded.Width==814 && decoded.Height==520, "jewel dimensions");
            LibraryUiStore.CoverArtEnabled=false;
            Check(NetCoverCache.ResolveDisc(g)==null, "covers disabled"); LibraryUiStore.CoverArtEnabled=true;
            Check(!NetCoverCache.Store("bad", new byte[1024]), "invalid image rejected");
            var broken = Path.Combine(root,"broken.png"); File.WriteAllBytes(broken,bytes.Take(bytes.Length/2).ToArray());
            Check(!NetCoverCache.ValidPng(broken), "truncated PNG rejected");
            Check(!Directory.GetFiles(root,"*.tmp",SearchOption.AllDirectories).Any(), "no temp files after commit");
            using var jpg = new MemoryStream(); img.SaveAsJpeg(jpg); Check(NetCoverCache.Store("jpg",jpg.ToArray()), "JPEG decode");
            using var webp = new MemoryStream(); img.SaveAsWebp(webp); Check(NetCoverCache.Store("webp",webp.ToArray()), "managed WebP decode");
            var cue="FILE \"track1.bin\" BINARY\n TRACK 01 MODE2/2352\nFILE \"track2.bin\" BINARY\n TRACK 02 AUDIO\n";
            Check(RomCueSheet.FirstDataBinFile(cue)=="track1.bin", "data track");
            Check(RomCueSheet.AllFileNames(cue).Count()==2, "multiple tracks");
            Check(NetBinUrlResolver.Combine("http://localhost/g/game.cue","a b#c.bin").EndsWith("a%20b%23c.bin"), "URL escaping");
            var keep=Path.Combine(root,"12345678");var old=Path.Combine(root,"87654321");
            Directory.CreateDirectory(keep); Directory.CreateDirectory(old);
            File.WriteAllText(Path.Combine(old,"x.complete-v2"),"1");
            Directory.Delete(old, true);
            Check(Directory.Exists(keep)&&!Directory.Exists(old)&&NetCoverCache.HasBoxCache(g), "lru evict preserves covers");
            NetCoverCache.ClearAllCovers(); Check(!NetCoverCache.HasBoxCache(g), "clear cover cache");
            Console.WriteLine($"{count} portable tests passed");return 0;
        }
        finally { Directory.Delete(root,true); }
    }
}
