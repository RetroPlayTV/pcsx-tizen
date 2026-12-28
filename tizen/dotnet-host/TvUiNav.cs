using System;

namespace PcsxTizenTv;

/// <summary>
/// Navegação UI estilo GB-EMU: direção unificada (D-pad + stick) + typematic ao segurar.
/// </summary>
internal enum UiNavDir
{
    None,
    Up,
    Down,
    Left,
    Right,
}

internal static class TvUiNav
{
    // Monotonic deadlines keep both 16 and 50 ms UI timers on the same cadence.
    internal const int FirstDelayMs = 550;
    internal const int RepeatMs = 250;
    internal static bool Tick(ref int due, ref UiNavDir last, UiNavDir dir, int now)
    {
        if (dir == UiNavDir.None)
        {
            due = 0;
            last = UiNavDir.None;
            return false;
        }
        if (dir != last)
        {
            last = dir;
            due = unchecked(now + FirstDelayMs);
            return true;
        }
        int late = unchecked(now - due);
        if (late < 0) return false;
        // Skip missed steps after a stall, never replay a burst.
        due = unchecked(now + (late >= RepeatMs ? RepeatMs : RepeatMs - late));
        return true;
    }

    /// <summary>Samsung D-pad pulses navigate once each; stable core state is not UI typematic input.</summary>
    internal static bool TickFromInput(ref int hold, ref UiNavDir last, out UiNavDir dir)
    {
        var level = PadState.UiDirectionBitsWithoutGamePad;
        if (PadState.HasLinuxDirections || level != 0)
        {
            TvGamePad.DiscardPendingUiDirection();
            dir = DirectionFromMask(level);
            return Tick(ref hold, ref last, dir, Environment.TickCount);
        }

        if (TvGamePad.TryConsumeUiDirection(out dir))
        {
            hold = 0;
            last = UiNavDir.None;
            return true;
        }

        dir = ReadStickDir();
        return Tick(ref hold, ref last, dir, Environment.TickCount);
    }

    internal static UiNavDir ReadDir() => PadState.HasLinuxDirections
        ? DirectionFromMask(PadState.UiDirectionBitsWithoutGamePad)
        : ReadDir(PadState.UiDirectionBitsWithoutGamePad);

    internal static UiNavDir ReadDir(int bits)
    {
        var direction = DirectionFromMask(bits);
        if (direction != UiNavDir.None)
            return direction;

        return ReadStickDir();
    }

    internal static UiNavDir DirectionFromMask(int bits)
    {
        if ((bits & (1 << PadState.Down)) != 0)
            return UiNavDir.Down;
        if ((bits & (1 << PadState.Up)) != 0)
            return UiNavDir.Up;
        if ((bits & (1 << PadState.Right)) != 0)
            return UiNavDir.Right;
        if ((bits & (1 << PadState.Left)) != 0)
            return UiNavDir.Left;
        return UiNavDir.None;
    }

    private static UiNavDir ReadStickDir()
    {
        var (lx, ly) = StickForUi(0);
        if (Math.Abs(lx) < 3200 && Math.Abs(ly) < 3200)
            (lx, ly) = StickForUi(1);

        ApplyRadialDeadzone(ref lx, ref ly, 3800);
        var ax = Math.Abs(lx);
        var ay = Math.Abs(ly);
        const int edge = 9000;
        if (ax < edge && ay < edge)
            return UiNavDir.None;
        if (ay >= ax)
        {
            if (ly > edge)
                return UiNavDir.Down;
            if (ly < -edge)
                return UiNavDir.Up;
        }
        else
        {
            if (lx > edge)
                return UiNavDir.Right;
            if (lx < -edge)
                return UiNavDir.Left;
        }

        return UiNavDir.None;
    }

    private static void ApplyRadialDeadzone(ref int lx, ref int ly, int dead)
    {
        var r = Math.Sqrt((double)lx * lx + (double)ly * ly);
        if (r <= dead)
        {
            lx = 0;
            ly = 0;
            return;
        }

        var scale = (r - dead) / r;
        lx = (int)Math.Round(lx * scale);
        ly = (int)Math.Round(ly * scale);
    }

    private static (int lx, int ly) StickForUi(int port)
    {
        var lx = PadState.AnalogAxis(port, 0, 0);
        var ly = PadState.AnalogAxis(port, 0, 1);
        return (lx, ly);
    }
}
