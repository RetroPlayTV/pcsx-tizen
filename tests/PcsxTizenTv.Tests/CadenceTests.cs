using System.Runtime.InteropServices;
using Tizen.Multimedia;
using ActionKey = PcsxTizenTv.TvRemoteNav.PickerAction;

namespace PcsxTizenTv.Tests;

[Collection("SharedPadState")]
public sealed class CadenceTests
{
    [Theory]
    [InlineData("Prior", 0, -1)]
    [InlineData("Next", 0, 1)]
    [InlineData("Page_Up", 0, -1)]
    [InlineData("Page_Down", 0, 1)]
    [InlineData("XF86LowerChannel", 0, -1)]
    [InlineData("XF86RaiseChannel", 0, 1)]
    [InlineData("ChannelDown", 0, -1)]
    [InlineData("ChannelUp", 0, 1)]
    [InlineData(null, 65365, -1)]
    [InlineData(null, 65366, 1)]
    [InlineData("Up", 65362, 0)]
    public void Library_page_keys(string? name, int code, int direction) =>
        Assert.Equal(direction, TvRemoteNav.LibraryPageDirection(name, code));

    [Fact]
    public void Settings_use_west_button_once_and_preserve_select_shortcut()
    {
        int west = 1 << ControllerInputMap.FromLinuxButtonCode(ControllerInputMap.BtnWest);
        Assert.True(TvNavigation.GameSettingsPressed(west, west));
        Assert.False(TvNavigation.GameSettingsPressed(west, 0));
        Assert.False(TvNavigation.GameSettingsPressed(west | (1 << PadState.Select), west));
        Assert.False(TvNavigation.GameSettingsPressed(1 << PadState.B, 1 << PadState.B));
        Assert.False(TvNavigation.FavoritePressed(west, west));
        Assert.True(TvRemoteNav.IsGreen("XF86Green", 0));
        Assert.True(TvRemoteNav.IsGreen("ColorF1Green", 0));
        Assert.True(TvRemoteNav.IsGreen(null, 404));
        Assert.False(TvRemoteNav.IsGreen("XF86Yellow", 405));
    }

    [Fact]
    public void Favorite_uses_north_button_once_per_press_without_select()
    {
        int north = 1 << ControllerInputMap.FromLinuxButtonCode(ControllerInputMap.BtnNorth);
        Assert.True(TvNavigation.FavoritePressed(north, north));
        Assert.False(TvNavigation.FavoritePressed(north, 0));
        Assert.False(TvNavigation.FavoritePressed(north | (1 << PadState.Select), north));
        Assert.False(TvNavigation.FavoritePressed(1 << PadState.B, 1 << PadState.B));
    }

    [Theory]
    [InlineData("XF86Yellow", 0, true)]
    [InlineData("ColorF2Yellow", 0, true)]
    [InlineData(null, 405, true)]
    [InlineData("ButtonY", 0, false)]
    [InlineData("Return", 13, false)]
    public void Remote_yellow_is_distinct_from_gamepad_and_confirm(string? name, int code, bool expected) =>
        Assert.Equal(expected, TvRemoteNav.IsYellow(name, code));

    [Theory]
    [InlineData(TvNavigation.ListRows)]
    [InlineData(TvNavigation.GridSize)]
    public void Shoulder_taps_page_once_and_preserve_select_shortcuts(int size)
    {
        int left = 1 << PadState.L, right = 1 << PadState.R, select = 1 << PadState.Select;
        int next = TvNavigation.PadPageDirection(right, right);
        int previous = TvNavigation.PadPageDirection(left, left);
        Assert.Equal(size + 2, TvNavigation.Page(2, next, 25, size));
        Assert.Equal(2, TvNavigation.Page(size + 2, previous, 25, size));
        Assert.Equal(2, TvNavigation.Page(2, previous, 25, size));
        Assert.Equal(24, TvNavigation.Page(24, next, 25, size));
        Assert.Equal(0, TvNavigation.PadPageDirection(right, 0));
        Assert.Equal(0, TvNavigation.PadPageDirection(left | select, left));
        Assert.Equal(0, TvNavigation.PadPageDirection(right | select, right));
    }

    [Theory]
    [InlineData(0, -1, 12, -1)]
    [InlineData(0, 1, 12, 6)]
    [InlineData(11, -1, 12, 5)]
    [InlineData(5, 1, 8, 7)]
    [InlineData(17, 1, 20, 19)]
    [InlineData(12, -1, 24, 6)]
    [InlineData(6, 1, 24, 12)]
    [InlineData(12, 1, 13, -1)]
    [InlineData(0, 1, 0, -1)]
    public void Grid_crosses_pages_vertically_and_leaves_at_collection_edges(int cursor, int dy, int count, int expected)
    {
        Assert.Equal(12, TvNavigation.GridSize);
        Assert.Equal(expected, TvNavigation.GridVertical(cursor, dy, count));
    }

    [Fact]
    public void Grid_scrolls_one_row_and_keeps_horizontal_moves_inside_it()
    {
        Assert.Equal(5, TvNavigation.GridHorizontal(5, 1, 25));
        Assert.Equal(6, TvNavigation.GridHorizontal(6, -1, 25));
        Assert.Equal(7, TvNavigation.GridHorizontal(6, 1, 25));
        Assert.Equal(24, TvNavigation.GridHorizontal(24, 1, 25));
        Assert.Equal(0, TvNavigation.GridStart(0, 11, 25));
        Assert.Equal(6, TvNavigation.GridStart(0, 12, 25));
        Assert.Equal(6, TvNavigation.GridStart(6, 6, 25));
        Assert.Equal(0, TvNavigation.GridStart(6, 5, 25));
        Assert.Equal(18, TvNavigation.GridStart(24, 24, 25));
        Assert.Equal(0, TvNavigation.GridStart(18, 0, 0));
    }

