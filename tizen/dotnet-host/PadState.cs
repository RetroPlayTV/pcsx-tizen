using System;
using System.Collections.Generic;

namespace PcsxTizenTv;

/// <summary>Libretro joypad bits for ports 0–1. Gamepad API, evdev e remote não se pisam.</summary>
internal static class PadState
{
    public const int B = 0;
    public const int Y = 1;
    public const int Select = 2;
    public const int Start = 3;
    public const int Up = 4;
    public const int Down = 5;
    public const int Left = 6;
    public const int Right = 7;
    public const int A = 8;
    public const int X = 9;
    public const int L = 10;
    public const int R = 11;
    public const int L2 = 12;
    public const int R2 = 13;
    public const int L3 = 14;
    public const int R3 = 15;
    // Host-only Guide/Menu button. Libretro joypad IDs stop at R3 (15).
    public const int Guide = 16;

    private const int DirMask = (1 << Up) | (1 << Down) | (1 << Left) | (1 << Right);
    private const int FaceMask = (1 << B) | (1 << Y) | (1 << A) | (1 << X);

    // Keep a short Samsung action until the first core poll, even on a slow frame.
    private const int ActionMask = FaceMask | (1 << L) | (1 << R) | (1 << L2) | (1 << R2) | (1 << L3) | (1 << R3);
    private static readonly int[] _pendingActions = new int[2];
    private static readonly int[] _cancelledDirections = new int[2];
    private static readonly int[] _gamepad = { 0, 0 };
    private static readonly int[] _evdev = { 0, 0 };
    private static readonly int[] _evdevAxisDirections = { 0, 0 };
    private static readonly int[] _evdevStickDirections = { 0, 0 };
    private static readonly int[] _evdevPendingPresses = { 0, 0 };
    // Linux face buttons already confirmed as real (not a Samsung direction alias).
    // They stay latched until Linux itself releases them: the Samsung API only pulses face buttons.
    // Once a physical release is observed, ignore the synthetic Samsung
    // hold for that same press. A new raw press clears the suppression.
    private static readonly int[] _rawFace = new int[2];
    private static readonly int[] _releasedFace = new int[2];
    private static readonly int[] _evdevAcceptedFace = { 0, 0 };
    // Linux BTN_NORTH/BTN_WEST (307/308) are not consistent between drivers: xpad reports the
    // left face button (Samsung X = Square) as 307, which the code table calls North (Triangle).
    // Learned per port from Samsung, which is the canonical face mapping on the TV.
    private const int NorthWestMask = (1 << X) | (1 << Y);
    private static readonly bool[] _linuxNorthWestSwapped = { false, false };
    private enum Source { None, Samsung, Linux, Mixed }
    private static readonly int[] _keyboard = { 0, 0 };
    private static readonly bool[] _gamepadConnected = { false, false };
    private static readonly bool[] _evdevConnected = { false, false };
    private static readonly long[] _gamepadPacket = { 0, 0 };
    private static readonly short[] _analogLxGp = { 0, 0 };
    private static readonly short[] _analogLyGp = { 0, 0 };
    private static readonly short[] _analogRxGp = { 0, 0 };
    private static readonly short[] _analogRyGp = { 0, 0 };
    private static readonly short[] _analogLxEv = { 0, 0 };
    private static readonly short[] _analogLyEv = { 0, 0 };
    private static readonly short[] _analogRxEv = { 0, 0 };
    private static readonly short[] _analogRyEv = { 0, 0 };
    private static readonly int[] _hatOnly = new int[2];
    private static readonly bool[,] _evdevStickSeen = new bool[2, 2];
    private static readonly short[,] _latchedAnalog = new short[2, 4];
    private static volatile int _latched0;
    private static volatile int _latched1;
    private static readonly int[] _traceMask = { -1, -1 };
    private static readonly int[] _traceStick = new int[2];
    private static readonly object Gate = new();
    private static string? _linuxDirectionDevice;
    private static int _linuxDirections;

    // Samsung slot numbers and Linux device numbers are independent.
    // With two mapped physical pads joydev alone owns both gameplay ports.
    private static bool _physicalPair;
    private static readonly bool[] PhysicalSwap = new bool[2];

