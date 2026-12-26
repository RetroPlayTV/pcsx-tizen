using System;
using System.Diagnostics;

namespace PcsxTizenTv;

internal readonly struct PadInputTelemetrySnapshot
{
    internal readonly long PollCount;
    internal readonly long FailedPollCount;
    internal readonly long CoreSnapshotCount;
    internal readonly double PollAverageMs;
    internal readonly double PollMinMs;
    internal readonly double PollMaxMs;
    internal readonly long ApiPresses;
    internal readonly long ApiReleases;
    internal readonly long CorePresses;
    internal readonly long CoreReleases;
    internal readonly long HiddenPacketChanges;
    internal readonly int ApiPlayer;
    internal readonly int ApiMask;
    internal readonly int CoreMask;
    internal readonly int GamePadMask;
    internal readonly int EvdevMask;
    internal readonly int KeyboardMask;
    internal readonly string Source;
    internal readonly bool Focused;
    internal readonly long FocusChanges;

    internal PadInputTelemetrySnapshot(long pollCount, long failedPollCount, long coreSnapshotCount, double pollAverageMs,
        double pollMinMs, double pollMaxMs, long apiPresses, long apiReleases, long corePresses,
        long coreReleases, long hiddenPacketChanges, int apiPlayer, int apiMask, int coreMask,
        int gamePadMask, int evdevMask, int keyboardMask, string source, bool focused, long focusChanges)
    {
        PollCount = pollCount;
        FailedPollCount = failedPollCount;
        CoreSnapshotCount = coreSnapshotCount;
        PollAverageMs = pollAverageMs;
        PollMinMs = pollMinMs;
        PollMaxMs = pollMaxMs;
        ApiPresses = apiPresses;
        ApiReleases = apiReleases;
        CorePresses = corePresses;
        CoreReleases = coreReleases;
        HiddenPacketChanges = hiddenPacketChanges;
        ApiPlayer = apiPlayer;
        ApiMask = apiMask;
        CoreMask = coreMask;
        GamePadMask = gamePadMask;
        EvdevMask = evdevMask;
        KeyboardMask = keyboardMask;
        Source = source;
        Focused = focused;
        FocusChanges = focusChanges;
    }
}

/// <summary>Low-overhead counters for the real Samsung poll and libretro input snapshots.</summary>
internal static class PadInputTelemetry
{
    private static readonly object Gate = new();
    private static long _pollCount;
    private static long _failedPollCount;
    private static long _coreSnapshotCount;
    private static long _lastPollTimestamp;
    private static long _intervalCount;
    private static double _intervalTotalMs;
    private static double _intervalMinMs = double.PositiveInfinity;
    private static double _intervalMaxMs;
    private static long _apiPresses;
    private static long _apiReleases;
    private static long _corePresses;
    private static long _coreReleases;
    private static long _hiddenPacketChanges;
    private static int _apiPlayer = -1;
    private static int _apiMask;
    private static bool _hasApiSample;
    private static long _apiPacket;
    private static int _coreMask;
    private static int _gamePadMask;
    private static int _evdevMask;
    private static int _keyboardMask;
    private static string _source = "None";
    private static bool _focused = true;
    private static bool _hasFocusSample;
    private static bool? _lastTracePollValid;
    private static long _focusChanges;

    internal static void RecordGamePadPoll(long timestamp, int apiPlayer, bool hasSample, int mask, long packet)
    {
        lock (Gate)
        {
            _pollCount++;
            if (_lastPollTimestamp != 0 && timestamp >= _lastPollTimestamp)
            {
                var interval = (timestamp - _lastPollTimestamp) * 1000.0 / Stopwatch.Frequency;
                _intervalCount++;
                _intervalTotalMs += interval;
                _intervalMinMs = Math.Min(_intervalMinMs, interval);
                _intervalMaxMs = Math.Max(_intervalMaxMs, interval);
            }
            _lastPollTimestamp = timestamp;

            if (PadInputTrace.Enabled
                && (_lastTracePollValid != hasSample || (hasSample && (_apiMask != mask || _apiPlayer != apiPlayer))))
            {
                PadInputTrace.Write("samsung", $"valid={(hasSample ? 1 : 0)} p={apiPlayer} mask={mask:x5} packet={packet}", timestamp);
                _lastTracePollValid = hasSample;
            }

            if (!hasSample)
            {
                _failedPollCount++;
                return;
            }

            if (_hasApiSample && _apiPlayer == apiPlayer)
            {
                var delta = unchecked((uint)packet - (uint)_apiPacket);
                if (delta > 1 && delta < 0x80000000)
                    _hiddenPacketChanges += delta - 1;

                CountTransitions(_apiMask, mask, ref _apiPresses, ref _apiReleases);
            }
            else
            {
                if (_hasApiSample)
                    _apiReleases += CountBits(_apiMask);
                _apiPresses += CountBits(mask);
            }

            _apiPlayer = apiPlayer;
            _apiMask = mask;
            _apiPacket = packet;
            _hasApiSample = true;
        }
    }

