using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv.Tests;

public sealed class GamepadNavigationTests
{
    [Fact]
    public void Keyboard_reaches_every_key_and_wraps_within_each_row()
    {
        var visited = new HashSet<int> { 0 };
        var pending = new Queue<int>(visited);
        while (pending.TryDequeue(out int key))
        {
            foreach (var (dx, dy) in new[] { (-1,0), (1,0), (0,-1), (0,1) })
            {
                int next = TvNavigation.KeyboardStep(key, dx, dy);
                Assert.InRange(next, 0, 39);
                if (visited.Add(next)) pending.Enqueue(next);
                if (dx != 0) Assert.Equal(key, TvNavigation.KeyboardStep(next, -dx, 0));
            }
        }
        Assert.Equal(40, visited.Count);
        for (int key = 36; key < 40; key++)
            Assert.Equal(key, TvNavigation.KeyboardStep(TvNavigation.KeyboardStep(key, 0, -1), 0, 1));
    }

    [Fact]
    public void Search_shortcuts_respect_back_and_select()
    {
        foreach (var (button, key) in new[] { (PadState.Y, 37), (PadState.X, 36), (PadState.Start, 39) })
        {
            int edge = 1 << button;
            Assert.Equal(key, TvNavigation.SearchShortcut(edge, edge));
            Assert.Equal(-1, TvNavigation.SearchShortcut(edge | (1 << PadState.Select), edge));
            Assert.Equal(-1, TvNavigation.SearchShortcut(edge, edge | (1 << PadState.A)));
        }
    }

    [Fact]
    public void Network_edit_jumps_are_signed_and_never_change_global_settings()
    {
        foreach (bool port in new[] { false, true })
        {
            foreach (int sign in new[] { -1, 1 })
            {
                int shoulder = 1 << (sign < 0 ? PadState.L : PadState.R);
                int trigger = 1 << (sign < 0 ? PadState.L2 : PadState.R2);
                Assert.Equal(sign * (port ? 100 : 10), TvNavigation.EditJump(port, shoulder, shoulder));
                Assert.Equal(sign * (port ? 1000 : 50), TvNavigation.EditJump(port, trigger, trigger));
                Assert.Equal(0, TvNavigation.EditJump(port, 1 << PadState.Select, shoulder | trigger));
            }
        }
    }

    [Fact]
    public void Localized_guides_keep_button_names_and_preview_can_be_closed_both_ways()
    {
        UiLocale.Load(null);
        try
        {
            foreach (var language in Enum.GetValues<AppLanguage>())
            {
                UiLocale.Set(language);
                foreach (var guide in new[] { UiStrings.FooterChoice, UiStrings.FooterAbout,
                    UiStrings.FooterSettingsRow, UiStrings.FooterNetEdit(true), UiStrings.FooterNetEdit(false) })
                {
                    Assert.Contains(UiStrings.AcceptKey, guide);
                    Assert.Contains(UiStrings.BackKey, guide);
                }
                var menu = new InGameMenuView();
                menu.Open();
                menu.Move(5);
                menu.Activate();
                int preview = VideoOptionCatalog.List(null, true).ToList().FindIndex(o => o.Id == VideoOptionId.Preview);
                Assert.True(preview >= 0);
                menu.Move(preview);
                foreach (bool back in new[] { false, true })
                {
                    menu.Activate();
                    Assert.False(menu.Root.Children[0].Visible);
                    Assert.Equal(UiStrings.FooterAbout, Assert.Single(menu.Root.Children.OfType<TextLabel>()).Text);
                    Assert.Equal(MenuAction.None, back ? menu.Back() : menu.Activate());
                    Assert.True(menu.Root.Children[0].Visible);
                    Assert.Contains(VideoOptionCatalog.Get(VideoOptionId.Preview).Name(), Focus(menu).Text);
                }
                menu.Back();
                menu.Move(2);
                menu.Activate();
                Assert.Contains(UiStrings.Cancel, Focus(menu).Text);
                Assert.Equal(MenuAction.None, menu.Activate());
                Assert.Contains(UiStrings.PauseExit, Focus(menu).Text);
            }
        }
        finally { UiLocale.Load(null); }
    }

    private static TextLabel Focus(InGameMenuView menu) =>
        Assert.Single(menu.Root.Children[0].Children.OfType<TextLabel>().Where(row => row.Visible && row.BorderlineWidth > 0));

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    public void Pause_guide_survives_status_changes_and_video_paging(int width, int height)
    {
        Window.Instance.WindowSize = new(width, height);
        var menu = new InGameMenuView();
        menu.Open();
        menu.Move(5);
        Assert.Contains(UiStrings.PauseVideoOpts, Focus(menu).Text);
        menu.Activate();
        Assert.True(menu.IsVideoPane);
        menu.StepPage(1);
        Focus(menu);
        menu.NoteHint("status");
        var guide = Assert.Single(menu.Root.Children.OfType<TextLabel>());
        Assert.Contains(UiStrings.AcceptKey, guide.Text);
        Assert.Contains(UiStrings.BackKey, guide.Text);
        Assert.InRange(guide.Position.Y + guide.Size.Height, 1, height);
        menu.Back();
        Assert.Contains(UiStrings.PauseVideoOpts, Focus(menu).Text);
        Assert.Equal(MenuAction.Resume, menu.Back());
    }

    [Fact]
    public void Resume_and_destructive_prompts_preserve_slot_and_default_to_cancel()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            GameSaveStateStore.Init(dir.FullName);
            const string game = "test.cue";
            File.WriteAllText(GameSaveStateStore.StateFilePath(game, 2), "state");
            var menu = new InGameMenuView();
            menu.SetSaveStateContext(true, game);
            menu.OpenResumeOffer(game);
            menu.Move(1);
            menu.Activate();
            menu.Move(2);
            menu.Activate();
            Assert.Contains(UiStrings.Cancel, Focus(menu).Text);
            Assert.Equal(MenuAction.None, menu.Activate());
            Assert.Contains("Slot 3", Focus(menu).Text);
            menu.Back();
            Assert.Equal(MenuAction.StartWithoutState, menu.Back());
            foreach (int row in new[] { 1, 2, 3 })
            {
                menu.Open();
                menu.Move(row);
                string origin = Focus(menu).Text;
                menu.Activate();
                menu.Move(2);
                menu.Activate();
                Assert.Contains(UiStrings.Cancel, Focus(menu).Text);
                menu.Back();
                Assert.Contains("Slot 3", Focus(menu).Text);
                menu.Back();
                Assert.Equal(origin, Focus(menu).Text);
            }
        }
        finally
        {
            GameSaveStateStore.Init(null);
            dir.Delete(true);
        }
    }
}
