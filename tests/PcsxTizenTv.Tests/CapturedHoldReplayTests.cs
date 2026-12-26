using System;
using System.Collections.Generic;
using System.Diagnostics;
using Tizen.TV.Accessory;

namespace PcsxTizenTv.Tests;

/// <summary>
/// Replays the real TV capture hold-capture-2251.log (15 Dec, js2 Microsoft X-Box 360 pad on P1).
/// joydev number 2 = Linux code 307 arrived with Samsung X (Square); number 3 = 308 with Samsung Y
/// (Triangle): this driver swaps BTN_NORTH/BTN_WEST, so the face filter rejected both holds.
/// </summary>
[Collection("SharedPadState")]
public sealed class CapturedHoldReplayTests
{
    private const int Code307 = 307, Code308 = 308, CodeSouth = 304, CodeEast = 305;

    private abstract record Ev(double Ms);
    private sealed record Linux(double Ms, int Code, bool Down) : Ev(Ms);
    private sealed record Samsung(double Ms, GamePadButtons Buttons) : Ev(Ms);

    private static GamePadButtons None => default;

    private static void Layout()
    {
        TvGamePad.ResetForTests();
        GamePad.Reset();
        PadInputTelemetry.ResetForTests();
        PadState.Clear();
        PadState.SetEvdevConnected(0, true);
        PadState.SetEvdevConnected(1, true);
        var router = new LinuxDirectionRouter();
        router.ObserveHat("/dev/input/js2_Microsoft_X-Box_360_pad", false, 32767, false);
        router.ObserveHat("/dev/input/js2_Microsoft_X-Box_360_pad", false, 0, false);
        GamePad.SetState(PlayerIndex.One, new GamePadState { IsConnected = true });
    }

    /// <summary>8 ms Samsung polls and a ~60 Hz core latch, events applied at their logged times.</summary>
    private static List<(double Ms, int Bits)> Replay(IReadOnlyList<Ev> events, double from, double to)
    {
        var start = Stopwatch.GetTimestamp();
        long At(double ms) => start + (long)((ms - from) * Stopwatch.Frequency / 1000.0);
        var frames = new List<(double, int)>();
        var next = 0;
        var nextPoll = from;
        var nextLatch = from + 4;
        for (var ms = from; ms <= to; ms += 0.25)
        {
            while (next < events.Count && events[next].Ms <= ms)
            {
                switch (events[next])
                {
                    case Linux l:
                        PadState.SetButton(0, ControllerInputMap.FromLinuxButtonCode(l.Code), l.Down);
                        break;
                    case Samsung s:
                        GamePad.SetState(PlayerIndex.One, new GamePadState { IsConnected = true, Buttons = s.Buttons });
                        break;
                }
                next++;
            }
            if (ms >= nextPoll) { TvGamePad.PollAt(At(ms)); nextPoll += 8; }
            if (ms >= nextLatch)
            {
                PadState.LatchForCore();
                frames.Add((ms, PadState.LatchedBits(0)));
                nextLatch += 1000.0 / 60;
            }
        }
        return frames;
    }

    private static void AssertHeld(List<(double Ms, int Bits)> frames, int bit, double pressMs, double releaseMs)
    {
        foreach (var (ms, bits) in frames)
        {
            if (ms >= pressMs + 17 && ms < releaseMs)
                Assert.True(bits == bit, $"at {ms:F1} ms core={bits:x5}, expected {bit:x5}");
            if (ms >= releaseMs + 60)
                Assert.Equal(0, bits);
        }
    }

    [Fact]
    public void Captured_square_hold_177500_stays_square_until_joydev_release()
    {
        Layout();
        var f = Replay(new Ev[]
        {
            new Linux(177500.82, Code307, true),
            new Samsung(177501.50, new GamePadButtons { X = ButtonState.Pressed }),
            new Samsung(177514.97, None),
            new Linux(177687.86, Code307, false),
        }, 177480, 177800);
        AssertHeld(f, 1 << PadState.Y, 177500.82, 177687.86);
    }

