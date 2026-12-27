namespace PcsxTizenTv.Tests;

public sealed class TvCollectionTests
{
    [Fact]
    public void Letter_navigation_uses_visible_titles_and_wraps_across_nonempty_groups()
    {
        var view = new TvCollection("");
        view.SetGames(new[] { "net 007", "usb Álbum", "net Astro", "Zeta", "usb Zulu" }
            .Select(t => new GameEntry(t, t)).ToArray(), null);
        Assert.Equal(0, view.CurrentLetter);
        Assert.Equal(26, view.NextLetter(0, -1));
        view.JumpToLetter(view.NextLetter(0, 1));
        Assert.Equal(1, view.Cursor);
        Assert.Equal(1, view.CurrentLetter);
        view.JumpToLetter(view.NextLetter(1, 1));
        Assert.Equal(3, view.Cursor);
        Assert.Equal(0, view.NextLetter(26, 1));
        view.Search("Zulu");
        Assert.Equal(26, view.NextLetter(26, 1));
        Assert.False(view.HasLetter(1));
        view.Search("Missing");
        Assert.False(view.HasLetter(0));
        Assert.Equal(-1, view.Index);
    }

    [Fact]
    public void Page_arrows_flank_the_counter_and_skip_single_pages()
    {
        var c = new TvCollection("");
        Assert.Equal(0, c.StepStrip(0, 1, 20));
        c.SetGames(new[] { new GameEntry("net Zebra", "a"), new GameEntry("usb Alpha", "b") }, null);
        Assert.Equal("b", c.Selected?.Path);
        Assert.Equal(26, c.StepStrip(1, 1, 20));
        Assert.Equal(1, c.StepStrip(26, 1, 20));
        Assert.Equal(TvCollection.PreviousPage, c.StepStrip(26, 1, 1));
        Assert.Equal(TvCollection.NextPage, c.StepStrip(TvCollection.PreviousPage, 1, 1));
        Assert.Equal(1, c.StepStrip(TvCollection.NextPage, 1, 1));
        Assert.Equal(TvCollection.NextPage, c.StepStrip(1, -1, 1));
    }

    [Theory]
    [InlineData(TvNavigation.GridSize)]
    [InlineData(TvNavigation.ListRows)]
    public void Page_buttons_wrap_and_handle_partial_last_page(int size)
    {
        var c = new TvCollection("");
        c.SetGames(Enumerable.Range(0, 1504).Select(i => new GameEntry($"G{i:D4}", i.ToString())).ToArray(), null);
        c.TurnPage(-1, size);
        Assert.Equal(1503 / size * size, c.Cursor);
        c.TurnPage(1, size);
        Assert.Equal(0, c.Cursor);
        c.TurnPage(1, size);
        Assert.Equal(size, c.Cursor);
        c.TurnPage(-1, size);
        Assert.Equal(0, c.Cursor);
    }

    [Theory]
    [InlineData(TvNavigation.GridSize)]
    [InlineData(TvNavigation.ListRows)]
    public void CoverPagesFollowFilteredWindowAndStopAfterTwoLookaheads(int size)
    {
        var view = new TvCollection("");
        var games = Enumerable.Range(0, 200).Select(i => new GameEntry($"Game {i:D3}", $"usb/{i}")).ToArray();
        view.SetGames(games, null);
        view.Search("Game 1");
        var pages = view.CoverPages(6, size).Select(p => p.ToArray()).ToArray();
        Assert.Equal(3, pages.Length);
        Assert.All(pages, p => Assert.Equal(size, p.Length));
        Assert.Equal(view.Indices.Skip(6).Take(3 * size).Select(i => games[i].Path),
            pages.SelectMany(p => p).Select(g => g.Path));
        Assert.Equal(2, Assert.Single(view.CoverPages(view.Indices.Length - 2, size)).Count());
        Assert.Empty(view.CoverPages(view.Indices.Length, size));
    }

    [Fact]
    public void SavedProjectionSurvivesReorderingAndEmptyFilters()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var games = Enumerable.Range(0, 200).Select(i => new GameEntry($"Game {i:D3}", $"usb/{i}")).ToArray();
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
            view.SetGames(games, chosen);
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
