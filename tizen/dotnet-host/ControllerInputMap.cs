using System;

namespace PcsxTizenTv;

/// <summary>Translates Linux input key/axis codes to the libretro PS1 joypad layout.</summary>
internal static class ControllerInputMap
{
    internal enum Axis
    {
        None,
        LeftX,
        LeftY,
        RightX,
        RightY,
        DpadX,
        DpadY,
        LeftTrigger,
        RightTrigger,
    }

    // Linux input-event codes from include/uapi/linux/input-event-codes.h.
    internal const int BtnSouth = 0x130;
    internal const int BtnEast = 0x131;
    internal const int BtnNorth = 0x133;
    internal const int BtnWest = 0x134;
    internal const int BtnTl = 0x136;
    internal const int BtnTr = 0x137;
    internal const int BtnTl2 = 0x138;
    internal const int BtnTr2 = 0x139;
    internal const int BtnSelect = 0x13a;
    internal const int BtnStart = 0x13b;
    internal const int BtnMode = 0x13c;
    internal const int BtnThumbL = 0x13d;
    internal const int BtnThumbR = 0x13e;
    internal const int BtnDpadUp = 0x220;
    internal const int BtnDpadDown = 0x221;
    internal const int BtnDpadLeft = 0x222;
    internal const int BtnDpadRight = 0x223;

    internal static int FromLinuxButtonCode(int code) => code switch
    {
        BtnSouth => PadState.B,       // PlayStation Cross
        BtnEast => PadState.A,        // PlayStation Circle
        BtnWest => PadState.Y,        // Left face = PlayStation Square.
        BtnNorth => PadState.X,       // Upper face = PlayStation Triangle.
        BtnTl => PadState.L,
        BtnTr => PadState.R,
        BtnTl2 => PadState.L2,
        BtnTr2 => PadState.R2,
        BtnSelect => PadState.Select,
        BtnStart => PadState.Start,
        BtnMode => PadState.Guide,
        BtnThumbL => PadState.L3,
        BtnThumbR => PadState.R3,
        BtnDpadUp => PadState.Up,
        BtnDpadDown => PadState.Down,
        BtnDpadLeft => PadState.Left,
        BtnDpadRight => PadState.Right,
        _ => -1,
    };

    /// <summary>
    /// Maps Tizen/MonoGame XInput-style button properties to the PS1 libretro
    /// layout. The Gamepad API's snapshot is complete, so keep these semantic
    /// properties separate from the raw Linux driver codes above.
    /// </summary>
    internal static int FromGamePadButtons(
        bool a, bool b, bool x, bool y, bool back, bool start)
    {
        var mask = 0;
        if (a) mask |= 1 << PadState.B;       // South = PlayStation Cross
        if (b) mask |= 1 << PadState.A;       // East = PlayStation Circle
        if (x) mask |= 1 << PadState.Y;       // West = PlayStation Square
        if (y) mask |= 1 << PadState.X;       // North = PlayStation Triangle
        if (back) mask |= 1 << PadState.Select;
        if (start) mask |= 1 << PadState.Start;
        return mask;
    }

    /// <summary>
    /// A joydev button number has no universal meaning. JSIOCGBTNMAP supplies the
    /// Linux key code for that number, so map the physical control from that table.
    /// </summary>
    internal static int FromJoystickButton(int number, ushort[]? buttonMap)
    {
        if (buttonMap == null || (uint)number >= (uint)buttonMap.Length)
            return -1;
        return FromLinuxButtonCode(buttonMap[number]);
    }

    /// <summary>
    /// Avoid treating unrelated /dev/input/js* nodes as gamepads. Such a node would
    /// consume player 1 before the real controller and could also suppress event* fallback.
    /// </summary>
    internal static bool IsUsableJoydevMap(ushort[]? buttonMap, byte[]? axisMap)
    {
        if (buttonMap != null)
        {
            foreach (var code in buttonMap)
                if (FromLinuxButtonCode(code) >= 0)
                    return true;
        }

        if (axisMap == null)
            return false;

        var leftX = false;
        var leftY = false;
        var dpadX = false;
        var dpadY = false;
        foreach (var code in axisMap)
        {
            switch (FromLinuxAbsoluteAxis(code))
            {
                case Axis.LeftX: leftX = true; break;
                case Axis.LeftY: leftY = true; break;
                case Axis.DpadX: dpadX = true; break;
                case Axis.DpadY: dpadY = true; break;
            }
        }

        return (leftX && leftY) || (dpadX && dpadY);
    }

    /// <summary>Resolve a joydev axis number through JSIOCGAXMAP.</summary>
    internal static Axis FromJoystickAxis(int number, byte[]? axisMap)
    {
        if (axisMap == null || (uint)number >= (uint)axisMap.Length)
            return Axis.None;
        return FromLinuxAbsoluteAxis(axisMap[number]);
    }

    internal static Axis FromLinuxAbsoluteAxis(int code) => code switch
    {
        0 => Axis.LeftX,       // ABS_X
        1 => Axis.LeftY,       // ABS_Y
        2 => Axis.LeftTrigger, // ABS_Z
        3 => Axis.RightX,      // ABS_RX
        4 => Axis.RightY,      // ABS_RY
        5 => Axis.RightTrigger,// ABS_RZ
        9 => Axis.RightTrigger,// ABS_GAS
        10 => Axis.LeftTrigger,// ABS_BRAKE
        >= 16 and <= 23 when (code & 1) == 0 => Axis.DpadX, // ABS_HAT0X..ABS_HAT3X
        >= 16 and <= 23 => Axis.DpadY,                       // ABS_HAT0Y..ABS_HAT3Y
        _ => Axis.None,
    };

    internal static short NormalizeCenteredAxis(int value, int min, int max, int flat = 0)
    {
        if (max <= min)
            return 0;

        var center = min + (max - min) / 2.0;
        if (Math.Abs(value - center) <= Math.Max(0, flat))
            return 0;
        var halfRange = value < center ? center - min : max - center;
        if (halfRange <= 0)
            return 0;

        var scaled = (int)Math.Round((value - center) * 32767.0 / halfRange);
        scaled = Math.Clamp(scaled, -32767, 32767);
        return Math.Abs(scaled) < 1800 ? (short)0 : (short)scaled;
    }

    /// <summary>Small hat values are sometimes exposed as -1/0/+1 instead of joydev's full range.</summary>
    internal static short NormalizeJoystickHat(int value) => value switch
    {
        < 0 => -32767,
        > 0 => 32767,
        _ => 0,
    };

    internal static int StickDirectionMask(float x, float y, float threshold = 0.38f)
    {
        var mask = 0;
        // Samsung/MonoGame stick Y is positive up; the libretro direction IDs are named by direction.
        if (y > threshold) mask |= 1 << PadState.Up;
        else if (y < -threshold) mask |= 1 << PadState.Down;
        if (x < -threshold) mask |= 1 << PadState.Left;
        else if (x > threshold) mask |= 1 << PadState.Right;
        return mask;
    }
}

internal enum PadMenuAction
{
    None,
    Confirm,
    Back,
}

/// <summary>Uses the same south-button confirm convention in the library and pause menu.</summary>
internal static class PadMenuButtons
{
    internal static PadMenuAction FromEdge(int edge)
    {
        if ((edge & (1 << PadState.A)) != 0)
            return PadMenuAction.Back;
        if ((edge & ((1 << PadState.B) | (1 << PadState.Start))) != 0)
            return PadMenuAction.Confirm;
        return PadMenuAction.None;
    }
}
