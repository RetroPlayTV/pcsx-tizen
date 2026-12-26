using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using Tizen.TV.Accessory;

namespace PcsxTizenTv;

/// <summary>Samsung GamePad API polling and stable single-player selection.</summary>
internal static class TvGamePad
{
    private const int PollIntervalMs = 8;
    // The latest TV trace showed same-direction repeats up to 305 ms apart.
    // Bridge that cadence without keeping a tap latched for 600 ms. Stick positions
    // are continuous. Only the physical D-pad needs this repeat window.
    private const int DirectionReleaseGraceMs = 320;
    private const int PauseChordReleaseGraceMs = 260;
    private const int ActionReleaseGraceMs = 24; // Three polls. PadState also captures sub-frame taps.
    private const int DirectionMask = (1 << PadState.Up) | (1 << PadState.Down)
        | (1 << PadState.Left) | (1 << PadState.Right);
    private const int DownRightDpadMask = (1 << PadState.Down) | (1 << PadState.Right);
    private const int PauseChordMask = (1 << PadState.Start) | (1 << PadState.Select);
    private static readonly object PollLifecycleGate = new();
    private static readonly object PollExecutionGate = new();
    private static readonly object UiDirectionGate = new();
    private static readonly AutoResetEvent PollWake = new(false);
    private static readonly long[] _buttonUntil = new long[PadState.Guide + 1];
    private static readonly string[] _lastComponentSignature = { "", "" };
    private static readonly long[] _secondUntil = new long[PadState.Guide + 1];
    private static bool _secondIndependent;
    private static long _secondLastSuccess;
    private static int _stableButtonMask;
    private static Thread? _pollThread;
    private static volatile bool _pollingEnabled;
    private static volatile bool _pollingShutdown;
    private static bool _loggedConnect;
    private static bool _registered;
    private static bool _pollingLogNoted;
    private static int _selectedApiPlayer;
    private static int _miss;
    private static long _lastSuccessfulPollTimestamp;
    private static int _lastRawUiDirectionMask;
    private static UiNavDir _pendingUiDirection;
    private static long _pendingUiDirectionTimestamp;
    private const int UiDirectionEventMaxAgeMs = 250;
    private readonly struct Snapshot
    {
        internal readonly int Mask;
        internal readonly int DpadMask;
        internal readonly long Packet;
        internal readonly short Lx, Ly, Rx, Ry;
        internal Snapshot(int mask, int dpadMask, long packet, short lx, short ly, short rx, short ry)
        {
            Mask = mask; DpadMask = dpadMask; Packet = packet; Lx = lx; Ly = ly; Rx = rx; Ry = ry;
        }
        internal bool Active => Mask != 0 || Math.Abs((int)Lx) >= 1800 || Math.Abs((int)Ly) >= 1800
            || Math.Abs((int)Rx) >= 1800 || Math.Abs((int)Ry) >= 1800;
    }
    private static readonly string[] _lastApiErrors = { "", "" };
    internal static string Status { get; private set; } = "gp?";
    private static int _maximumCount = 1;
    private static bool _maximumCountInitialized;
    private static string _limitError = "";

    internal static void ResetForTests()
    {
        ShutdownPolling();
        _loggedConnect = false;
        _registered = false;
        _pollingLogNoted = false;
        _selectedApiPlayer = 0;
        _miss = 0;
        _lastSuccessfulPollTimestamp = 0;
        ClearPendingUiDirection();
        ResetButtonStabilizer();
        ResetSecond();
        _lastComponentSignature[0] = _lastComponentSignature[1] = "";
        _maximumCount = 1;
        _maximumCountInitialized = false;
        _limitError = "";
        _lastApiErrors[0] = _lastApiErrors[1] = "";
        Status = "gp?";
    }

    internal static void InitializePolling()
    {
        if (!_pollingLogNoted)
        {
            _pollingLogNoted = true;
            HostDiag.Note("gamepad worker poll 8ms");
        }
        TryRegisterConnection();
    }

