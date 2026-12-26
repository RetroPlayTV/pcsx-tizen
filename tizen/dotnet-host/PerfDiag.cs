using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace PcsxTizenTv;

/// <summary>
/// Audio/perf diagnostics for the trace build only. Every entry point returns
/// immediately unless PadInputTrace is enabled (pad-trace-url.txt present).
/// </summary>
internal static class PerfDiag
{
    private const double HitchMs = 25.0;
    private const double SummarySeconds = 5.0;
    private static readonly object Gate = new();
    private static readonly double ToMs = 1000.0 / Stopwatch.Frequency;

    private static long _lastRunStart;
    private static long _windowStart;
    private static int _frames;
    private static double _runSum, _runMax, _gapMax;
    private static int _over167, _over20, _over33;
    private static long _audioFrames, _audioCalls;
    private static double _writeSum, _writeMax;
    private static int _writeSlow, _audioFail, _audioRecover;
    private static int _sampleRate = 44100;
    private static int _gc0, _gc1, _gc2;
    private static int _presents, _presentSlow;
    private static double _presentMax;
    private static int _resizes;
    private static volatile bool _active;
    // Per-frame callback breakdown (core thread only) and per-window totals.
    private static double _frameVideo, _frameAudioCb;
    private static double _videoTot, _videoMax, _audioCbTot, _audioCbMax, _coreTot, _coreMax;
    // Cushion (writer thread) stats.
    private static long _fillSum; private static int _fillN, _fillMin = int.MaxValue, _fillMax;
    private static int _underruns, _overflows, _partials;
    private static long _overflowBytes;
    private static double _devSum, _devMax; private static int _devN;
    private static int _sleepSkipped;
    // Frameskip / video delivery (core thread).
    private static int _realFrames, _nullFrames, _nullWhileFs, _fsOnRuns;
    private static int _fsStatusCalls, _fsActive, _fsUnderrunReq;
    private static long _fsOccSum; private static int _fsOccMin = int.MaxValue;
    private static int _fsTripsTotal, _fsEnables, _fsGuardTripsTotal;
    private static int _dryN, _audibleDry; private static double _dryMax; // per window