    internal static void RecordLibretroInput(int mask, string source, int gamePadMask, int evdevMask, int keyboardMask)
    {
        lock (Gate)
        {
            if (PadInputTrace.Enabled
                && (_coreSnapshotCount == 0 || _coreMask != mask || _source != source
                    || _gamePadMask != gamePadMask || _evdevMask != evdevMask || _keyboardMask != keyboardMask))
                PadInputTrace.Write("core", $"mask={mask:x5} source={source} g={gamePadMask:x5} e={evdevMask:x5} k={keyboardMask:x5}");
            _coreSnapshotCount++;
            CountTransitions(_coreMask, mask, ref _corePresses, ref _coreReleases);
            _coreMask = mask;
            _source = source;
            _gamePadMask = gamePadMask;
            _evdevMask = evdevMask;
            _keyboardMask = keyboardMask;
        }
    }

    internal static void RecordFocus(bool focused)
    {
        lock (Gate)
        {
            if (PadInputTrace.Enabled && (!_hasFocusSample || _focused != focused))
                PadInputTrace.Write("focus", focused ? "active" : "inactive");
            if (_hasFocusSample && _focused != focused)
                _focusChanges++;
            _focused = focused;
            _hasFocusSample = true;
        }
    }

    internal static PadInputTelemetrySnapshot Read()
    {
        lock (Gate)
        {
            var avg = _intervalCount == 0 ? 0 : _intervalTotalMs / _intervalCount;
            var min = double.IsPositiveInfinity(_intervalMinMs) ? 0 : _intervalMinMs;
            return new PadInputTelemetrySnapshot(_pollCount, _failedPollCount, _coreSnapshotCount, avg, min, _intervalMaxMs,
                _apiPresses, _apiReleases, _corePresses, _coreReleases, _hiddenPacketChanges,
                _apiPlayer, _apiMask, _coreMask, _gamePadMask, _evdevMask, _keyboardMask,
                _source, _focused, _focusChanges);
        }
    }

    internal static (string PollLine, string InputLine) HudLines()
    {
        var value = Read();
        var poll = value.PollCount < 2
            ? "poll --"
            : $"poll {value.PollAverageMs:0.0}/{value.PollMinMs:0.0}-{value.PollMaxMs:0.0}ms";
        var focus = value.Focused ? "f1" : "f0";
        var source = value.Source switch
        {
            "Samsung" => "s",
            "Linux" => "e",
            "Mixed" => "m",
            _ => "-",
        };
        var player = value.ApiPlayer is >= 1 and <= 4 ? value.ApiPlayer : 0;
        var input = $"src{source} p{player} c{value.CoreMask & 0x3ff:x3} g{value.GamePadMask & 0x3ff:x3}"
                  + $" e{value.EvdevMask & 0x3ff:x3} k{value.KeyboardMask & 0x3ff:x3}"
                  + $" a{value.ApiPresses % 100:00}/{value.ApiReleases % 100:00}"
                  + $" c{value.CorePresses % 100:00}/{value.CoreReleases % 100:00} {focus}";
        return (poll, input);
    }

    internal static void ResetForTests()
    {
        lock (Gate)
        {
            _pollCount = 0;
            _failedPollCount = 0;
            _coreSnapshotCount = 0;
            _lastPollTimestamp = 0;
            _intervalCount = 0;
            _intervalTotalMs = 0;
            _intervalMinMs = double.PositiveInfinity;
            _intervalMaxMs = 0;
            _apiPresses = 0;
            _apiReleases = 0;
            _corePresses = 0;
            _coreReleases = 0;
            _hiddenPacketChanges = 0;
            _apiPlayer = -1;
            _apiMask = 0;
            _hasApiSample = false;
            _apiPacket = 0;
            _coreMask = 0;
            _gamePadMask = 0;
            _evdevMask = 0;
            _keyboardMask = 0;
            _source = "None";
            _focused = true;
            _hasFocusSample = false;
            _focusChanges = 0;
        }
    }

    private static void CountTransitions(int previous, int current, ref long presses, ref long releases)
    {
        presses += CountBits(current & ~previous);
        releases += CountBits(previous & ~current);
    }

    private static int CountBits(int mask)
    {
        var count = 0;
        var bits = (uint)mask;
        while (bits != 0)
        {
            bits &= bits - 1;
            count++;
        }
        return count;
    }
}