    internal static void StartPolling()
    {
        InitializePolling();
        while (true)
        {
            Thread? stoppingThread = null;
            lock (PollLifecycleGate)
            {
                if (_pollThread != null && _pollThread.IsAlive && _pollingShutdown)
                {
                    stoppingThread = _pollThread;
                }
                else
                {
                    _pollingShutdown = false;
                    _pollingEnabled = true;
                    if (_pollThread == null || !_pollThread.IsAlive)
                    {
                        _pollThread = new Thread(PollLoop)
                        {
                            IsBackground = true,
                            Name = "tizen-gamepad-poll",
                        };
                        _pollThread.Start();
                    }
                    PollWake.Set();
                    return;
                }
            }

            stoppingThread.Join();
        }
    }

    internal static void StopPolling()
    {
        _pollingEnabled = false;
        PollWake.Set();
    }

    internal static bool TryConsumeUiDirection(out UiNavDir direction)
    {
        lock (UiDirectionGate)
        {
            var now = Stopwatch.GetTimestamp();
            var maxAge = Stopwatch.Frequency * UiDirectionEventMaxAgeMs / 1000;
            if (_pendingUiDirection == UiNavDir.None
                || now < _pendingUiDirectionTimestamp
                || now - _pendingUiDirectionTimestamp > maxAge)
            {
                _pendingUiDirection = UiNavDir.None;
                _pendingUiDirectionTimestamp = 0;
                direction = UiNavDir.None;
                return false;
            }

            direction = _pendingUiDirection;
            _pendingUiDirection = UiNavDir.None;
            _pendingUiDirectionTimestamp = 0;
            return true;
        }
    }

    internal static void ClearPendingUiDirection()
    {
        lock (UiDirectionGate)
        {
            _lastRawUiDirectionMask = 0;
            _pendingUiDirection = UiNavDir.None;
            _pendingUiDirectionTimestamp = 0;
        }
    }

    internal static void DiscardPendingUiDirection()
    {
        lock (UiDirectionGate)
        {
            _pendingUiDirection = UiNavDir.None;
            _pendingUiDirectionTimestamp = 0;
        }
    }

    private static void ObserveRawUiDirection(int rawMask, long timestamp)
    {
        rawMask &= DirectionMask;
        lock (UiDirectionGate)
        {
            var newlyPressed = rawMask & ~_lastRawUiDirectionMask;
            if (rawMask != 0 && (newlyPressed != 0 || _lastRawUiDirectionMask == 0))
            {
                var direction = TvUiNav.DirectionFromMask(rawMask);
                if (direction != UiNavDir.None)
                {
                    _pendingUiDirection = direction;
                    _pendingUiDirectionTimestamp = timestamp;
                }
            }
            _lastRawUiDirectionMask = rawMask;
        }
    }

    internal static void ShutdownPolling()
    {
        Thread? thread;
        lock (PollLifecycleGate)
        {
            _pollingEnabled = false;
            _pollingShutdown = true;
            thread = _pollThread;
            PollWake.Set();
        }

        if (thread != null && thread != Thread.CurrentThread)
            thread.Join(1000);

        lock (PollLifecycleGate)
        {
            if (_pollThread == thread && (thread == null || !thread.IsAlive))
                _pollThread = null;
        }
    }

    private static void PollLoop()
    {
        var intervalTicks = Math.Max(1, Stopwatch.Frequency * PollIntervalMs / 1000);
        long next = 0;
        while (!_pollingShutdown)
        {
            if (!_pollingEnabled)
            {
                PollWake.WaitOne();
                continue;
            }

            var started = Stopwatch.GetTimestamp();
            if (next == 0 || started - next >= intervalTicks || started < next)
                next = started;
            next += intervalTicks;
            lock (PollExecutionGate)
            {
                if (!_pollingEnabled || _pollingShutdown)
                    continue;
                Poll();
            }

            if (_pollingShutdown || !_pollingEnabled)
                continue;

            var remainingTicks = next - Stopwatch.GetTimestamp();
            if (remainingTicks <= 0)
                continue;

            var waitMs = (int)Math.Ceiling(remainingTicks * 1000.0 / Stopwatch.Frequency);
            PollWake.WaitOne(Math.Max(1, waitMs));
        }
    }