    [Fact]
    public void Repeat_uses_deadlines_and_never_replays_stalled_ticks()
    {
        int due = 0;
        var last = UiNavDir.None;
        bool Step(int t) => TvUiNav.Tick(ref due, ref last, UiNavDir.Down, t);
        Assert.True(Step(0));
        Assert.False(Step(349));
        Assert.True(Step(372));
        Assert.False(Step(449));
        Assert.True(Step(451));
        Assert.True(Step(996));
        Assert.False(Step(997));
        Assert.True(TvUiNav.Tick(ref due, ref last, UiNavDir.Up, 998));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Key_and_pad_echoes_do_not_execute_twice(bool padFirst)
    {
        var filter = new InputEchoFilter();
        foreach (int t in new[]{100, 267, 448, 606, 780})
        {
            Assert.False(filter.Skip(ActionKey.Confirm, padFirst, t));
            Assert.True(filter.Skip(ActionKey.Confirm, !padFirst, t + 43));
            Assert.False(filter.Skip(ActionKey.Left, padFirst, t + 44));
        }
    }

    [Fact]
    public void Physical_release_cuts_synthetic_tail_without_losing_next_press()
    {
        PadState.Clear();
        try
        {
            int cross = 1 << PadState.B;
            PadState.SetEvdevConnected(0,true);
            for (int i = 0; i < 100; i++)
            {
                PadState.SetButton(0,PadState.B,true);
                PadState.PublishGamePad(0,cross,i,0,0,0,0,raw:cross);
                PadState.LatchForCore();
                Assert.Equal(cross, PadState.LatchedBits(0));
                PadState.SetButton(0,PadState.B,false);
                for (int frame = 0; frame <= i % 3; frame++)
                {
                    PadState.PublishGamePad(0,cross,i,0,0,0,0,raw:0);
                    PadState.LatchForCore();
                    Assert.Equal(0, PadState.LatchedBits(0));
                }
            }
        }
        finally { PadState.Clear(); }
    }

    [Fact]
    public void Completed_menu_tap_does_not_reappear_after_resume()
    {
        PadState.Clear();
        try
        {
            PadState.SetButton(0,PadState.B,true);
            PadState.SetButton(0,PadState.B,false);
            PadState.ClearTransientInput();
            PadState.LatchForCore();
            Assert.Equal(0, PadState.LatchedBits(0));
        }
        finally { PadState.Clear(); }
    }

    [Fact]
    public void List_crosses_pages_vertically_and_reaches_partial_last_page()
    {
        const int rows = TvNavigation.ListRows;
        Assert.Equal(16, rows);
        Assert.Equal(3, TvNavigation.LastTool(16, rows));
        Assert.Equal(4, TvNavigation.LastTool(17, rows));
        Assert.Equal(16, TvNavigation.ListVertical(15, 1, 17));
        Assert.Equal(15, TvNavigation.ListVertical(16, -1, 17));
        Assert.Equal(-1, TvNavigation.ListVertical(16, 1, 17));
        Assert.Equal(-1, TvNavigation.ListVertical(0, -1, 17));
        Assert.Equal(16, TvNavigation.Page(15, 1, 17, rows));
        Assert.Equal(31, TvNavigation.Page(15, 1, 33, rows));
        Assert.Equal(15, TvNavigation.Page(31, -1, 33, rows));
    }

    [Fact]
    public void Grid_is_default_and_both_views_persist()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            LibraryUiStore.Load(dir.FullName);
            Assert.False(LibraryUiStore.ListView);
            LibraryUiStore.ToggleView();
            LibraryUiStore.Load(dir.FullName);
            Assert.True(LibraryUiStore.ListView);
            LibraryUiStore.ToggleView();
            LibraryUiStore.Load(dir.FullName);
            Assert.False(LibraryUiStore.ListView);
            File.WriteAllText(Path.Combine(dir.FullName, "library-ui.txt"), "view=unknown");
            LibraryUiStore.Load(dir.FullName);
            Assert.False(LibraryUiStore.ListView);
        }
        finally { LibraryUiStore.Load(null); dir.Delete(true); }
    }

    [Fact]
    public void Paused_low_buffer_samples_do_not_trigger_a_skip_on_resume()
    {
        var g = new FrameskipGovernor();
        for (int i = 0; i < 300; i++) g.Update(true,true,true,true,i*16);
        Assert.True(g.CoreAuto);
        for (int i = 300; i < 310; i++) g.Status(false,false,0,80,0,i*16);
        Assert.False(g.Status(true,true,0,80,0,4960).UnderrunLikely);
    }

    [Fact]
    public async Task Pcm_producer_can_fill_free_space_during_blocked_device_write()
    {
        AudioPlayback.Writing.Reset();
        AudioPlayback.Release.Reset();
        using var audio = new TvAudioOutput();
        audio.ConfigureForGame(44100);
        var pcm = Marshal.AllocHGlobal(2048*4);
        Task<int>? producer = null;
        try
        {
            audio.WriteStereoS16(pcm,2048);
            Assert.True(AudioPlayback.Writing.Wait(2000));
            producer = Task.Run(() => audio.WriteStereoS16(pcm,512));
            Assert.Equal(512,await producer.WaitAsync(TimeSpan.FromSeconds(1)));
            Assert.Equal(2048*4,audio.CushionFillBytes);
        }
        finally
        {
            AudioPlayback.Release.Set();
            if (producer != null) await producer;
            Marshal.FreeHGlobal(pcm);
        }
    }
}
