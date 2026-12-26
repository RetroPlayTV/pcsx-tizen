using Tizen.TV.Accessory;
using System;
using System.Diagnostics;
using System.Threading;

namespace PcsxTizenTv.Tests;

[CollectionDefinition("SharedPadState", DisableParallelization = true)]
public sealed class SharedPadStateCollection { }

[Collection("SharedPadState")]
public sealed class TvGamePadPollTests
{
    [Fact]
    public void Poll_keeps_the_active_player_one_snapshot_when_player_two_reports_other_buttons()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { A = ButtonState.Pressed }));
        GamePad.SetState(PlayerIndex.Two, Connected(buttons: new GamePadButtons { B = ButtonState.Pressed }));

        var now = Stopwatch.GetTimestamp();
        TvGamePad.PollAt(now);
        Assert.Equal(1 << PadState.B, CoreBits());
        Assert.Equal(1, GamePad.ReadCount(PlayerIndex.Two));

        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons
        {
            A = ButtonState.Pressed,
            Start = ButtonState.Pressed,
        }));
        GamePad.SetState(PlayerIndex.Two, Connected(buttons: new GamePadButtons
        {
            B = ButtonState.Pressed,
            Y = ButtonState.Pressed,
        }));

        TvGamePad.Poll();
        Assert.Equal((1 << PadState.B) | (1 << PadState.Start), CoreBits());
        Assert.Equal(2, GamePad.ReadCount(PlayerIndex.Two));
        Assert.DoesNotContain("P2→P1", TvGamePad.Status);
    }

    [Fact]
    public void Poll_normalizes_down_right_alias_while_faces_and_actions_remain_simultaneous()
    {
        Reset();
        var now = Stopwatch.GetTimestamp();
        GamePad.SetState(PlayerIndex.One, Connected(
            buttons: new GamePadButtons
            {
                A = ButtonState.Pressed,
                B = ButtonState.Pressed,
                X = ButtonState.Pressed,
                Y = ButtonState.Pressed,
                Back = ButtonState.Pressed,
            },
            dpad: new GamePadDPad { Down = ButtonState.Pressed, Right = ButtonState.Pressed }));

        TvGamePad.PollAt(now);

        var expected = (1 << PadState.B) | (1 << PadState.A) | (1 << PadState.Y)
                     | (1 << PadState.X) | (1 << PadState.Select)
                     | (1 << PadState.Down);
        Assert.Equal(expected, CoreBits());

        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { Start = ButtonState.Pressed }));
        TvGamePad.PollAt(now + Ticks(321));
        Assert.Equal(1 << PadState.Start, CoreBits());
    }

    [Fact]
    public void Poll_normalizes_only_the_observed_down_right_pair_and_preserves_other_directions()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(
            buttons: new GamePadButtons { X = ButtonState.Pressed },
            dpad: new GamePadDPad { Down = ButtonState.Pressed, Right = ButtonState.Pressed }));
        TvGamePad.Poll();
        Assert.Equal((1 << PadState.Y) | (1 << PadState.Down), CoreBits());

        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(
            dpad: new GamePadDPad { Up = ButtonState.Pressed, Right = ButtonState.Pressed }));
        TvGamePad.Poll();
        Assert.Equal((1 << PadState.Up) | (1 << PadState.Right), CoreBits());

        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(
            dpad: new GamePadDPad { Down = ButtonState.Pressed, Left = ButtonState.Pressed }));
        TvGamePad.Poll();
        Assert.Equal((1 << PadState.Down) | (1 << PadState.Left), CoreBits());
    }

    [Fact]
    public void Poll_coalesces_short_Samsung_pulses_and_keeps_simultaneous_buttons_independent()
    {
        Reset();
        var now = Stopwatch.GetTimestamp();
        GamePad.SetState(PlayerIndex.One, Connected(
            buttons: new GamePadButtons { A = ButtonState.Pressed },
            dpad: new GamePadDPad { Down = ButtonState.Pressed }));
        TvGamePad.PollAt(now);
        Assert.Equal((1 << PadState.B) | (1 << PadState.Down), CoreBits());

        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.PollAt(now + Ticks(8));
        Assert.Equal((1 << PadState.B) | (1 << PadState.Down), CoreBits());

        // The latest TV trace showed same-direction repeat snapshots 305 ms apart.
        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.PollAt(now + Ticks(25));
        Assert.Equal(1 << PadState.Down, CoreBits()); // face actions expire independently

        GamePad.SetState(PlayerIndex.One, Connected(dpad: new GamePadDPad { Down = ButtonState.Pressed }));
        TvGamePad.PollAt(now + Ticks(305));
        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.PollAt(now + Ticks(313));
        Assert.Equal(1 << PadState.Down, CoreBits());
        TvGamePad.PollAt(now + Ticks(624));
        Assert.Equal(1 << PadState.Down, CoreBits());
        TvGamePad.PollAt(now + Ticks(626));
        Assert.Equal(0, CoreBits());

        Reset();
        now = Stopwatch.GetTimestamp();
        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { Start = ButtonState.Pressed }));
        TvGamePad.PollAt(now);
        var startBits = PadState.BitsForPort(0);
        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { Back = ButtonState.Pressed }));
        TvGamePad.PollAt(now + Ticks(8));
        var chordBits = PadState.BitsForPort(0);
        Assert.Equal((1 << PadState.Start) | (1 << PadState.Select), chordBits);
        Assert.True(PauseMenuChord.IsEdgeAcrossPorts(chordBits, 0,
            chordBits & ~startBits, 0));
        Assert.Equal(0, CoreBits()); // the host chord is intentionally removed before libretro

        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.PollAt(now + Ticks(16));
        TvGamePad.PollAt(now + Ticks(269));
        Assert.Equal(0, PadState.BitsForPort(0));
    }

    [Fact]
    public void Poll_preserves_separate_quick_action_clicks_between_direction_repeat_windows()
    {
        Reset();
        var now = Stopwatch.GetTimestamp();
        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { A = ButtonState.Pressed }));
        TvGamePad.PollAt(now);
        Assert.Equal(1 << PadState.B, CoreBits());

        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.PollAt(now + Ticks(8));
        Assert.Equal(1 << PadState.B, CoreBits());
        TvGamePad.PollAt(now + Ticks(23));
        Assert.Equal(1 << PadState.B, CoreBits());
        TvGamePad.PollAt(now + Ticks(25));
        Assert.Equal(0, CoreBits());

        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { A = ButtonState.Pressed }));
        TvGamePad.PollAt(now + Ticks(250));
        Assert.Equal(1 << PadState.B, CoreBits());
    }

    [Fact]
    public void Poll_keeps_repeated_short_action_pulses_separate_at_175ms()
    {
        Reset();
        var now = Stopwatch.GetTimestamp();
        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { A = ButtonState.Pressed }));
        TvGamePad.PollAt(now);

        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.PollAt(now + Ticks(8));
        TvGamePad.PollAt(now + Ticks(23));
        Assert.Equal(1 << PadState.B, CoreBits());
        TvGamePad.PollAt(now + Ticks(25));
        Assert.Equal(0, CoreBits());

        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { A = ButtonState.Pressed }));
        TvGamePad.PollAt(now + Ticks(175));
        Assert.Equal(1 << PadState.B, CoreBits());
        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.PollAt(now + Ticks(183));
        TvGamePad.PollAt(now + Ticks(231));
        Assert.Equal(0, CoreBits());
        var telemetry = PadInputTelemetry.Read();
        Assert.Equal(2, telemetry.CorePresses);
        Assert.Equal(2, telemetry.CoreReleases);
    }

    [Fact]
    public void Poll_keeps_left_stick_motion_and_face_action_in_the_same_snapshot()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(
            buttons: new GamePadButtons { A = ButtonState.Pressed },
            thumbSticks: new GamePadThumbSticks
            {
                Left = new GamePadThumbStick { X = -0.8f, Y = 0f },
            }));

        TvGamePad.Poll();

        Assert.Equal((1 << PadState.B) | (1 << PadState.Left), CoreBits());
        Assert.True(PadState.AnalogAxis(0, 0, 0) < -18000);
    }

    [Fact]
    public void Poll_holds_directions_and_handles_100_action_press_release_cycles()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(dpad: new GamePadDPad { Down = ButtonState.Pressed }));
        var now = Stopwatch.GetTimestamp();
        TvGamePad.PollAt(now);

        for (var frame = 0; frame < 300; frame++)
        {
            now += Ticks(8);
            TvGamePad.PollAt(now);
            Assert.Equal(1 << PadState.Down, CoreBits());
        }

        for (var click = 0; click < 100; click++)
        {
            now += Ticks(300);
            GamePad.SetState(PlayerIndex.One, Connected(
                buttons: new GamePadButtons { A = ButtonState.Pressed },
                dpad: new GamePadDPad { Down = ButtonState.Pressed }));
            TvGamePad.PollAt(now);
            Assert.Equal((1 << PadState.Down) | (1 << PadState.B), CoreBits());

            GamePad.SetState(PlayerIndex.One, Connected(dpad: new GamePadDPad { Down = ButtonState.Pressed }));
            now += Ticks(8);
            TvGamePad.PollAt(now);
            Assert.Equal((1 << PadState.Down) | (1 << PadState.B), CoreBits());

            now += Ticks(240);
            TvGamePad.PollAt(now);
            Assert.Equal(1 << PadState.Down, CoreBits());
        }

        GamePad.SetState(PlayerIndex.One, Connected());
        now += Ticks(321);
        TvGamePad.PollAt(now);
        Assert.Equal(0, CoreBits());
    }

    [Fact]
    public void Poll_treats_neutral_snapshots_and_temporary_read_errors_as_the_same_stable_source()
    {
        Reset();
        PadState.SetEvdevConnected(0, true);
        PadState.SetButton(0, PadState.X, true);
        GamePad.SetState(PlayerIndex.One, Connected(dpad: new GamePadDPad { Down = ButtonState.Pressed }));

        var now = Stopwatch.GetTimestamp();
        TvGamePad.PollAt(now);
        Assert.Equal(1 << PadState.Down, CoreBits());

        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.PollAt(now + Ticks(120));
        Assert.Equal(1 << PadState.Down, CoreBits());
        TvGamePad.PollAt(now + Ticks(321));
        Assert.Equal(0, CoreBits());

        GamePad.FailNextRead(PlayerIndex.One);
        TvGamePad.PollAt(now + Ticks(330));
        Assert.Equal(0, CoreBits());

        GamePad.SetState(PlayerIndex.One, Connected(dpad: new GamePadDPad { Down = ButtonState.Pressed }));
        TvGamePad.PollAt(now + Ticks(340));
        Assert.Equal(1 << PadState.Down, CoreBits());
    }

    [Fact]
    public void Poll_does_not_select_player_two_after_a_transient_player_one_api_error()
    {
        Reset();
        GamePad.SetState(PlayerIndex.Two, Connected(buttons: new GamePadButtons { B = ButtonState.Pressed }));
        GamePad.FailNextRead(PlayerIndex.One);

        TvGamePad.Poll();
        Assert.Equal(0, CoreBits());
        Assert.Equal(0, GamePad.ReadCount(PlayerIndex.Two));

        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { A = ButtonState.Pressed }));
        TvGamePad.Poll();
        Assert.Equal(1 << PadState.B, CoreBits());
        Assert.Equal(1, GamePad.ReadCount(PlayerIndex.Two));
    }

    [Fact]
    public void Poll_promotes_player_two_only_when_player_one_is_disconnected()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, new GamePadState { IsConnected = false });
        GamePad.SetState(PlayerIndex.Two, Connected(buttons: new GamePadButtons { B = ButtonState.Pressed }));

        TvGamePad.Poll();

        Assert.Equal(1 << PadState.A, CoreBits());
        Assert.Contains("P2→P1", TvGamePad.Status);
    }

    [Fact]
    public void Poll_keeps_neutral_connected_player_one_and_never_selects_active_player_two()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected());
        GamePad.SetState(PlayerIndex.Two, Connected(buttons: new GamePadButtons { A = ButtonState.Pressed }));

        TvGamePad.Poll();

        Assert.Equal(0, CoreBits());
        Assert.Equal(1, GamePad.ReadCount(PlayerIndex.Two));
        Assert.DoesNotContain("P2→P1", TvGamePad.Status);

        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { B = ButtonState.Pressed }));
        TvGamePad.Poll();
        Assert.Equal(1 << PadState.A, CoreBits());
        Assert.Equal(2, GamePad.ReadCount(PlayerIndex.Two));
    }

    [Fact]
    public void Panel_navigation_consumes_one_raw_direction_pulse_without_repeating_the_latched_core_mask()
    {
        Reset();
        var now = Stopwatch.GetTimestamp();
        GamePad.SetState(PlayerIndex.One, Connected(
            dpad: new GamePadDPad { Down = ButtonState.Pressed, Right = ButtonState.Pressed }));
        TvGamePad.PollAt(now);

        var hold = 0;
        var last = UiNavDir.None;
        Assert.True(TvUiNav.TickFromInput(ref hold, ref last, out var direction));
        Assert.Equal(UiNavDir.Down, direction);
        Assert.Equal(1 << PadState.Down, PadState.UiBits &
            ((1 << PadState.Down) | (1 << PadState.Right)));

        // The core's digital hold remains latched, but the panel consumes no second move.
        Assert.False(TvUiNav.TickFromInput(ref hold, ref last, out direction));
        Assert.Equal(UiNavDir.None, direction);

        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.PollAt(Stopwatch.GetTimestamp());
        GamePad.SetState(PlayerIndex.One, Connected(
            dpad: new GamePadDPad { Down = ButtonState.Pressed, Right = ButtonState.Pressed }));
        TvGamePad.PollAt(Stopwatch.GetTimestamp());
        Assert.True(TvUiNav.TickFromInput(ref hold, ref last, out direction));
        Assert.Equal(UiNavDir.Down, direction);
        Assert.False(TvUiNav.TickFromInput(ref hold, ref last, out direction));
    }

    [Fact]
    public void Poll_keeps_state_through_two_failed_reads_then_clears_and_reconnects_cleanly()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(dpad: new GamePadDPad { Left = ButtonState.Pressed }));
        TvGamePad.Poll();
        Assert.Equal(1 << PadState.Left, CoreBits());

        GamePad.SetState(PlayerIndex.One, new GamePadState { IsConnected = false });
        TvGamePad.Poll();
        Assert.Equal(1 << PadState.Left, CoreBits());
        TvGamePad.Poll();
        Assert.Equal(1 << PadState.Left, CoreBits());
        TvGamePad.Poll();
        Assert.Equal(0, CoreBits());

        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { B = ButtonState.Pressed }));
        TvGamePad.Poll();
        Assert.Equal(1 << PadState.A, CoreBits());
    }

    [Fact]
    public void Poll_uses_player_one_without_querying_player_two_when_count_api_fails()
    {
        Reset();
        GamePad.FailMaximumCount();
        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { Y = ButtonState.Pressed }));
        GamePad.SetState(PlayerIndex.Two, Connected(buttons: new GamePadButtons { A = ButtonState.Pressed }));

        TvGamePad.Poll();

        Assert.Equal(1 << PadState.X, CoreBits());
        Assert.Equal(0, GamePad.ReadCount(PlayerIndex.Two));
    }

    [Fact]
    public void Poll_and_core_can_run_at_20_and_60_hz_without_releasing_a_held_direction()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(dpad: new GamePadDPad { Down = ButtonState.Pressed }));

        for (var coreFrame = 0; coreFrame < 60; coreFrame++)
        {
            if (coreFrame % 3 == 0)
                TvGamePad.Poll();
            Assert.Equal(1 << PadState.Down, CoreBits());
        }

        var telemetry = PadInputTelemetry.Read();
        Assert.Equal(20, telemetry.PollCount);
        Assert.Equal(60, telemetry.CoreSnapshotCount);
        Assert.True(telemetry.ApiPresses >= 1);
        Assert.Equal(0, telemetry.ApiReleases);
        Assert.Equal(1 << PadState.Down, telemetry.CoreMask);
    }

    [Fact]
    public void Dedicated_worker_polls_the_Samsung_API_and_keeps_a_held_direction_for_the_core()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(dpad: new GamePadDPad { Down = ButtonState.Pressed }, packet: 1));
        TvGamePad.StartPolling();

        try
        {
            Assert.True(SpinWait.SpinUntil(
                () => PadInputTelemetry.Read().PollCount >= 4,
                TimeSpan.FromSeconds(2)));

            for (var frame = 0; frame < 60; frame++)
            {
                Assert.Equal(1 << PadState.Down, CoreBits());
                Thread.Sleep(1);
            }

            Assert.True(PadInputTelemetry.Read().PollCount >= 4);
            Assert.Equal(1 << PadState.Down, PadInputTelemetry.Read().CoreMask);
        }
        finally
        {
            TvGamePad.StopPolling();
            TvGamePad.ShutdownPolling();
        }
    }

    [Fact]
    public void Poll_records_packet_changes_for_a_click_that_begins_and_ends_between_queries()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(packet: 1));
        TvGamePad.Poll();

        GamePad.SetState(PlayerIndex.One, Connected(
            buttons: new GamePadButtons { A = ButtonState.Pressed }, packet: 2));
        GamePad.SetState(PlayerIndex.One, Connected(packet: 3));
        TvGamePad.Poll();
        CoreBits();

        var telemetry = PadInputTelemetry.Read();
        Assert.Equal(1, telemetry.HiddenPacketChanges);
        Assert.Equal(0, telemetry.CoreMask);
    }

    [Fact]
    public void Poll_and_core_telemetry_count_edges_and_report_the_actual_core_mask()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(dpad: new GamePadDPad { Right = ButtonState.Pressed }, packet: 1));
        var now = Stopwatch.GetTimestamp();
        TvGamePad.PollAt(now);
        Assert.Equal(1 << PadState.Right, CoreBits());
        GamePad.SetState(PlayerIndex.One, Connected(packet: 2));
        TvGamePad.PollAt(now + Ticks(321));
        Assert.Equal(0, CoreBits());

        var telemetry = PadInputTelemetry.Read();
        Assert.Equal(1, telemetry.ApiPresses);
        Assert.Equal(1, telemetry.ApiReleases);
        Assert.Equal(1, telemetry.CorePresses);
        Assert.Equal(1, telemetry.CoreReleases);
        Assert.Equal(0, telemetry.CoreMask);
        Assert.Equal("Samsung", telemetry.Source);
        Assert.Equal(1, telemetry.ApiPlayer);
        Assert.True(telemetry.PollMaxMs >= telemetry.PollMinMs);
        Assert.StartsWith("poll ", PadInputTelemetry.HudLines().PollLine);
        Assert.StartsWith("srcs p1 ", PadInputTelemetry.HudLines().InputLine);
        Assert.True(PadInputTelemetry.HudLines().InputLine.Length <= 52);
    }

    [Fact]
    public void Poll_keeps_a_held_button_during_two_temporary_api_failures()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(buttons: new GamePadButtons { A = ButtonState.Pressed }));
        TvGamePad.Poll();
        Assert.Equal(1 << PadState.B, CoreBits());

        GamePad.FailNextRead(PlayerIndex.One);
        TvGamePad.Poll();
        Assert.Equal(1 << PadState.B, CoreBits());
        GamePad.FailNextRead(PlayerIndex.One);
        TvGamePad.Poll();
        Assert.Equal(1 << PadState.B, CoreBits());

        Assert.Equal(2, PadInputTelemetry.Read().FailedPollCount);
    }

    [Fact]
    public void Evdev_click_between_samsung_queries_reaches_the_core_and_is_counted_once()
    {
        Reset();
        PadState.SetEvdevConnected(0, true);
        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.Poll();

        PadState.SetButton(0, PadState.B, true);
        PadState.SetButton(0, PadState.B, false);
        Assert.Equal(1 << PadState.B, CoreBits());
        Assert.Equal(0, CoreBits());

        var telemetry = PadInputTelemetry.Read();
        Assert.Equal(1, telemetry.PollCount);
        Assert.Equal(1, telemetry.CorePresses);
        Assert.Equal(1, telemetry.CoreReleases);
    }

    [Fact]
    public void Clear_transient_input_and_focus_change_keep_the_physical_held_snapshot()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(dpad: new GamePadDPad { Up = ButtonState.Pressed }));
        TvGamePad.Poll();
        Assert.Equal(1 << PadState.Up, CoreBits());

        PadInputTelemetry.RecordFocus(false);
        PadState.ClearTransientInput();
        TvGamePad.Poll();
        PadInputTelemetry.RecordFocus(true);
        Assert.Equal(1 << PadState.Up, CoreBits());

        var telemetry = PadInputTelemetry.Read();
        Assert.True(telemetry.Focused);
        Assert.Equal(1, telemetry.FocusChanges);
    }

    [Fact]
    public void Core_analog_read_stays_on_the_same_sample_as_the_latched_digital_state()
    {
        Reset();
        GamePad.SetState(PlayerIndex.One, Connected(
            dpad: new GamePadDPad { Down = ButtonState.Pressed },
            thumbSticks: new GamePadThumbSticks { Left = new GamePadThumbStick { X = 0.7f, Y = 0.2f } }));
        TvGamePad.Poll();
        Assert.Equal(1 << PadState.Down, CoreBits());
        var latchedX = PadState.LatchedAnalogAxis(0, 0, 0);

        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.Poll();

        Assert.Equal((short)0, PadState.AnalogAxis(0, 0, 0));
        Assert.Equal(latchedX, PadState.LatchedAnalogAxis(0, 0, 0));
        Assert.NotEqual((short)0, latchedX);
    }

    [Fact]
    public void Samsung_dual_pad_hold_release_and_mirror_detection()
    {
        Reset();
        var start=Stopwatch.GetTimestamp();
        var same=Connected(buttons:new GamePadButtons { A=ButtonState.Pressed });
        GamePad.SetState(PlayerIndex.One,same);
        GamePad.SetState(PlayerIndex.Two,same);
        TvGamePad.PollAt(start);
        Assert.Equal(1 << PadState.B,CoreBits());
        Assert.Equal(0,PadState.LatchedBits(1));
        var other=Connected(buttons:new GamePadButtons { B=ButtonState.Pressed });
        GamePad.SetState(PlayerIndex.Two,other);
        for(int i=1;i<=300;i++)
        {
            TvGamePad.PollAt(start+Ticks(16*i));
            Assert.Equal(1 << PadState.B,CoreBits());
            Assert.Equal(1 << PadState.A,PadState.LatchedBits(1));
        }
        GamePad.SetState(PlayerIndex.Two,same);
        TvGamePad.PollAt(start+Ticks(4900));
        TvGamePad.PollAt(start+Ticks(5010));
        Assert.Equal(1 << PadState.B,CoreBits());
        Assert.Equal(1 << PadState.B,PadState.LatchedBits(1));
        GamePad.SetState(PlayerIndex.Two,Connected());
        TvGamePad.PollAt(start+Ticks(5110));
        Assert.Equal(1 << PadState.B,CoreBits());
        Assert.Equal(0,PadState.LatchedBits(1));
        GamePad.SetState(PlayerIndex.Two,other);
        TvGamePad.PollAt(start+Ticks(5210));
        GamePad.SetState(PlayerIndex.Two,default);
        TvGamePad.PollAt(start+Ticks(5220));
        Assert.Equal(1 << PadState.B,CoreBits());
        Assert.Equal(0,PadState.LatchedBits(1));
    }

    [Fact]
    public void Dual_analog_independent_sticks_no_synthetic_hat_and_center_return()
    {
        Reset();
        var start=Stopwatch.GetTimestamp();
        GamePad.SetState(PlayerIndex.One,Connected(thumbSticks:new GamePadThumbSticks
        {
            Left=new GamePadThumbStick { X=1, Y=1 }, Right=new GamePadThumbStick { X=-1, Y=0 }
        }));
        GamePad.SetState(PlayerIndex.Two,Connected(dpad:new GamePadDPad {Left=ButtonState.Pressed},
            thumbSticks:new GamePadThumbSticks
            {
                Left=new GamePadThumbStick { X=0.04f, Y=0.05f }, Right=new GamePadThumbStick { X=0, Y=-1 }
            }));
        TvGamePad.PollAt(start);
        PadState.LatchForCore(true,true);
        Assert.Equal(0,PadState.LatchedBits(0));
        Assert.Equal(1 << PadState.Left,PadState.LatchedBits(1));
        Assert.InRange(PadState.LatchedAnalogAxis(0,0,0),22000,24000);
        Assert.InRange(PadState.LatchedAnalogAxis(0,0,1),-24000,-22000);
        Assert.Equal(-32767,PadState.LatchedAnalogAxis(0,1,0));
        Assert.Equal(0,PadState.LatchedAnalogAxis(1,0,0));
        Assert.Equal(32767,PadState.LatchedAnalogAxis(1,1,1));
        GamePad.SetState(PlayerIndex.One,Connected());
        GamePad.SetState(PlayerIndex.Two,Connected());
        TvGamePad.PollAt(start+Ticks(20));
        PadState.LatchForCore(true,true);
        for(int p=0;p<2;p++)
        for(uint stick=0;stick<2;stick++)
        for(uint axis=0;axis<2;axis++) Assert.Equal(0,PadState.LatchedAnalogAxis(p,stick,axis));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reversing_sticks_replaces_direction_on_both_ports_and_center_releases(bool vertical)
    {
        Reset();
        var start = Stopwatch.GetTimestamp();
        GamePadState Stick(int sign) => Connected(thumbSticks: new GamePadThumbSticks
        {
            Left = new GamePadThumbStick { X = vertical ? 0 : sign, Y = vertical ? sign : 0 }
        });
        var positive = 1 << (vertical ? PadState.Up : PadState.Right);
        var negative = 1 << (vertical ? PadState.Down : PadState.Left);
        for (int i = 0; i < 3; i++)
        {
            int sign = i == 0 ? 1 : i == 1 ? -1 : 0;
            GamePad.SetState(PlayerIndex.One, Stick(sign));
            GamePad.SetState(PlayerIndex.Two, Stick(-sign));
            TvGamePad.PollAt(start + Ticks(8 * i));
            PadState.LatchForCore();
            Assert.Equal(sign == 0 ? 0 : sign > 0 ? positive : negative, PadState.LatchedBits(0));
            Assert.Equal(sign == 0 ? 0 : sign > 0 ? negative : positive, PadState.LatchedBits(1));
            int expected = (vertical ? -32767 : 32767) * sign;
            Assert.Equal(expected, PadState.LatchedAnalogAxis(0, 0, vertical ? 1u : 0u));
            Assert.Equal(-expected, PadState.LatchedAnalogAxis(1, 0, vertical ? 1u : 0u));
        }
    }

    [Fact]
    public void Opposite_dpad_pulse_cancels_only_its_axis_on_each_port()
    {
        Reset();
        var start = Stopwatch.GetTimestamp();
        var up = Connected(dpad: new GamePadDPad { Up = ButtonState.Pressed, Left = ButtonState.Pressed });
        var down = Connected(dpad: new GamePadDPad { Down = ButtonState.Pressed });
        GamePad.SetState(PlayerIndex.One, up);
        GamePad.SetState(PlayerIndex.Two, down);
        TvGamePad.PollAt(start);
        GamePad.SetState(PlayerIndex.One, down);
        GamePad.SetState(PlayerIndex.Two, up);
        TvGamePad.PollAt(start + Ticks(8));
        GamePad.SetState(PlayerIndex.One, Connected());
        GamePad.SetState(PlayerIndex.Two, Connected());
        TvGamePad.PollAt(start + Ticks(16));
        Assert.Equal((1 << PadState.Down) | (1 << PadState.Left), CoreBits());
        Assert.Equal((1 << PadState.Up) | (1 << PadState.Left), PadState.LatchedBits(1));
    }

    [Fact]
    public void Fast_actions_release_before_next_tap_and_survive_a_slow_core_frame()
    {
        Reset();
        var start = Stopwatch.GetTimestamp();
        void Sample(int ms, bool pressed)
        {
            GamePad.SetState(PlayerIndex.One, pressed ? Connected(buttons: new GamePadButtons { A = ButtonState.Pressed }) : Connected());
            GamePad.SetState(PlayerIndex.Two, pressed ? Connected(buttons: new GamePadButtons { RightShoulder = ButtonState.Pressed }) : Connected());
            TvGamePad.PollAt(start + Ticks(ms));
        }
        void Frame(bool pressed)
        {
            Assert.Equal(pressed ? 1 << PadState.B : 0, CoreBits());
            Assert.Equal(pressed ? 1 << PadState.R : 0, PadState.LatchedBits(1));
        }
        Sample(0, true);
        Frame(true);
        Sample(8, false);
        Sample(32, false);
        Frame(false);
        Sample(40, true);
        Sample(48, false);
        Sample(104, false);
        Frame(true);
        Frame(false);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Linux_reversal_between_frames_keeps_only_latest_direction_and_short_action(int source)
    {
        Reset();
        try
        {
            PadState.ConfigurePhysicalPair(true);
            Action<int, int, bool> set = source == 0 ? PadState.SetStickDirection :
                source == 1 ? PadState.SetAxisDirection : PadState.SetButton;
            for (int port = 0; port < 2; port++)
            {
                int first = port == 0 ? PadState.Up : PadState.Right;
                int last = port == 0 ? PadState.Down : PadState.Left;
                set(port, first, true);
                set(port, first, false);
                set(port, last, true);
                PadState.SetButton(port, PadState.B, true);
                PadState.SetButton(port, PadState.B, false);
            }
            Assert.Equal((1 << PadState.Down) | (1 << PadState.B), CoreBits());
            Assert.Equal((1 << PadState.Left) | (1 << PadState.B), PadState.LatchedBits(1));
            Assert.Equal(1 << PadState.Down, CoreBits());
            Assert.Equal(1 << PadState.Left, PadState.LatchedBits(1));
        }
        finally { Reset(); }
    }

    [Fact]
    public void Mixed_linux_reversal_cancels_old_samsung_repeat_until_a_fresh_press()
    {
        Reset();
        var start = Stopwatch.GetTimestamp();
        var up = Connected(dpad: new GamePadDPad { Up = ButtonState.Pressed });
        PadState.SetEvdevConnected(0, true);
        GamePad.SetState(PlayerIndex.One, up);
        TvGamePad.PollAt(start);
        Assert.Equal(1 << PadState.Up, CoreBits());
        GamePad.SetState(PlayerIndex.One, Connected());
        TvGamePad.PollAt(start + Ticks(8));
        PadState.SetStickDirection(0, PadState.Down, true);
        Assert.Equal(1 << PadState.Down, CoreBits());
        PadState.SetStickDirection(0, PadState.Down, false);
        TvGamePad.PollAt(start + Ticks(16));
        Assert.Equal(0, CoreBits());
        GamePad.SetState(PlayerIndex.One, up);
        TvGamePad.PollAt(start + Ticks(24));
        Assert.Equal(1 << PadState.Up, CoreBits());
    }

    private static int CoreBits()
    {
        PadState.LatchForCore();
        return PadState.LatchedBits(0);
    }

    private static GamePadState Connected(GamePadButtons buttons = default, GamePadDPad dpad = default,
        GamePadThumbSticks thumbSticks = default, GamePadTriggers triggers = default, long packet = 0) => new()
    {
        IsConnected = true,
        PacketNumber = packet,
        Buttons = buttons,
        DPad = dpad,
        ThumbSticks = thumbSticks,
        Triggers = triggers,
    };

    private static long Ticks(int milliseconds) =>
        Math.Max(1, Stopwatch.Frequency * milliseconds / 1000);

    private static void Reset()
    {
        TvGamePad.ResetForTests();
        GamePad.Reset();
        PadInputTelemetry.ResetForTests();
        PadState.Clear();
        PadState.SetGamePadConnected(0, false);
        PadState.SetGamePadConnected(1, false);
        PadState.SetEvdevConnected(0, false);
        PadState.SetEvdevConnected(1, false);
    }
}