    internal static void FlushSnapshotToPadState() { }

    internal static void Poll() => PollAt(Stopwatch.GetTimestamp());

    // PollAt is the same Samsung API → PadState path as Poll, with an explicit
    // monotonic timestamp so real pulse/gap sequences can be replayed in tests.
    internal static void PollAt(long pollTimestamp)
    {
        var telemetryValid = false;
        var telemetryPlayer = _selectedApiPlayer;
        var telemetryMask = 0;
        long telemetryPacket = 0;
        _lastApiErrors[0] = _lastApiErrors[1] = "";
        _limitError = "";

        try
        {
            // Samsung documents that PlayerIndex values above this limit throw.
            // Always probe P1, but never let an unsupported P2 lookup affect it.
            if (!_maximumCountInitialized)
            {
                _maximumCountInitialized = true;
                try
                {
                    _maximumCount = Math.Clamp(GamePad.MaximumGamePadCount, 1, 4);
                }
                catch (Exception ex)
                {
                    _maximumCount = 1;
                    _limitError = "max:" + ex.GetType().Name;
                    HostDiag.NoteOnce("gamepad-max", "gamepad limite indisponivel: " + ex.GetType().Name);
                }
            }

            // Probe independently. Never publish a second slot over a valid first slot.
            var first = ReadOne(PlayerIndex.One, 1);
            var shouldReadSecond = _maximumCount >= 2
                && (first.Status == ReadStatus.Connected || _selectedApiPlayer == 2 || _secondIndependent
                    || (_selectedApiPlayer == 0 && first.Status == ReadStatus.Disconnected));
            var second = shouldReadSecond ? ReadOne(PlayerIndex.Two, 2) : ReadResult.Disconnected;
            ReadResult selected;
            var selectedApiPlayer = 0;
            if (first.Status == ReadStatus.Connected)
            {
                // A neutral but connected P1 is still P1. Never infer identity
                // from whichever slot happens to report a button first.
                selected = first;
                selectedApiPlayer = 1;
            }
            else if (_selectedApiPlayer == 2 && second.Snapshot.HasValue)
            {
                selected = second;
                selectedApiPlayer = 2;
            }
            else if (_selectedApiPlayer == 2 && first.Status == ReadStatus.Error)
            {
                // Preserve P2 through a temporary P1 query failure.
                selected = second.Status == ReadStatus.Error ? second : ReadResult.Error;
                selectedApiPlayer = 2;
            }
            else if (_selectedApiPlayer == 0 && first.Status == ReadStatus.Disconnected
                     && second.Snapshot.HasValue)
            {
                selected = second;
                selectedApiPlayer = 2;
            }
            else
            {
                selected = first;
                selectedApiPlayer = _selectedApiPlayer == 1 ? 1 : 0;
            }

            if (selected.Snapshot is { } sample)
            {
                _miss = 0;
                _lastSuccessfulPollTimestamp = pollTimestamp;
                if (_selectedApiPlayer != selectedApiPlayer)
                {
                    ResetButtonStabilizer();
                    ClearPendingUiDirection();
                }
                _selectedApiPlayer = selectedApiPlayer;
                ObserveRawUiDirection(sample.DpadMask, pollTimestamp);
                var stableMask = StabilizeButtonMask(sample, pollTimestamp);
                PadState.PublishGamePad(0, stableMask, sample.Packet,
                    sample.Lx, sample.Ly, sample.Rx, sample.Ry, sample.DpadMask, sample.Mask);
                telemetryValid = true;
                telemetryPlayer = selectedApiPlayer;
                telemetryMask = sample.Mask;
                telemetryPacket = sample.Packet;
            }
            else if (selected.Status == ReadStatus.Error)
            {
                ObserveRawUiDirection(0, pollTimestamp);
                _miss++;
                var staleForMs = _lastSuccessfulPollTimestamp == 0 ? 0
                    : (pollTimestamp - _lastSuccessfulPollTimestamp) * 1000.0 / Stopwatch.Frequency;
                if (_lastSuccessfulPollTimestamp != 0 && _miss >= 8 && staleForMs >= 500)
                {
                    _selectedApiPlayer = 0;
                    _lastSuccessfulPollTimestamp = 0;
                    ResetButtonStabilizer();
                    ClearPendingUiDirection();
                    PadState.ClearGamePadPort(0);
                }
            }
            else
            {
                ObserveRawUiDirection(0, pollTimestamp);
                if (++_miss >= 3)
                {
                    _selectedApiPlayer = 0;
                    _lastSuccessfulPollTimestamp = 0;
                    ResetButtonStabilizer();
                    ClearPendingUiDirection();
                    PadState.ClearGamePadPort(0);
                }
            }
            // A Samsung slot may mirror the same physical controller. Wait for a
            // distinct active sample, then allow both players to press identical keys.
            if (_selectedApiPlayer == 1 && second.Snapshot is { } other)
            {
                if (!_secondIndependent && first.Snapshot is { } primary && other.Active &&
                    (other.Mask != primary.Mask || other.Lx != primary.Lx || other.Ly != primary.Ly ||
                     other.Rx != primary.Rx || other.Ry != primary.Ry))
                    _secondIndependent = true;
                if (_secondIndependent)
                {
                    _secondLastSuccess = pollTimestamp;
                    var mask = StabilizeButtonMask(other, pollTimestamp, _secondUntil);
                    PadState.PublishGamePad(1, mask, other.Packet, other.Lx, other.Ly, other.Rx, other.Ry, other.DpadMask, other.Mask);
                }
            }
            else if (_selectedApiPlayer != 1 || second.Status != ReadStatus.Error ||
                pollTimestamp - _secondLastSuccess >= Stopwatch.Frequency / 2)
                ResetSecond();

            var anyConnected = selected.Snapshot.HasValue;
            Status = _secondIndependent ? $"gp2/{_maximumCount}" : anyConnected ? $"gp1/{_maximumCount}" : $"gp0/{_maximumCount}";
            if (_selectedApiPlayer == 2) Status += " P2→P1";
            for (var i = 0; i < _lastApiErrors.Length; i++)
                if (!string.IsNullOrEmpty(_lastApiErrors[i]))
                    Status += "!p" + (i + 1) + ":" + _lastApiErrors[i];
            if (!string.IsNullOrEmpty(_limitError))
                Status += "!" + _limitError;
            if (anyConnected && !_loggedConnect)
            {
                _loggedConnect = true;
                HostDiag.Note("gamepad ligado " + Status);
            }
        }
        catch (Exception ex)
        {
            Status = "gp err";
            HostDiag.Fail("gamepad", ex);
        }
        finally
        {
            PadInputTelemetry.RecordGamePadPoll(pollTimestamp, telemetryPlayer,
                telemetryValid, telemetryMask, telemetryPacket);
        }
    }

