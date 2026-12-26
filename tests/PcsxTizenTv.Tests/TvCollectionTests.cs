namespace PcsxTizenTv.Tests;

public sealed class TvCollectionTests
{
    [Fact]
    public void SavedProjectionSurvivesReorderingAndEmptyFilters()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var games = Enumerable.Range(0, 200).Select(i => new GameEntry($"Game {i}", $"usb/{i}")).ToArray();
            var view = new TvCollection(dir.FullName);
            view.SetGames(games, null);
            view.Move(199);
            Assert.True(view.Toggle());
            Assert.True(view.Played(games[199]));
            view.Played(games[20]);
            view.Played(games[199]);
            view = new TvCollection(dir.FullName);
            view.SetGames(games.Reverse().ToArray(), null);
            view.SelectTab(1);
            Assert.Equal(new[] { 0, 179 }, view.Indices);
            view.SelectTab(2);
            Assert.Equal("usb/199", view.Selected?.Path);
            view.Search("no match");
            Assert.Null(view.Selected);
            view.Search("GAME 199");
            Assert.True(view.Toggle());
            Assert.Null(view.Selected);
            view.SelectTab(0);
            view.Move(5);
            var chosen = view.Selected?.Path;
            view.Sort();
            Assert.Equal(chosen, view.Selected?.Path);
            view.SetGames(Array.Empty<GameEntry>(), chosen);
            Assert.Null(view.Selected);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void DetailFilterPreservesFlatColorAlphaAndBorderAndLimitsContrast()
    {
        var src = Enumerable.Repeat((byte)80, 36).ToArray();
        var dst = new byte[36];
        VideoDetailFilter.Apply(src, dst, 3, 3);
        Assert.Equal(src, dst);
        src[16] = 250;
        src[17] = 180;
        src[18] = 128;
        VideoDetailFilter.Apply(src, dst, 3, 3);
        Assert.Equal(new byte[] {255, 189, 137, 80}, dst[16..20]);
        Assert.Equal(src[..16], dst[..16]);
        Assert.Equal(src[20..], dst[20..]);
        Assert.Equal(250, src[16]);
    }
}