    internal static void ConfigurePhysicalPair(bool active, bool swap0 = false, bool swap1 = false)
    {
        lock (Gate)
        {
            if (_physicalPair != active)
            {
                Array.Clear(_pendingActions, 0, 2);
                Array.Clear(_cancelledDirections, 0, 2);
                Array.Clear(_releasedFace, 0, 2);
                Array.Clear(_evdevAcceptedFace, 0, 2);
                Array.Clear(_linuxNorthWestSwapped, 0, 2);
                if (PadInputTrace.Enabled) PadInputTrace.Write("pad_mode", active ? "joydev_pair" : "auto");
            }
            _physicalPair = active;
            PhysicalSwap[0] = swap0;
            PhysicalSwap[1] = swap1;
        }
    }

    internal static bool HasLinuxDirections
    {
        get { lock (Gate) return _physicalPair || _linuxDirectionDevice != null; }
    }

    internal static void SetLinuxDirections(string? device, int bits)
    {
        lock (Gate)
        {
            bits &= DirMask;
            if (_linuxDirectionDevice == device && _linuxDirections == bits) return;
            _linuxDirectionDevice = device;
            _linuxDirections = bits;
            if (PadInputTrace.Enabled)
                PadInputTrace.Write("linux_direction", $"device={device ?? "none"} mask={bits:x5}");
        }
    }
    private static int _heldKeyboardMask;
    private static readonly Dictionary<string, int> _heldKeyboardKeys = new(StringComparer.Ordinal);
    private static readonly int[] _keyboardKeyCounts = new int[16];
    internal static string LastKey { get; private set; } = "";

    internal static int Bits => BitsForPort(0);
    internal static int BitsPort1 => BitsForPort(1);

    /// <summary>Combines both controller ports for shared host UI navigation.</summary>
    internal static int UiBits
    {
        get
        {
            lock (Gate)
                return MergePortBits(0) | MergePortBits(1);
        }
    }

    /// <summary>UI directions from keyboard/Linux only; Samsung pulses use their own edge queue.</summary>
    internal static int UiDirectionBitsWithoutGamePad
    {
        get
        {
            lock (Gate)
                return _physicalPair ? (EvdevBits(0) | EvdevBits(1)) & DirMask :
                    (_keyboard[0] | _keyboard[1] | (_linuxDirectionDevice != null
                    ? _linuxDirections : EvdevBits(0) | EvdevBits(1))) & DirMask;
        }
    }

    internal static int BitsForPort(int port)
    {
        if (port is < 0 or > 1)
            return 0;
        lock (Gate)
            return MergePortBits(port);
    }

    private static int MergePortBits(int port)
    {
        var bits = MergeControllerPortBits(port);
        if (_physicalPair) return bits;
        if (port == 0 && !HasController(0) && HasController(1))
            bits |= MergeControllerPortBits(1);
        else if (port == 1 && !HasController(0) && HasController(1))
            bits = 0;
        return bits;
    }

    private static int EvdevBits(int port) =>
        _evdev[port] | _evdevAxisDirections[port] | _evdevStickDirections[port];

    private static Source SelectSource(int port)
    {
        if (_physicalPair) return Source.Linux;
        var samsung = _gamepadConnected[port] || _gamepad[port] != 0;
        var linux = _evdevConnected[port] || EvdevBits(port) != 0 || _evdevPendingPresses[port] != 0;
        if (samsung && linux) return Source.Mixed;
        if (samsung) return Source.Samsung;
        if (linux) return Source.Linux;
        return Source.None;
    }

    private static int MergeControllerPortBits(int port, bool includePendingPresses = false)
    {
        var source = SelectSource(port);
        var evdev = EvdevBits(port);
        if (includePendingPresses)
            evdev |= _evdevPendingPresses[port];
        if (_physicalPair) return PhysicalSwap[port] ? SwapNorthWest(evdev) : evdev;
        evdev = LinuxFaceView(port, evdev);
        var controller = source switch
        {
            Source.Samsung => _gamepad[port],
            Source.Linux => evdev,
            Source.Mixed => MergeMixedControllerBits(port, evdev),
            _ => 0,
        };
        if (includePendingPresses)
            controller |= _pendingActions[port] & ~_releasedFace[port];
        if (port == 0 && _linuxDirectionDevice != null)
        {
            // The validated HAT owns directions even when neutral. Linux buttons
            // keep their held state; face aliases are filtered by the Mixed merge.
            controller = (controller & ~DirMask) | _linuxDirections;
        }
        else if (port == 1 && _linuxDirectionDevice != null && _gamepadConnected[0] && !_gamepadConnected[1])
        {
            // The Linux interface may be enumerated as P2 for the same pad.
            // It must not also drive host UI or the pause chord as another pad.
            controller = _gamepadConnected[1] ? _gamepad[1] : 0;
        }
        return controller | _keyboard[port];
    }