    private static void ResetSecond()
    {
        if (!_secondIndependent) return;
        PadState.ClearGamePadPort(1);
        _secondIndependent = false;
        _secondLastSuccess = 0;
        Array.Clear(_secondUntil, 0, _secondUntil.Length);
    }

    private static int StabilizeButtonMask(Snapshot sample, long timestamp, long[]? deadlines = null)
    {
        var rawMask = sample.Mask;
        var until = deadlines ?? _buttonUntil;
        // A fresh direction supersedes the old pulse on that axis only.
        if ((rawMask & ((1 << PadState.Up) | (1 << PadState.Down))) != 0)
            until[PadState.Up] = until[PadState.Down] = 0;
        if ((rawMask & ((1 << PadState.Left) | (1 << PadState.Right))) != 0)
            until[PadState.Left] = until[PadState.Right] = 0;
        var stableMask = 0;
        for (var button = 0; button < until.Length; button++)
        {
            var bit = 1 << button;
            if ((rawMask & bit) != 0)
            {
                if ((DirectionMask & bit) != 0 && (sample.DpadMask & bit) == 0)
                {
                    stableMask |= bit;
                    continue;
                }
                var releaseGraceMs = (DirectionMask & bit) != 0
                    ? DirectionReleaseGraceMs
                    : (PauseChordMask & bit) != 0
                        ? PauseChordReleaseGraceMs
                        : ActionReleaseGraceMs;
                var holdTicks = Math.Max(1, Stopwatch.Frequency * releaseGraceMs / 1000);
                until[button] = timestamp + holdTicks;
            }

            if (until[button] > timestamp)
                stableMask |= bit;
            else
                until[button] = 0;
        }

        if (deadlines == null && stableMask != _stableButtonMask)
        {
            PadInputTrace.Write("samsung_stable",
                $"raw={rawMask:x5} mask={stableMask:x5} dirGraceMs={DirectionReleaseGraceMs} pauseGraceMs={PauseChordReleaseGraceMs} actionGraceMs={ActionReleaseGraceMs}", timestamp);
            _stableButtonMask = stableMask;
        }
        return stableMask;
    }

