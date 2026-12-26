using System;
using System.Diagnostics;
using Tizen.TV.Accessory;
using C = PcsxTizenTv.JoydevPortPlanner.Candidate;

namespace PcsxTizenTv.Tests;

/// <summary>
/// TV trace layout (15 Dec): js0/js1 "Virtual_Gamepad" are silent and grab P1/P2 first;
/// js3 "Microsoft X-Box 360 pad" is the physical pad (HAT + live held buttons).
/// </summary>
[Collection("SharedPadState")]
public sealed class JoydevPadLayoutTests
{
    [Fact]
    public void Virtual_names_are_detected()
    {
        Assert.True(JoydevPortPlanner.IsVirtualName("Virtual_Gamepad"));
        Assert.False(JoydevPortPlanner.IsVirtualName("Microsoft_X-Box_360_pad"));
        Assert.False(JoydevPortPlanner.IsVirtualName(null));
    }

    [Fact]
    public void Live_physical_pad_takes_P1_from_silent_virtual_nodes()
    {
        var plan = JoydevPortPlanner.Plan(new[]
        {
            new C(0, true, false, 0),   // js0 Virtual_Gamepad
            new C(1, true, false, 1),   // js1 Virtual_Gamepad
            new C(-1, false, true, 2),  // js3 X-Box 360 pad, first live event
        });
        Assert.Equal(new[] { 1, -1, 0 }, plan);
    }

    [Fact]
    public void Silent_physical_pad_does_not_steal_and_virtual_only_layout_is_unchanged()
    {
        Assert.Equal(new[] { 0, 1, -1 }, JoydevPortPlanner.Plan(new[]
        {
            new C(0, true, false, 0), new C(1, true, false, 1), new C(-1, false, false, 2),
        }));
        // A live virtual node never outranks: same ports as first-come assignment.
        Assert.Equal(new[] { 0, 1 }, JoydevPortPlanner.Plan(new[]
        {
            new C(0, true, false, 0), new C(1, true, true, 1),
        }));
    }

    [Fact]
    public void Second_physical_pad_gets_P2_and_first_keeps_P1()
    {
        var plan = JoydevPortPlanner.Plan(new[]
        {
            new C(1, true, false, 0),   // virtual demoted to P2 earlier
            new C(0, false, true, 2),   // pad A
            new C(-1, false, true, 3),  // pad B now live
        });
        Assert.Equal(new[] { -1, 0, 1 }, plan);

        // Pad A stays P1 even if pad B was opened first.
        Assert.Equal(new[] { 1, 0 }, JoydevPortPlanner.Plan(new[]
        {
            new C(1, false, true, 0), new C(0, false, true, 1),
        }));
    }

    // ---- PadState with the planned layout: js3 on port 0, its HAT selected by the router.