    private static int MergeMixedControllerBits(int port, int linux)
    {
        var samsung = _gamepad[port] & ~_releasedFace[port];

        // Samsung is the canonical mapping for face buttons. The Linux interface
        // still supplies held directions and command/shoulder buttons, so an
        // incomplete first sample cannot lock out movement or Start + Select.
        // A fresh Linux face press can bridge a neutral gap between Samsung polls.
        // A direction reported by Samsung often creates a false Linux face alias;
        // after that event is consumed, held stale aliases remain filtered.
        if (_gamepadConnected[port])
            linux = (linux & ~FaceMask) | (linux & _evdevAcceptedFace[port]);
        return samsung | linux;
    }

    private static bool HasController(int port) =>
        _gamepadConnected[port] || _evdevConnected[port] || (port == 0 && _linuxDirectionDevice != null);

    // A Linux face press is real unless Samsung reports a direction without that face button
    // (the duplicate-interface alias). Once accepted it is held until Linux reports the release.
    private static void UpdateAcceptedLinuxFace(int port)
    {
        LearnLinuxNorthWest(port);
        var linuxHeld = LinuxFaceView(port, EvdevBits(port)) & FaceMask;
        var samsung = _gamepad[port] & ~_releasedFace[port];
        var accepted = _evdevAcceptedFace[port] & linuxHeld;
        // A press+release between two latches is still pending: give it one frame.
        if ((samsung & (FaceMask | DirMask)) == 0)
            accepted |= LinuxFaceView(port, _evdevPendingPresses[port]) & FaceMask;
        accepted |= linuxHeld & samsung;
        _evdevAcceptedFace[port] = accepted;
    }

    private static int SwapNorthWest(int bits)
    {
        var x = (bits >> X) & 1;
        var y = (bits >> Y) & 1;
        return (bits & ~NorthWestMask) | (x << Y) | (y << X);
    }

    private static int LinuxFaceView(int port, int bits) =>
        _linuxNorthWestSwapped[port] ? SwapNorthWest(bits) : bits;

    // One Linux upper/left face press seen together with one Samsung upper/left face press
    // tells whether this pad's driver swaps 307/308. Ambiguous samples are ignored.
    private static void LearnLinuxNorthWest(int port)
    {
        var raw = (EvdevBits(port) | _evdevPendingPresses[port]) & NorthWestMask;
        var samsung = _gamepad[port] & NorthWestMask;
        if (raw == 0 || samsung == 0 || raw == NorthWestMask || samsung == NorthWestMask)
            return;
        var swapped = raw != samsung;
        if (swapped == _linuxNorthWestSwapped[port])
            return;
        _linuxNorthWestSwapped[port] = swapped;
        if (PadInputTrace.Enabled)
            PadInputTrace.Write("linux_face_swap", $"p={port + 1} swapped={(swapped ? 1 : 0)}");
    }

    /// <summary>Snapshot para o retro_input_poll (mesma frame que o core lê).</summary>
    internal static void LatchForCore(bool analogOne = false, bool analogTwo = false)
    {
        lock (Gate)
        {
            if (!_physicalPair)
            {
                UpdateAcceptedLinuxFace(0);
                UpdateAcceptedLinuxFace(1);
            }
            var port0 = MergeControllerPortBits(0, includePendingPresses: true);
            var port1 = MergeControllerPortBits(1, includePendingPresses: true);
            var redirect = !_physicalPair && !HasController(0) && HasController(1);
            if (redirect) port0 |= port1;
            var analogPort = redirect ? 1 : 0;
            // In pad analog mode send only the physical hat, not synthesized
            // left-stick directions. Keep digital stick navigation in menus.
            if (analogOne) port0 = PhysicalDirections(analogPort, port0);
            else if (!_physicalPair && analogPort == 0 && _linuxDirectionDevice != null && (port0 & DirMask) == 0)
            {
                // The validated Linux hat owns the D-pad. A neutral hat should
                // not suppress the independent left stick in digital games.
                port0 |= ControllerInputMap.StickDirectionMask(CurrentAnalogAxis(0,0,0) / 32768f,
                    -CurrentAnalogAxis(0,0,1) / 32768f);
            }
            if (analogTwo) port1 = PhysicalDirections(1, port1);
            var filtered = PauseMenuChord.FilterPortsForCore(port0, port1);
            _latched0 = filtered.Port0;
            var second = _physicalPair || HasController(0) && HasController(1) &&
                !(_linuxDirectionDevice != null && _gamepadConnected[0] && !_gamepadConnected[1]);
            _latched1 = second ? filtered.Port1 : 0;
            for (uint stick = 0; stick < 2; stick++)
            for (uint axis = 0; axis < 2; axis++)
                _latchedAnalog[0, stick * 2 + axis] = CurrentAnalogAxis(analogPort, stick, axis);
            for (var axis = 0; axis < 4; axis++)
                _latchedAnalog[1, axis] = second
                    ? CurrentAnalogAxis(1, (uint)axis / 2, (uint)axis % 2) : (short)0;
            if (PadInputTrace.Enabled)
            {
                TraceCorePort(0, analogPort, _latched0);
                TraceCorePort(1, 1, _latched1);
            }
            PadInputTelemetry.RecordLibretroInput(
                _latched0, SelectSource(0).ToString(), _gamepad[0], EvdevBits(0) | _evdevPendingPresses[0], _keyboard[0]);
            _pendingActions[0] = _pendingActions[1] = 0;
            _evdevPendingPresses[0] = _evdevPendingPresses[1] = 0;
        }
    }