    private static void ResetButtonStabilizer()
    {
        Array.Clear(_buttonUntil, 0, _buttonUntil.Length);
        _stableButtonMask = 0;
    }

    private static void TryRegisterConnection()
    {
        if (_registered)
            return;
        _registered = true;
        try
        {
            var gp = typeof(GamePad);
            foreach (var name in new[] { "ConnectCallback", "ConnectionStatus" })
            {
                var ev = gp.GetEvent(name, BindingFlags.Public | BindingFlags.Static);
                if (ev?.EventHandlerType == null)
                    continue;
                var handler = Delegate.CreateDelegate(
                    ev.EventHandlerType,
                    typeof(TvGamePad).GetMethod(nameof(OnGamePadConnection),
                        BindingFlags.Static | BindingFlags.NonPublic)!);
                ev.AddEventHandler(null, handler);
                HostDiag.Note("gamepad evt " + name);
                return;
            }
        }
        catch (Exception ex)
        {
            HostDiag.Note("gamepad evt skip " + ex.GetType().Name);
        }
    }

    private static void OnGamePadConnection(object? sender, EventArgs e) =>
        HostDiag.Note("gamepad plug " + (sender?.ToString() ?? "?"));

    private enum ReadStatus { Disconnected, Connected, Error }

    private readonly struct ReadResult
    {
        internal readonly ReadStatus Status;
        internal readonly Snapshot? Snapshot;

        private ReadResult(ReadStatus status, Snapshot? snapshot)
        {
            Status = status;
            Snapshot = snapshot;
        }

        internal static ReadResult Disconnected => new(ReadStatus.Disconnected, null);
        internal static ReadResult Error => new(ReadStatus.Error, null);
        internal static ReadResult Connected(Snapshot snapshot) => new(ReadStatus.Connected, snapshot);
    }

