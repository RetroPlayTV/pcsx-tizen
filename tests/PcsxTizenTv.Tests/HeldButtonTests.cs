using System;
using System.Diagnostics;
using Tizen.TV.Accessory;

namespace PcsxTizenTv.Tests;

/// <summary>
/// A held button must stay in the libretro snapshot for as long as the pad holds it.
/// The Samsung GamePad API only reports short pulses (see TvGamePadPollTests); the Linux
/// joydev interface is the one that reports the real held state.
/// </summary>
[Collection("SharedPadState")]
public sealed class HeldButtonTests
{
    public static TheoryData<int> FaceButtons => new() { PadState.B, PadState.A, PadState.Y, PadState.X };
    public static TheoryData<int> OtherButtons => new()
    {
        PadState.L, PadState.R, PadState.L2, PadState.R2, PadState.L3, PadState.R3, PadState.Start, PadState.Select,
    };

    private static GamePadState Samsung(int id) => new()
    {
        IsConnected = true,
        Buttons = new GamePadButtons
        {
            A = id == PadState.B ? ButtonState.Pressed : ButtonState.Released,
            B = id == PadState.A ? ButtonState.Pressed : ButtonState.Released,
            X = id == PadState.Y ? ButtonState.Pressed : ButtonState.Released,
            Y = id == PadState.X ? ButtonState.Pressed : ButtonState.Released,
            Start = id == PadState.Start ? ButtonState.Pressed : ButtonState.Released,
            Back = id == PadState.Select ? ButtonState.Pressed : ButtonState.Released,
            LeftShoulder = id == PadState.L ? ButtonState.Pressed : ButtonState.Released,
            RightShoulder = id == PadState.R ? ButtonState.Pressed : ButtonState.Released,
            LeftStick = id == PadState.L3 ? ButtonState.Pressed : ButtonState.Released,
            RightStick = id == PadState.R3 ? ButtonState.Pressed : ButtonState.Released,
        },
        Triggers = new GamePadTriggers
        {
            Left = id == PadState.L2 ? 1f : 0f,
            Right = id == PadState.R2 ? 1f : 0f,
        },
    };

    private static GamePadState Neutral() => new() { IsConnected = true };

    private static long Ticks(int ms) => Math.Max(1, Stopwatch.Frequency * ms / 1000);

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

    private static int Core()
    {
        PadState.LatchForCore();
        return PadState.LatchedBits(0);
    }

    /// <summary>Samsung API pulses once (as on the TV) while joydev reports the button held; 60 Hz core, 8 ms poll.</summary>
    private static void AssertHeldAcrossManyFrames(int id)
    {
        Reset();
        PadState.SetEvdevConnected(0, true);
        var now = Stopwatch.GetTimestamp();
        var bit = 1 << id;

        PadState.SetButton(0, id, true);
        GamePad.SetState(PlayerIndex.One, Samsung(id));
        TvGamePad.PollAt(now);
        Assert.Equal(bit, Core() & bit);

        GamePad.SetState(PlayerIndex.One, Neutral());
        for (var ms = 8; ms <= 2000; ms += 8)
        {
            TvGamePad.PollAt(now + Ticks(ms));
            if (ms % 16 == 0)
                Assert.True((Core() & bit) != 0, $"button {id} dropped at +{ms} ms while still held");
        }

        PadState.SetButton(0, id, false);
        TvGamePad.PollAt(now + Ticks(2008));
        TvGamePad.PollAt(now + Ticks(2400));
        Assert.Equal(0, Core() & bit);
    }

    [Theory]
    [MemberData(nameof(FaceButtons))]
    public void Held_face_button_stays_pressed_for_two_seconds_when_samsung_only_pulses(int id) =>
        AssertHeldAcrossManyFrames(id);

    [Theory]
    [MemberData(nameof(OtherButtons))]
    public void Held_shoulder_trigger_stick_and_command_buttons_stay_pressed(int id) =>
        AssertHeldAcrossManyFrames(id);

    [Fact]
    public void Held_face_button_also_works_when_linux_press_arrives_before_the_samsung_pulse()
    {
        foreach (var id in new[] { PadState.B, PadState.A, PadState.Y, PadState.X })
        {
            Reset();
            PadState.SetEvdevConnected(0, true);
            var now = Stopwatch.GetTimestamp();
            var bit = 1 << id;
            GamePad.SetState(PlayerIndex.One, Neutral());
            TvGamePad.PollAt(now);
            PadState.SetButton(0, id, true);
            // Frame sampled between the Linux press and the Samsung pulse.
            Assert.Equal(bit, Core() & bit);
            GamePad.SetState(PlayerIndex.One, Samsung(id));
            TvGamePad.PollAt(now + Ticks(16));
            GamePad.SetState(PlayerIndex.One, Neutral());
            for (var ms = 24; ms <= 1000; ms += 8)
            {
                TvGamePad.PollAt(now + Ticks(ms));
                if (ms % 16 == 0)
                    Assert.True((Core() & bit) != 0, $"button {id} dropped at +{ms} ms");
            }
        }
    }