    private static void TraceCorePort(int port, int input, int mask)
    {
        var x = _latchedAnalog[port, 0];
        var y = _latchedAnalog[port, 1];
        // Trace threshold crossings, not every noisy analog sample.
        var stick = (x < -11000 ? 1 : x > 11000 ? 2 : 0) |
                    (y < -11000 ? 4 : y > 11000 ? 8 : 0);
        if (_traceMask[port] == mask && _traceStick[port] == stick) return;
        _traceMask[port] = mask;
        _traceStick[port] = stick;
        PadInputTrace.Write("core_port", $"p={port + 1} mask={mask:x5} x={x} y={y} source={SelectSource(input)} pair={(_physicalPair ? 1 : 0)}");
    }

    private static int PhysicalDirections(int port, int mask)
    {
        if (_physicalPair)
            return (mask & ~DirMask) | ((_evdevAxisDirections[port] | _evdev[port]) & DirMask);
        var raw = _hatOnly[port] | _evdevAxisDirections[port] | _evdev[port] | _keyboard[port];
        if (port == 0 && _linuxDirectionDevice != null) raw = _linuxDirections | _keyboard[0];
        return (mask & ~DirMask) | (raw & DirMask);
    }

    internal static int LatchedBits(int port) =>
        port == 0 ? _latched0 : port == 1 ? _latched1 : 0;

    internal static void Clear()
    {
        lock (Gate)
        {
            _linuxDirectionDevice = null;
            _physicalPair = false;
            _traceMask[0] = _traceMask[1] = -1;
            _linuxDirections = 0;
            _rawFace[0] = _rawFace[1] = _releasedFace[0] = _releasedFace[1] = 0;
            _gamepad[0] = _gamepad[1] = 0;
            _cancelledDirections[0] = _cancelledDirections[1] = 0;
            _hatOnly[0] = _hatOnly[1] = 0;
            _evdev[0] = _evdev[1] = 0;
            _evdevAxisDirections[0] = _evdevAxisDirections[1] = 0;
            _evdevStickDirections[0] = _evdevStickDirections[1] = 0;
            _pendingActions[0] = _pendingActions[1] = 0;
            _evdevPendingPresses[0] = _evdevPendingPresses[1] = 0;
            _evdevAcceptedFace[0] = _evdevAcceptedFace[1] = 0;
            _linuxNorthWestSwapped[0] = _linuxNorthWestSwapped[1] = false;
            _gamepadConnected[0] = _gamepadConnected[1] = false;
            _evdevConnected[0] = _evdevConnected[1] = false;
            Array.Clear(_evdevStickSeen, 0, _evdevStickSeen.Length);
            _latched0 = _latched1 = 0;
            Array.Clear(_latchedAnalog, 0, _latchedAnalog.Length);
            _keyboard[0] = _keyboard[1] = 0;
            _analogLxGp[0] = _analogLxGp[1] = 0;
            _analogLyGp[0] = _analogLyGp[1] = 0;
            _analogRxGp[0] = _analogRxGp[1] = 0;
            _analogRyGp[0] = _analogRyGp[1] = 0;
            _analogLxEv[0] = _analogLxEv[1] = 0;
            _analogLyEv[0] = _analogLyEv[1] = 0;
            _analogRxEv[0] = _analogRxEv[1] = 0;
            _analogRyEv[0] = _analogRyEv[1] = 0;
            _gamepadPacket[0] = _gamepadPacket[1] = 0;
            _heldKeyboardMask = 0;
            _heldKeyboardKeys.Clear();
            Array.Clear(_keyboardKeyCounts, 0, _keyboardKeyCounts.Length);
        }
    }