    private static ReadResult ReadOne(PlayerIndex index, int apiPlayer)
    {
        try
        {
            var pad = GamePad.GetState(index);

            if (!pad.IsConnected) return ReadResult.Disconnected;
            var packet = Convert.ToInt64(pad.PacketNumber);

            var buttonMask = 0;
            var b = pad.Buttons;
            buttonMask |= ControllerInputMap.FromGamePadButtons(
                a: b.A != ButtonState.Released,
                b: b.B != ButtonState.Released,
                x: b.X != ButtonState.Released,
                y: b.Y != ButtonState.Released,
                back: b.Back != ButtonState.Released,
                start: b.Start != ButtonState.Released);
            // Standard GamePad positions: X is left (Square), Y is top (Triangle).
            Press(PadState.L, b.LeftShoulder, ref buttonMask);
            Press(PadState.R, b.RightShoulder, ref buttonMask);
            Press(PadState.L3, b.LeftStick, ref buttonMask);
            Press(PadState.R3, b.RightStick, ref buttonMask);
            Press(PadState.Guide, b.BigButton, ref buttonMask);

            var d = pad.DPad;
            var hatActive = d.Up != ButtonState.Released || d.Down != ButtonState.Released
                            || d.Left != ButtonState.Released || d.Right != ButtonState.Released;
            var dpadMask = 0;
            if (hatActive)
            {
                Press(PadState.Up, d.Up, ref dpadMask);
                Press(PadState.Down, d.Down, ref dpadMask);
                Press(PadState.Left, d.Left, ref dpadMask);
                Press(PadState.Right, d.Right, ref dpadMask);
            }
            var mappedDpadMask = NormalizeSamsungDpadMask(dpadMask);

            var left = pad.ThumbSticks.Left;
            var right = pad.ThumbSticks.Right;
            RadialDeadzone(ref left.X, ref left.Y, 0.14f);
            RadialDeadzone(ref right.X, ref right.Y, 0.14f);

            var stickMask = !hatActive ? ControllerInputMap.StickDirectionMask(left.X, left.Y) : 0;

            var triggerMask = 0;
            if (pad.Triggers.Left > 0.35f) triggerMask |= 1 << PadState.L2;
            if (pad.Triggers.Right > 0.35f) triggerMask |= 1 << PadState.R2;
            var mask = buttonMask | mappedDpadMask | stickMask | triggerMask;
            TraceComponents(apiPlayer, buttonMask, dpadMask, mappedDpadMask, stickMask, triggerMask, mask);

            return ReadResult.Connected(new Snapshot(mask, mappedDpadMask, packet, (short)(left.X * 32767f),
                (short)(-left.Y * 32767f), (short)(right.X * 32767f), (short)(-right.Y * 32767f)));
        }
        catch (Exception ex)
        {
            NoteApiError(apiPlayer, ex.GetType().Name);
            return ReadResult.Error;
        }
    }

    private static int NormalizeSamsungDpadMask(int dpadMask)
    {
        // On this TV/controller, pressing only Down repeatedly arrives from Samsung as
        // the exact Down+Right pair. Drop that observed Right alias; preserve other diagonals.
        return dpadMask == DownRightDpadMask ? 1 << PadState.Down : dpadMask;
    }

    private static void TraceComponents(int apiPlayer, int buttons, int dpad, int mappedDpad,
        int stick, int triggers, int mask)
    {
        if (!PadInputTrace.Enabled || apiPlayer is < 1 or > 2)
            return;
        var signature = $"{buttons:x5}:{dpad:x5}:{mappedDpad:x5}:{stick:x5}:{triggers:x5}:{mask:x5}";
        var slot = apiPlayer - 1;
        if (string.Equals(_lastComponentSignature[slot], signature, StringComparison.Ordinal))
            return;
        _lastComponentSignature[slot] = signature;
        PadInputTrace.Write("samsung_parts",
            $"p={apiPlayer} buttons={buttons:x5} dpad={dpad:x5} dpadMapped={mappedDpad:x5} stick={stick:x5} triggers={triggers:x5} final={mask:x5}");
    }

    private static void NoteApiError(int player, string error)
    {
        if (player is >= 1 and <= 2)
            _lastApiErrors[player - 1] = error;
        HostDiag.NoteOnce("gamepad-api-" + player + "-" + error,
            "gamepad API P" + player + " falhou: " + error);
    }

    private static void Press(int id, ButtonState state, ref int mask)
    {
        if (state != ButtonState.Released)
            mask |= 1 << id;
    }

    private static void RadialDeadzone(ref float x, ref float y, float dead)
    {
        var r = MathF.Sqrt(x * x + y * y);
        if (r <= dead)
        {
            x = y = 0;
            return;
        }

        var scale = (Math.Min(r, 1f) - dead) / (r * (1f - dead));
        x *= scale;
        y *= scale;
    }

}