    [Fact]
    public void Held_face_button_survives_while_a_direction_is_held_too()
    {
        foreach (var id in new[] { PadState.B, PadState.A, PadState.Y, PadState.X })
        {
            Reset();
            PadState.SetEvdevConnected(0, true);
            var now = Stopwatch.GetTimestamp();
            var bit = 1 << id;
            var down = 1 << PadState.Down;

            var s = Samsung(id);
            s.DPad = new GamePadDPad { Down = ButtonState.Pressed };
            GamePad.SetState(PlayerIndex.One, s);
            PadState.SetButton(0, PadState.Down, true);
            PadState.SetButton(0, id, true);
            TvGamePad.PollAt(now);
            GamePad.SetState(PlayerIndex.One, new GamePadState { IsConnected = true, DPad = new GamePadDPad { Down = ButtonState.Pressed } });
            for (var ms = 8; ms <= 1000; ms += 8)
            {
                TvGamePad.PollAt(now + Ticks(ms));
                if (ms % 16 == 0)
                    Assert.Equal(bit | down, Core() & (bit | down));
            }
        }
    }

    [Fact]
    public void Samsung_direction_still_filters_a_false_linux_face_alias_for_the_whole_hold()
    {
        foreach (var id in new[] { PadState.B, PadState.A, PadState.Y, PadState.X })
        {
            Reset();
            PadState.SetEvdevConnected(0, true);
            var now = Stopwatch.GetTimestamp();
            var down = 1 << PadState.Down;
            GamePad.SetState(PlayerIndex.One, new GamePadState { IsConnected = true, DPad = new GamePadDPad { Down = ButtonState.Pressed } });
            PadState.SetButton(0, PadState.Down, true);
            TvGamePad.PollAt(now);
            PadState.SetButton(0, id, true); // alias: Samsung never reports this face button
            for (var ms = 8; ms <= 1000; ms += 8)
            {
                TvGamePad.PollAt(now + Ticks(ms));
                if (ms % 16 == 0)
                    Assert.Equal(down, Core());
            }
        }
    }

    [Fact]
    public void Held_dpad_direction_is_unchanged()
    {
        Reset();
        PadState.SetEvdevConnected(0, true);
        var now = Stopwatch.GetTimestamp();
        var down = 1 << PadState.Down;
        GamePad.SetState(PlayerIndex.One, new GamePadState { IsConnected = true, DPad = new GamePadDPad { Down = ButtonState.Pressed } });
        PadState.SetButton(0, PadState.Down, true);
        TvGamePad.PollAt(now);
        GamePad.SetState(PlayerIndex.One, Neutral());
        for (var ms = 8; ms <= 2000; ms += 8)
        {
            TvGamePad.PollAt(now + Ticks(ms));
            if (ms % 16 == 0)
                Assert.Equal(down, Core());
        }
        PadState.SetButton(0, PadState.Down, false);
        TvGamePad.PollAt(now + Ticks(2400));
        Assert.Equal(0, Core());
    }

    [Theory]
    [MemberData(nameof(FaceButtons))]
    public void Held_face_button_stays_pressed_on_player_two_port(int id)
    {
        Reset();
        PadState.SetEvdevConnected(0, true);
        PadState.SetEvdevConnected(1, true);
        PadState.SetGamePadConnected(1, true);
        var bit = 1 << id;
        PadState.SetButton(1, id, true);
        PadState.ApplyMask(1, bit);
        PadState.LatchForCore();
        Assert.Equal(bit, PadState.BitsForPort(1) & bit);
        PadState.ApplyMask(1, 0); // Samsung pulse over, joydev still holds it
        for (var frame = 0; frame < 120; frame++)
        {
            PadState.LatchForCore();
            Assert.True((PadState.BitsForPort(1) & bit) != 0, $"P2 button {id} dropped at frame {frame}");
        }
        PadState.SetButton(1, id, false);
        PadState.LatchForCore();
        Assert.Equal(0, PadState.BitsForPort(1) & bit);
    }
}