    // Menu/lifecycle transitions must not erase held event-driven Linux buttons.
    // Unlike a polled API, joydev will not send the same press again until release.
    internal static void ClearTransientInput()
    {
        lock (Gate)
        {
            _keyboard[0] = _keyboard[1] = 0;
            _heldKeyboardMask = 0;
            _heldKeyboardKeys.Clear();
            Array.Clear(_keyboardKeyCounts, 0, _keyboardKeyCounts.Length);
            _pendingActions[0] = _pendingActions[1] = 0;
            // Drop completed menu taps but preserve a Linux press still held.
            for (int port = 0; port < 2; port++)
                _evdevPendingPresses[port] &= EvdevBits(port);
            _latched0 = _latched1 = 0;
            Array.Clear(_latchedAnalog, 0, _latchedAnalog.Length);
        }
    }

    internal static void ClearEvdevDirections(int port)
    {
        if (port is < 0 or > 1)
            return;
        lock (Gate)
        {
            _evdev[port] &= ~DirMask;
            _evdevAxisDirections[port] = 0;
            _evdevStickDirections[port] = 0;
            _evdevPendingPresses[port] &= ~DirMask;
        }
    }

    internal static void SetGamePadConnected(int port, bool connected)
    {
        if (port is < 0 or > 1)
            return;
        lock (Gate)
        {
            _gamepadConnected[port] = connected;
        }
    }

    internal static void ClearGamePadPort(int port)
    {
        if (port is < 0 or > 1)
            return;
        lock (Gate)
        {
            _rawFace[port] = _releasedFace[port] = 0;
            _pendingActions[port] = 0;
            _cancelledDirections[port] = 0;
            _gamepad[port] = _hatOnly[port] = 0;
            _gamepadConnected[port] = false;
            _gamepadPacket[port] = 0;
            _analogLxGp[port] = _analogLyGp[port] = 0;
            _analogRxGp[port] = _analogRyGp[port] = 0;
        }
    }

    internal static bool GamePadHasActiveInput(int port)
    {
        if (port is < 0 or > 1)
            return false;
        lock (Gate)
            return _gamepad[port] != 0
                   || Math.Abs((int)_analogLxGp[port]) >= 1800
                   || Math.Abs((int)_analogLyGp[port]) >= 1800
                   || Math.Abs((int)_analogRxGp[port]) >= 1800
                   || Math.Abs((int)_analogRyGp[port]) >= 1800;
    }

    internal static bool GamePadPortsShareActiveInput()
    {
        lock (Gate)
        {
            if (!_gamepadConnected[0] || !_gamepadConnected[1]
                || _gamepad[0] != _gamepad[1]
                || _analogLxGp[0] != _analogLxGp[1]
                || _analogLyGp[0] != _analogLyGp[1]
                || _analogRxGp[0] != _analogRxGp[1]
                || _analogRyGp[0] != _analogRyGp[1])
                return false;

            return _gamepad[0] != 0
                   || Math.Abs((int)_analogLxGp[0]) >= 1800
                   || Math.Abs((int)_analogLyGp[0]) >= 1800
                   || Math.Abs((int)_analogRxGp[0]) >= 1800
                   || Math.Abs((int)_analogRyGp[0]) >= 1800;
        }
    }

    internal static void SetGamePadPacketNumber(int port, long packetNumber)
    {
        if (port is < 0 or > 1)
            return;
        lock (Gate)
            _gamepadPacket[port] = packetNumber;
    }

    internal static string InputDebugLine
    {
        get
        {
            lock (Gate)
            {
                var p0 = MergeControllerPortBits(0);
                var p1 = MergeControllerPortBits(1);
                var e0 = EvdevBits(0);
                var e1 = EvdevBits(1);
                var key = LastKey.Replace(' ', '_');
                if (key.Length > 18)
                    key = key[..18];
                return $"p1:{p0 & 0xffff:x3}/g{_gamepad[0] & 0xffff:x3}e{e0 & 0xffff:x3}k{_keyboard[0] & 0xffff:x3} "
                     + $"p2:{p1 & 0xffff:x3}/g{_gamepad[1] & 0xffff:x3}e{e1 & 0xffff:x3}k{_keyboard[1] & 0xffff:x3} key:{key}";
            }
        }
    }