    [Fact]
    public void Captured_triangle_hold_177863_stays_triangle_until_joydev_release()
    {
        Layout();
        var f = Replay(new Ev[]
        {
            new Samsung(177863.15, new GamePadButtons { Y = ButtonState.Pressed }),
            new Linux(177863.21, Code308, true),
            new Samsung(177879.42, None),
            new Linux(178066.66, Code308, false),
        }, 177840, 178200);
        AssertHeld(f, 1 << PadState.X, 177863.21, 178066.66);
    }

    [Fact]
    public void Captured_cross_and_circle_holds_are_unchanged()
    {
        Layout();
        var f = Replay(new Ev[]
        {
            new Samsung(176782.05, new GamePadButtons { A = ButtonState.Pressed }),
            new Linux(176783.65, CodeSouth, true),
            new Samsung(176795.49, None),
            new Linux(176970.58, CodeSouth, false),
            new Samsung(177136.57, new GamePadButtons { B = ButtonState.Pressed }),
            new Linux(177143.44, CodeEast, true),
            new Samsung(177156.15, None),
            new Linux(177322.28, CodeEast, false),
        }, 176760, 177450);
        AssertHeld(f.FindAll(x => x.Ms < 177100), 1 << PadState.B, 176783.65, 176970.58);
        AssertHeld(f.FindAll(x => x.Ms >= 177100), 1 << PadState.A, 177143.44, 177322.28);
    }

    [Fact]
    public void Square_and_triangle_held_three_seconds_with_the_captured_onset()
    {
        Layout();
        var f = Replay(new Ev[]
        {
            new Linux(1000.82, Code307, true),
            new Samsung(1001.50, new GamePadButtons { X = ButtonState.Pressed }),
            new Samsung(1014.97, None),
            new Linux(4000, Code307, false),
            new Samsung(5000.15, new GamePadButtons { Y = ButtonState.Pressed }),
            new Linux(5000.21, Code308, true),
            new Samsung(5016.42, None),
            new Linux(8000, Code308, false),
        }, 980, 8200);
        AssertHeld(f.FindAll(x => x.Ms < 4500), 1 << PadState.Y, 1000.82, 4000);
        AssertHeld(f.FindAll(x => x.Ms >= 4500), 1 << PadState.X, 5000.21, 8000);
    }

    [Fact]
    public void Pad_without_the_swap_keeps_the_code_table_mapping()
    {
        Layout();
        var f = Replay(new Ev[]
        {
            new Samsung(1000, new GamePadButtons { Y = ButtonState.Pressed }), // Triangle
            new Linux(1001, Code307, true),                                    // BTN_NORTH
            new Samsung(1015, None),
            new Linux(3000, Code307, false),
        }, 980, 3200);
        AssertHeld(f, 1 << PadState.X, 1001, 3000);
    }

    [Fact]
    public void Captured_three_quick_cross_taps_count_three_times()
    {
        Layout();
        Replay(new Ev[]
        {
            new Linux(186127.58, CodeSouth, true),
            new Samsung(186128.02, new GamePadButtons { A = ButtonState.Pressed }),
            new Samsung(186139.13, None),
            new Linux(186322.43, CodeSouth, false),
            new Samsung(186450.18, new GamePadButtons { A = ButtonState.Pressed }),
            new Linux(186452.17, CodeSouth, true),
            new Samsung(186465.69, None),
            new Linux(186615.02, CodeSouth, false),
            new Samsung(186723.51, new GamePadButtons { A = ButtonState.Pressed }),
            new Linux(186728.62, CodeSouth, true),
            new Samsung(186737.86, None),
            new Linux(186883.03, CodeSouth, false),
        }, 186100, 187100);
        var telemetry = PadInputTelemetry.Read();
        Assert.Equal(3, telemetry.CorePresses);
        Assert.Equal(3, telemetry.CoreReleases);
    }
}