    private static GamePadState Samsung(int id, bool down = false) => new()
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
        },
        Triggers = new GamePadTriggers
        {
            Left = id == PadState.L2 ? 1f : 0f,
            Right = id == PadState.R2 ? 1f : 0f,
        },
        DPad = new GamePadDPad { Down = down ? ButtonState.Pressed : ButtonState.Released },
    };

    private static long Ticks(int ms) => Math.Max(1, Stopwatch.Frequency * ms / 1000);

    private static LinuxDirectionRouter TraceLayout()
    {
        TvGamePad.ResetForTests();
        GamePad.Reset();
        PadInputTelemetry.ResetForTests();
        PadState.Clear();
        PadState.SetGamePadConnected(0, false);
        PadState.SetGamePadConnected(1, false);
        PadState.SetEvdevConnected(0, true);  // js3 physical (promoted)
        PadState.SetEvdevConnected(1, true);  // js0 virtual, silent
        var router = new LinuxDirectionRouter();
        router.ObserveHat("/dev/input/js3_Microsoft_X-Box_360_pad", false, 32767, false);
        router.ObserveHat("/dev/input/js3_Microsoft_X-Box_360_pad", false, 0, false);
        return router;
    }

    private static int Core()
    {
        PadState.LatchForCore();
        return PadState.LatchedBits(0);
    }

    public static TheoryData<int> Buttons => new()
    {
        PadState.B, PadState.A, PadState.Y, PadState.X,
        PadState.L, PadState.R, PadState.L2, PadState.R2, PadState.Start, PadState.Select,
    };

    [Theory]
    [MemberData(nameof(Buttons))]
    public void Physical_pad_button_held_two_seconds_stays_pressed_on_P1(int id)
    {
        TraceLayout();
        var bit = 1 << id;
        var now = Stopwatch.GetTimestamp();
        PadState.SetButton(0, id, true);              // js3 press, held
        GamePad.SetState(PlayerIndex.One, Samsung(id)); // Samsung only pulses
        TvGamePad.PollAt(now);
        Assert.Equal(bit, Core());
        GamePad.SetState(PlayerIndex.One, new GamePadState { IsConnected = true });
        for (var ms = 8; ms <= 2000; ms += 8)
        {
            TvGamePad.PollAt(now + Ticks(ms));
            if (ms % 16 == 0)
                Assert.Equal(bit, Core());
        }
        PadState.SetButton(0, id, false);
        TvGamePad.PollAt(now + Ticks(2400));
        Assert.Equal(0, Core());
    }

    [Fact]
    public void Hat_direction_is_unchanged_and_never_doubled()
    {
        var router = TraceLayout();
        var down = 1 << PadState.Down;
        var now = Stopwatch.GetTimestamp();
        router.ObserveHat("/dev/input/js3_Microsoft_X-Box_360_pad", false, 32767, false);
        PadState.SetAxisDirection(0, PadState.Down, true); // EvdevPad also feeds the port
        GamePad.SetState(PlayerIndex.One, Samsung(-1, down: true));
        TvGamePad.PollAt(now);
        GamePad.SetState(PlayerIndex.One, new GamePadState { IsConnected = true });
        for (var ms = 8; ms <= 2000; ms += 8)
        {
            TvGamePad.PollAt(now + Ticks(ms));
            if (ms % 16 == 0)
                Assert.Equal(down, Core());
        }
        router.ObserveHat("/dev/input/js3_Microsoft_X-Box_360_pad", false, 0, false);
        PadState.SetAxisDirection(0, PadState.Down, false);
        TvGamePad.PollAt(now + Ticks(2400));
        Assert.Equal(0, Core());
    }

    [Fact]
    public void Face_button_and_direction_held_together()
    {
        var router = TraceLayout();
        var both = (1 << PadState.Down) | (1 << PadState.B);
        var now = Stopwatch.GetTimestamp();
        router.ObserveHat("/dev/input/js3_Microsoft_X-Box_360_pad", false, 32767, false);
        PadState.SetAxisDirection(0, PadState.Down, true);
        PadState.SetButton(0, PadState.B, true);
        GamePad.SetState(PlayerIndex.One, Samsung(PadState.B, down: true));
        TvGamePad.PollAt(now);
        GamePad.SetState(PlayerIndex.One, Samsung(-1, down: true));
        for (var ms = 8; ms <= 2000; ms += 8)
        {
            TvGamePad.PollAt(now + Ticks(ms));
            if (ms % 16 == 0)
                Assert.Equal(both, Core());
        }
    }

    [Fact]
    public void False_face_alias_during_samsung_direction_stays_filtered()
    {
        var router = TraceLayout();
        var down = 1 << PadState.Down;
        var now = Stopwatch.GetTimestamp();
        router.ObserveHat("/dev/input/js3_Microsoft_X-Box_360_pad", false, 32767, false);
        GamePad.SetState(PlayerIndex.One, Samsung(-1, down: true));
        TvGamePad.PollAt(now);
        PadState.SetButton(0, PadState.X, true); // alias: Samsung never reports Triangle
        for (var ms = 8; ms <= 1000; ms += 8)
        {
            TvGamePad.PollAt(now + Ticks(ms));
            if (ms % 16 == 0)
                Assert.Equal(down, Core());
        }
    }

    [Fact]
    public void Quick_tap_between_frames_counts_once()
    {
        TraceLayout();
        GamePad.SetState(PlayerIndex.One, new GamePadState { IsConnected = true });
        TvGamePad.Poll();
        PadState.SetButton(0, PadState.B, true);
        PadState.SetButton(0, PadState.B, false);
        Assert.Equal(1 << PadState.B, Core());
        Assert.Equal(0, Core());
        Assert.Equal(0, Core());
        var telemetry = PadInputTelemetry.Read();
        Assert.Equal(1, telemetry.CorePresses);
        Assert.Equal(1, telemetry.CoreReleases);
    }

    [Fact]
    public void Silent_virtual_node_on_P2_never_reaches_P1()
    {
        TraceLayout();
        PadState.SetButton(1, PadState.B, true);
        for (var i = 0; i < 10; i++)
            Assert.Equal(0, Core());
    }

    [Fact]
    public void Physical_pair_is_reserved_even_if_P2_moves_first()
    {
        Assert.Equal(new[] { -1, -1, -1, 0, 1 }, JoydevPortPlanner.Plan(new[]
        {
            new C(0,true,true,0), new C(1,true,false,1),
            new C(-1,false,true,2,mapped:false),
            new C(-1,false,false,3), new C(-1,false,true,4)
        }));
    }

    [Theory]
    [InlineData(0, 2, PadState.Y)]
    [InlineData(1, 2, PadState.Y)]
    [InlineData(0, 3, PadState.X)]
    [InlineData(1, 3, PadState.X)]
    public void Opposite_samsung_slot_never_duplicates_face_or_held_hat(int port, int button, int expected)
    {
        PadState.Clear();
        try
        {
            ushort[] map = {304,305,307,308};
            var swap = JoydevPortPlanner.SwapFaceButtons("Microsoft_X-Box_360_pad", map);
            Assert.True(swap);
            Assert.False(JoydevPortPlanner.SwapFaceButtons("Other", map));
            Assert.False(JoydevPortPlanner.SwapFaceButtons("Xbox", new ushort[]{304,305,308,307}));
            PadState.SetEvdevConnected(0,true);
            PadState.SetEvdevConnected(1,true);
            PadState.ConfigurePhysicalPair(true,swap,swap);
            int other = 1-port, right = 1 << PadState.Right;
            var id = ControllerInputMap.FromJoystickButton(button,map);
            PadState.SetButton(port,id,true);
            PadState.SetAxisDirection(port,PadState.Right,true);
            PadState.SetLinuxDirections("global",right);
            PadState.PublishGamePad(other,(1 << expected) | right,1,25000,0,0,0,right);
            for (int frame=0; frame<300; frame++)
            {
                if (frame==1) PadState.PublishGamePad(other,0,2,0,0,0,0);
                PadState.LatchForCore();
                Assert.Equal(right | (1 << expected),PadState.LatchedBits(port));
                Assert.Equal(0,PadState.LatchedBits(other));
                Assert.Equal(0,PadState.LatchedAnalogAxis(other,0,0));
            }
            PadState.SetButton(port,id,false);
            PadState.SetAxisDirection(port,PadState.Right,false);
            PadState.LatchForCore();
            Assert.Equal(0,PadState.LatchedBits(0) | PadState.LatchedBits(1));
        }
        finally { PadState.Clear(); }
    }

    [Fact]
    public void Physical_hats_and_sticks_hold_and_release_independently()
    {
        PadState.Clear();
        try
        {
            PadState.SetEvdevConnected(0,true);
            PadState.SetEvdevConnected(1,true);
            PadState.ConfigurePhysicalPair(true);
            PadState.SetAxisDirection(0,PadState.Up,true);
            PadState.SetAxisDirection(1,PadState.Down,true);
            PadState.SetStickDirection(1,PadState.Left,true);
            PadState.EvdevSetStickAxis(0,false,false,23000);
            PadState.EvdevSetStickAxis(1,true,true,-22000);
            PadState.PublishGamePad(0,0,1,-22000,0,0,0);
            for (int frame=0; frame<300; frame++)
            {
                if (frame==100) PadState.SetAxisDirection(0,PadState.Up,false);
                PadState.LatchForCore(true,true);
                Assert.Equal(frame<100 ? 1 << PadState.Up : 0,PadState.LatchedBits(0));
                Assert.Equal(1 << PadState.Down,PadState.LatchedBits(1));
                Assert.Equal(23000,PadState.LatchedAnalogAxis(0,1,1));
                Assert.Equal(-22000,PadState.LatchedAnalogAxis(1,0,0));
                Assert.Equal(0,PadState.LatchedAnalogAxis(0,0,0));
            }
            PadState.ClearEvdevPort(1);
            PadState.SetEvdevConnected(1,false);
            PadState.ConfigurePhysicalPair(false);
            PadState.LatchForCore();
            Assert.Equal(0,PadState.LatchedAnalogAxis(1,0,0));
            Assert.Equal(0,PadState.LatchedBits(1));
        }
        finally { PadState.Clear(); }
    }
}