    internal static string InputCompactLine
    {
        get
        {
            lock (Gate)
            {
                var p0 = MergeControllerPortBits(0);
                var p1 = MergeControllerPortBits(1);
                var e0 = EvdevBits(0);
                var e1 = EvdevBits(1);
                return $"src:{SelectSource(0)} P1:{p0 & 0x3ff:x3}/g{_gamepad[0] & 0x3ff:x3}e{e0 & 0x3ff:x3} "
                     + $"P2:{p1 & 0x3ff:x3}/g{_gamepad[1] & 0x3ff:x3}e{e1 & 0x3ff:x3}";
            }
        }
    }

    internal static void SetEvdevConnected(int port, bool connected)
    {
        if (port is < 0 or > 1)
            return;
        lock (Gate)
        {
            _evdevConnected[port] = connected;
        }
    }

    internal static void ClearEvdevPort(int port)
    {
        if (port is < 0 or > 1)
            return;
        lock (Gate)
        {
            var before = EvdevBits(port);
            _evdev[port] = 0;
            _evdevAxisDirections[port] = 0;
            _evdevStickDirections[port] = 0;
            _evdevPendingPresses[port] = 0;
            _rawFace[port] = _releasedFace[port] = 0;
            _evdevAcceptedFace[port] = 0;
            _linuxNorthWestSwapped[port] = false;
            _analogLxEv[port] = _analogLyEv[port] = 0;
            _analogRxEv[port] = _analogRyEv[port] = 0;
            _evdevStickSeen[port, 0] = _evdevStickSeen[port, 1] = false;
            var after = EvdevBits(port);
            if (PadInputTrace.Enabled && before != after)
                PadInputTrace.Write("linux", $"p={port + 1} mask={after:x5}");
        }
    }

    internal static void SetAnalogLeft(int port, short x, short y)
    {
        if (port is < 0 or > 1)
            return;
        lock (Gate)
        {
            _analogLxGp[port] = x;
            _analogLyGp[port] = y;
        }
    }

    internal static void SetAnalogRight(int port, short x, short y)
    {
        if (port is < 0 or > 1)
            return;
        lock (Gate)
        {
            _analogRxGp[port] = x;
            _analogRyGp[port] = y;
        }
    }

    internal static void EvdevSetStickAxis(int port, bool leftStick, bool xAxis, short value)
    {
        if (port is < 0 or > 1)
            return;
        lock (Gate)
        {
            _evdevStickSeen[port, leftStick ? 0 : 1] = true;
            if (leftStick)
            {
                if (xAxis) _analogLxEv[port] = value;
                else _analogLyEv[port] = value;
            }
            else
            {
                if (xAxis) _analogRxEv[port] = value;
                else _analogRyEv[port] = value;
            }
        }
    }

    internal static void SetAxisDirection(int port, int id, bool down) =>
        SetDirection(_evdevAxisDirections, port, id, down);

    internal static void SetStickDirection(int port, int id, bool down) =>
        SetDirection(_evdevStickDirections, port, id, down);

    // Libretro pairs Up/Down and Left/Right in adjacent even/odd IDs.
    private static int OppositeBit(int id) => 1 << (id ^ 1);

    private static void QueuePress(int port, int id)
    {
        if (id >= Up && id <= Right)
        {
            var opposite = OppositeBit(id);
            _evdevPendingPresses[port] &= ~opposite;
            // In mixed mode a Linux reversal can arrive before the next Samsung poll.
            // Do not let the old repeat timer resurrect it after the stick centers.
            if (!_physicalPair && (_gamepad[port] & opposite) != 0)
            {
                _cancelledDirections[port] |= opposite;
                _gamepad[port] &= ~opposite;
            }
        }
        _evdevPendingPresses[port] |= 1 << id;
    }

    private static void SetDirection(int[] directions, int port, int id, bool down)
    {
        if (port is < 0 or > 1 || id < Up || id > Right) return;
        var bit = 1 << id;
        lock (Gate)
        {
            var before = EvdevBits(port);
            if (down)
            {
                if ((directions[port] & bit) == 0)
                    QueuePress(port, id);
                directions[port] = (directions[port] & ~OppositeBit(id)) | bit;
            }
            else directions[port] &= ~bit;
            var after = EvdevBits(port);
            if (PadInputTrace.Enabled && before != after)
                PadInputTrace.Write("linux", $"p={port + 1} mask={after:x5}");
        }
    }

    internal static short AnalogAxis(int port, uint stickIndex, uint axisId)
    {
        if (port is < 0 or > 1) return 0;
        lock (Gate)
        {
            if (port == 1 && (!HasController(0) || !HasController(1))) return 0;
            if (!HasController(0) && HasController(1)) port = 1;
            return CurrentAnalogAxis(port, stickIndex, axisId);
        }
    }