    private static string F(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

    internal static void GameStart(string? path, int sampleRate, double fps)
    {
        if (!PadInputTrace.Enabled) return;
        lock (Gate)
        {
            _sampleRate = sampleRate > 0 ? sampleRate : 44100;
            ResetWindowLocked(Stopwatch.GetTimestamp());
            _lastRunStart = 0;
            _active = true;
            _gc0 = GC.CollectionCount(0); _gc1 = GC.CollectionCount(1); _gc2 = GC.CollectionCount(2);
        }
        PadInputTrace.Write("game_start", $"game={Path.GetFileName(path ?? "?")} rate={sampleRate} fps={F(fps)} gcLatency={System.Runtime.GCSettings.LatencyMode}");
    }

    /// <summary>Called on the core thread right before retro_run.</summary>
    internal static long RunBegin()
    {
        if (!PadInputTrace.Enabled) return 0;
        var now = Stopwatch.GetTimestamp();
        if (_lastRunStart != 0)
        {
            var gap = (now - _lastRunStart) * ToMs;
            lock (Gate)
            {
                if (gap > _gapMax) _gapMax = gap;
            }
            if (gap > HitchMs)
                PadInputTrace.Write("run_gap", $"gap={F(gap)}", now);
        }
        _lastRunStart = now;
        return now;
    }

    /// <summary>Called on the core thread right after retro_run.</summary>
    internal static void RunEnd(long t0, double framePeriodMs)
    {
        if (t0 == 0 || !PadInputTrace.Enabled) return;
        var now = Stopwatch.GetTimestamp();
        var ms = (now - t0) * ToMs;
        bool summary = false;
        lock (Gate)
        {
            _frames++;
            _runSum += ms;
            if (ms > _runMax) _runMax = ms;
            if (ms > 16.7) _over167++;
            if (ms > 20) _over20++;
            if (ms > 33) _over33++;
            if (_windowStart == 0) _windowStart = now;
            summary = _active && (now - _windowStart) * ToMs >= SummarySeconds * 1000.0;
        }
        double video = _frameVideo, acb = _frameAudioCb, core = Math.Max(0, ms - video - acb);
        _frameVideo = _frameAudioCb = 0;
        lock (Gate)
        {
            _videoTot += video; if (video > _videoMax) _videoMax = video;
            _audioCbTot += acb; if (acb > _audioCbMax) _audioCbMax = acb;
            _coreTot += core; if (core > _coreMax) _coreMax = core;
        }
        if (ms > HitchMs)
            PadInputTrace.Write("run_slow", $"run={F(ms)} period={F(framePeriodMs)} video={F(video)} audioCb={F(acb)} core={F(core)}", now);
        if (summary) EmitSummary(now);
    }

    internal static void AudioWrite(long t0, int frames, bool ok)
    {
        if (!PadInputTrace.Enabled) return;
        var ms = (Stopwatch.GetTimestamp() - t0) * ToMs;
        lock (Gate)
        {
            _audioCalls++;
            if (ok) _audioFrames += frames;
            else _audioFail++;
            _writeSum += ms;
            if (ms > _writeMax) _writeMax = ms;
            if (ms > HitchMs) _writeSlow++;
        }
        if (ms > HitchMs)
            PadInputTrace.Write("audio_write_slow", $"write={F(ms)} frames={frames} ok={(ok ? 1 : 0)}");
        if (!ok)
            PadInputTrace.Write("audio_write_fail", $"frames={frames}");
    }

    /// <summary>Core thread: time spent in the video refresh callback (lock + copy).</summary>
    internal static void VideoCallback(long t0)
    {
        if (t0 == 0) return;
        _frameVideo += (Stopwatch.GetTimestamp() - t0) * ToMs;
    }

    /// <summary>Core thread: time spent in the audio batch callback (including cushion wait).</summary>
    internal static void AudioCallback(long t0)
    {
        if (t0 == 0) return;
        _frameAudioCb += (Stopwatch.GetTimestamp() - t0) * ToMs;
    }

    internal static long Stamp() => PadInputTrace.Enabled ? Stopwatch.GetTimestamp() : 0;

    internal static void CushionFill(int bytes)
    {
        if (!PadInputTrace.Enabled) return;
        lock (Gate)
        {
            _fillSum += bytes; _fillN++;
            if (bytes < _fillMin) _fillMin = bytes;
            if (bytes > _fillMax) _fillMax = bytes;
        }
    }

    /// <summary>Writer thread: the cushion was empty for ms before the prefill was rebuilt.</summary>
    internal static void CushionDry(double ms, bool audible)
    {
        if (!PadInputTrace.Enabled) return;
        lock (Gate)
        {
            _dryN++;
            if (ms > _dryMax) _dryMax = ms;
            if (audible) _audibleDry++;
        }
    }

    internal static void CushionUnderrun()
    {
        if (!PadInputTrace.Enabled) return;
        lock (Gate) { _underruns++; }
    }

    internal static void CushionPartial()
    {
        if (!PadInputTrace.Enabled) return;
        lock (Gate) { _partials++; }
    }

    internal static void CushionOverflow(int droppedBytes)
    {
        if (!PadInputTrace.Enabled) return;
        lock (Gate) { _overflows++; _overflowBytes += droppedBytes; }
    }

    internal static void DeviceWrite(long t0)
    {
        if (t0 == 0) return;
        var ms = (Stopwatch.GetTimestamp() - t0) * ToMs;
        lock (Gate) { _devSum += ms; _devN++; if (ms > _devMax) _devMax = ms; }
    }

    /// <summary>Core thread, after retro_run: real (non-NULL) vs NULL (dupe/skipped) video callbacks.</summary>
    internal static void VideoFrames(int real, int nulls, bool frameskipOn)
    {
        if (!PadInputTrace.Enabled) return;
        lock (Gate)
        {
            _realFrames += real; _nullFrames += nulls;
            if (frameskipOn) { _fsOnRuns++; _nullWhileFs += nulls; }
        }
    }

    /// <summary>Core thread: values sent to the core's audio-buffer status callback.</summary>
    internal static void FrameskipStatus(bool active, uint occupancy, bool underrun)
    {
        if (!PadInputTrace.Enabled) return;
        lock (Gate)
        {
            _fsStatusCalls++;
            if (active) _fsActive++;
            if (underrun) _fsUnderrunReq++;
            _fsOccSum += occupancy;
            if ((int)occupancy < _fsOccMin) _fsOccMin = (int)occupancy;
        }
    }

    internal static void FrameskipEvent(FrameskipChange change, string detail)
    {
        if (!PadInputTrace.Enabled) return;
        lock (Gate)
        {
            if (change == FrameskipChange.WatchdogTrip) _fsTripsTotal++;
            if (change == FrameskipChange.GuardTrip) _fsGuardTripsTotal++;
            if (change == FrameskipChange.Enable) _fsEnables++;
        }
        PadInputTrace.Write("frameskip", change == FrameskipChange.None ? detail : change + " " + detail);
    }

    internal static void SleepSkipped()
    {
        if (!PadInputTrace.Enabled) return;
        lock (Gate) { _sleepSkipped++; }
    }

    internal static void AudioEvent(string what, string detail)
    {
        if (!PadInputTrace.Enabled) return;
        if (what == "recover_ok" || what == "recover_fail")
            lock (Gate) { _audioRecover++; }
        PadInputTrace.Write("audio_event", $"{what} {detail}");
    }

    internal static void Present(long t0, int srcW, int srcH, int outW, int outH)
    {
        if (!PadInputTrace.Enabled || t0 == 0) return;
        var ms = (Stopwatch.GetTimestamp() - t0) * ToMs;
        lock (Gate)
        {
            _presents++;
            if (ms > _presentMax) _presentMax = ms;
            if (ms > HitchMs) _presentSlow++;
        }
        if (ms > HitchMs)
            PadInputTrace.Write("present_slow", $"present={F(ms)} src={srcW}x{srcH} out={outW}x{outH}");
    }

    internal static void TextureRecreate(int oldW, int oldH, int w, int h, long t0)
    {
        if (!PadInputTrace.Enabled) return;
        var ms = (Stopwatch.GetTimestamp() - t0) * ToMs;
        lock (Gate) { _resizes++; }
        PadInputTrace.Write("tex_recreate", $"from={oldW}x{oldH} to={w}x{h} took={F(ms)}");
    }

    private static void ResetWindowLocked(long now)
    {
        _windowStart = now;
        _frames = 0; _runSum = _runMax = _gapMax = 0;
        _over167 = _over20 = _over33 = 0;
        _audioFrames = _audioCalls = 0; _writeSum = _writeMax = 0;
        _writeSlow = _audioFail = _audioRecover = 0;
        _presents = _presentSlow = 0; _presentMax = 0;
        _resizes = 0;
        _videoTot = _videoMax = _audioCbTot = _audioCbMax = _coreTot = _coreMax = 0;
        _fillSum = 0; _fillN = 0; _fillMin = int.MaxValue; _fillMax = 0;
        _underruns = _overflows = _partials = 0; _overflowBytes = 0;
        _devSum = _devMax = 0; _devN = 0;
        _sleepSkipped = 0;
        _dryN = _audibleDry = 0; _dryMax = 0;
        _realFrames = _nullFrames = _nullWhileFs = _fsOnRuns = 0;
        _fsStatusCalls = _fsActive = _fsUnderrunReq = 0; _fsOccSum = 0; _fsOccMin = int.MaxValue;
    }

    private static void EmitSummary(long now)
    {
        string line;
        lock (Gate)
        {
            var secs = (now - _windowStart) * ToMs / 1000.0;
            if (secs <= 0) return;
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            var expected = _sampleRate * secs;
            line = string.Format(CultureInfo.InvariantCulture,
                "secs={0:F2} frames={1} fps={2:F1} runAvg={3:F2} runMax={4:F2} gapMax={5:F2} over16_7={6} over20={7} over33={8} " +
                "audioFrames={9} audioExpected={10:F0} audioRatio={11:F3} audioCalls={12} writeAvg={13:F2} writeMax={14:F2} writeSlow={15} " +
                "audioFail={16} audioRecover={17} rate={18} presents={19} presentMax={20:F2} presentSlow={21} texRecreate={22} gc0={23} gc1={24} gc2={25} gcHeapKB={26}",
                secs, _frames, _frames / secs, _frames > 0 ? _runSum / _frames : 0, _runMax, _gapMax, _over167, _over20, _over33,
                _audioFrames, expected, expected > 0 ? _audioFrames / expected : 0, _audioCalls,
                _audioCalls > 0 ? _writeSum / _audioCalls : 0, _writeMax, _writeSlow,
                _audioFail, _audioRecover, _sampleRate, _presents, _presentMax, _presentSlow, _resizes,
                g0 - _gc0, g1 - _gc1, g2 - _gc2, GC.GetTotalMemory(false) / 1024);
            double ms(int b) => b / 4.0 * 1000.0 / _sampleRate;
            line += string.Format(CultureInfo.InvariantCulture,
                " videoTot={0:F1} videoMax={1:F2} audioCbTot={2:F1} audioCbMax={3:F2} coreTot={4:F1} coreMax={5:F2}" +
                " cushionFillMin={6:F1} cushionFillAvg={7:F1} cushionFillMax={8:F1} cushionUnderruns={9} cushionOverflows={10} cushionDroppedMs={11:F1} cushionPartials={12}" +
                " devWriteAvg={13:F2} devWriteMax={14:F2} devWrites={15} sleepSkipped={16}",
                _videoTot, _videoMax, _audioCbTot, _audioCbMax, _coreTot, _coreMax,
                _fillN > 0 ? ms(_fillMin) : 0, _fillN > 0 ? ms((int)(_fillSum / _fillN)) : 0, ms(_fillMax), _underruns, _overflows, ms((int)Math.Min(int.MaxValue, _overflowBytes)), _partials,
                _devN > 0 ? _devSum / _devN : 0, _devMax, _devN, _sleepSkipped);
            line += string.Format(CultureInfo.InvariantCulture,
                " realFrames={0} nullFrames={1} fsOnRuns={2} nullWhileFs={3} fsStatusCalls={4} fsActive={5} fsUnderrunReq={6} fsOccAvg={7:F0} fsOccMin={8} fsEnablesTotal={9} fsTripsTotal={10}",
                _realFrames, _nullFrames, _fsOnRuns, _nullWhileFs, _fsStatusCalls, _fsActive, _fsUnderrunReq,
                _fsStatusCalls > 0 ? _fsOccSum / (double)_fsStatusCalls : 0, _fsStatusCalls > 0 ? _fsOccMin : 0,
                _fsEnables, _fsTripsTotal);
            line += string.Format(CultureInfo.InvariantCulture,
                " fsGuardTripsTotal={0} dryStretches={1} dryMaxMs={2:F1} audibleDry={3}",
                _fsGuardTripsTotal, _dryN, _dryMax, _audibleDry);
            _gc0 = g0; _gc1 = g1; _gc2 = g2;
            ResetWindowLocked(now);
        }
        PadInputTrace.Write("perf_summary", line, now);
    }
}
