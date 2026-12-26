namespace PcsxTizenTv.Tests;

public sealed class GameCoverResolverTests
{
    [Fact]
    public void Find_PrefersStemCoverBesideRom()
    {
        GameCoverResolver.ClearCache();
        var dir = Path.Combine(Path.GetTempPath(), "pcsx-cover-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var rom = Path.Combine(dir, "Gran Turismo.cue");
            File.WriteAllText(rom, "cue");
            var art = Path.Combine(dir, "Gran Turismo-cover.png");
            File.WriteAllBytes(art, new byte[512]);
            Assert.Equal(art, GameCoverResolver.Find(rom));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Find_ReturnsNullForNetworkUrl()
    {
        GameCoverResolver.ClearCache();
        Assert.Null(GameCoverResolver.Find("http://192.168.1.1/games/foo.cue"));
    }
}