    internal static short LatchedAnalogAxis(int port, uint stickIndex, uint axisId)
    {
        if (port is < 0 or > 1 || stickIndex > 1 || axisId > 1)
            return 0;
        lock (Gate)
            return _latchedAnalog[port, stickIndex * 2 + axisId];
    }

    private static short CurrentAnalogAxis(int port, uint stickIndex, uint axisId)
    {
        if (port is < 0 or > 1 || stickIndex > 1 || axisId > 1)
            return 0;

        // Once Linux reports a stick, keep both axes on that source even at
        // center. Samsung can otherwise inject a stale perpendicular direction.
        if (_evdevStickSeen[port, stickIndex])
        {
            var x = stickIndex == 0 ? _analogLxEv[port] : _analogRxEv[port];
            var y = stickIndex == 0 ? _analogLyEv[port] : _analogRyEv[port];
            var value = axisId == 0 ? x : y;
            return Math.Abs((int)value) >= 4500 ? value : (short)0;
        }
        if (_physicalPair) return 0;
        return (stickIndex, axisId) switch
        {
            (0, 0) => _analogLxGp[port],
            (0, 1) => _analogLyGp[port],
            (1, 0) => _analogRxGp[port],
            (1, 1) => _analogRyGp[port],
            _ => (short)0,
        };
    }

    internal static void PublishGamePad(int port, int mask, long packet, short lx, short ly, short rx, short ry, int hat = 0, int raw = -1)
    {
        if (port is < 0 or > 1) return;
        lock (Gate)
        {
            _gamepadConnected[port] = true;
            if (raw == -1) raw = mask;
            _cancelledDirections[port] &= mask & ~raw;
            mask &= ~_cancelledDirections[port];
            var face = raw & FaceMask;
            _releasedFace[port] &= mask & ~(face & ~_rawFace[port]);
            if (!_physicalPair)
                _pendingActions[port] |= raw & ActionMask & ~_gamepad[port];
            _rawFace[port] = face;
            _gamepad[port] = mask;
            _hatOnly[port] = hat & DirMask;
            _gamepadPacket[port] = packet;
            _analogLxGp[port] = lx;
            _analogLyGp[port] = ly;
            _analogRxGp[port] = rx;
            _analogRyGp[port] = ry;
        }
    }

    internal static bool IsDown(int port, uint id)
    {
        if (port is < 0 or > 1 || id >= 16)
            return false;
        lock (Gate)
            return (MergePortBits(port) & (1 << (int)id)) != 0;
    }

    internal static void ApplyMask(int port, int mask)
    {
        if (port is < 0 or > 1)
            return;
        lock (Gate)
            _gamepad[port] = mask;
    }

    internal static void Note(string text) => LastKey = text;

    internal static void SetButton(int port, int id, bool down)
    {
        if (port is < 0 or > 1 || id < 0 || id > Guide)
            return;
        var bit = 1 << id;
        lock (Gate)
        {
            var before = EvdevBits(port);
            if (down)
            {
                if ((_evdev[port] & bit) == 0)
                    QueuePress(port, id);
                _evdev[port] |= bit;
            }
            else
            {
                if ((_evdev[port] & bit & FaceMask) != 0 && !_physicalPair)
                    _releasedFace[port] |= LinuxFaceView(port, bit) & _gamepad[port] & _evdevAcceptedFace[port];
                _evdev[port] &= ~bit;
            }
            var after = EvdevBits(port);
            if (PadInputTrace.Enabled && before != after)
                PadInputTrace.Write("linux", $"p={port + 1} mask={after:x5}");
        }
    }

    internal static void SetButton(int id, bool down) => SetButton(0, id, down);

    internal static void ApplyKey(string? name, int keyCode, bool down)
    {
        var label = string.IsNullOrEmpty(name) ? "" : name;
        LastKey = keyCode == 0 ? label : $"{label}#{keyCode}";
        var id = Map(label);
        if (id < 0)
            id = MapCode(keyCode);
        if (id < 0)
            return;
        var identity = keyCode == 0 ? "name:" + label : "code:" + keyCode;
        lock (Gate)
        {
            if (down)
            {
                if (_heldKeyboardKeys.TryAdd(identity, id))
                    _keyboardKeyCounts[id]++;
            }
            else if (_heldKeyboardKeys.Remove(identity, out var heldId))
            {
                _keyboardKeyCounts[heldId] = Math.Max(0, _keyboardKeyCounts[heldId] - 1);
            }

            var bit = 1 << id;
            if (_keyboardKeyCounts[id] > 0)
                _keyboard[0] |= bit;
            else
                _keyboard[0] &= ~bit;
            _heldKeyboardMask = _keyboard[0];
        }
    }

    /// <summary>Comando TV não repete KeyDown ao segurar — reforça as teclas a cada tick UI.</summary>
    internal static void SustainHeldButtons()
    {
        lock (Gate)
            _keyboard[0] = _heldKeyboardMask;
    }

    internal static void ApplyKey(string? name, bool down) => ApplyKey(name, 0, down);

    private static int MapCode(int code) => code switch
    {
        37 or 65361 or 0xff51 or 105 => Left,
        38 or 65362 or 0xff52 or 103 => Up,
        39 or 65363 or 0xff53 or 106 => Right,
        40 or 65364 or 0xff54 or 108 => Down,
        13 or 65293 or 65379 or 0xff0d or 23 or 66 => B,
        403 => A,
        404 => Y,
        405 => X,
        406 or 417 => Select,
        412 => L,
        415 or 571 => Start,
        _ => -1,
    };

    private static int Map(string name) => name switch
    {
        "Up" or "KP_Up" => Up,
        "Down" or "KP_Down" => Down,
        "Left" or "KP_Left" => Left,
        "Right" or "KP_Right" => Right,
        "Return" or "KP_Enter" or "Select" or "space" or "z" or "ButtonA" => B,
        "XF86Red" or "ColorF0Red" or "ButtonB" or "Escape" or "x" => A,
        "XF86Green" or "ColorF1Green" or "a" => Y,
        "ButtonY" => X,
        "XF86Yellow" or "ColorF2Yellow" or "s" => X,
        "ButtonX" => Y,
        "XF86Blue" or "ColorF3Blue" or "w" => Select,
        "ButtonR1" or "Next" or "XF86AudioNext" or "XF86RaiseChannel" => R,
        "Prior" or "ButtonL1" or "XF86AudioRewind" or "XF86LowerChannel" or "q" or "1" => L,
        "MediaPlay" or "MediaPause" or "MediaPlayPause" => Start,
        "XF86AudioPlay" or "XF86PlayBack" or "XF86Play" or "XF86Game" => Start,
        "XF86Info" or "Info" or "ButtonSelect" or "3" or "XF86ChannelGuide" => Select,
        _ => -1,
    };
}

internal static class PauseMenuChord
{
    private const int CommandMask = (1 << PadState.Start) | (1 << PadState.Select);

    internal static bool IsHeld(int bits) =>
        (bits & (1 << PadState.Start)) != 0
        && (bits & (1 << PadState.Select)) != 0;

    internal static bool IsHeldAcrossPorts(int port0Bits, int port1Bits) =>
        IsHeld(port0Bits | port1Bits);

    internal static bool IsEdgeAcrossPorts(int port0Bits, int port1Bits, int port0Edge, int port1Edge) =>
        IsEdge(port0Bits | port1Bits, port0Edge | port1Edge);

    internal static (int Port0, int Port1) FilterPortsForCore(int port0Bits, int port1Bits)
    {
        if (!IsHeldAcrossPorts(port0Bits, port1Bits))
            return (FilterForCore(port0Bits), FilterForCore(port1Bits));
        return (port0Bits & ~CommandMask, port1Bits & ~CommandMask);
    }

    internal static int FilterForCore(int bits) => IsHeld(bits)
        ? bits & ~CommandMask
        : bits;

    internal static bool IsEdge(int bits, int edge)
    {
        var select = (bits & (1 << PadState.Select)) != 0;
        var start = (bits & (1 << PadState.Start)) != 0;
        var selectEdge = (edge & (1 << PadState.Select)) != 0;
        var startEdge = (edge & (1 << PadState.Start)) != 0;
        return (startEdge && select) || (selectEdge && start);
    }
}

internal sealed class PauseMenuChordGate
{
    private bool _awaitRelease;

    internal void Arm() => _awaitRelease = true;

    internal void Reset() => _awaitRelease = false;

    internal bool ShouldBlockMenuInput(int port0Bits, int port1Bits)
    {
        if (!_awaitRelease)
            return false;

        var chordButtons = (1 << PadState.Start) | (1 << PadState.Select);
        if (((port0Bits | port1Bits) & chordButtons) != 0)
            return true;

        // Ignore the release tick too, so Start cannot confirm the default Resume row.
        _awaitRelease = false;
        return true;
    }
}
