using System;

namespace PcsxTizenTv;

/// <summary>Decision returned by <see cref="FrameskipGovernor.Update"/>.</summary>
internal enum FrameskipChange { None, Enable, Disable, WatchdogTrip, GuardTrip }

/// <summary>Values reported to the core through RETRO_ENVIRONMENT_SET_AUDIO_BUFFER_STATUS_CALLBACK.</summary>
internal readonly struct AudioBufferStatus
{
    internal AudioBufferStatus(bool active, uint occupancy, bool underrunLikely)
    {
        Active = active;
        Occupancy = occupancy;
        UnderrunLikely = underrunLikely;
    }

    internal bool Active { get; }
    internal uint Occupancy { get; }
    internal bool UnderrunLikely { get; }
}

/// <summary>
/// Host-side guard for the core's libretro auto frameskip (pcsx_rearmed_frameskip_type=auto).
/// Pure logic, called on the core thread once per retro_run.
///
///  1. Every game loads with frameskip DISABLED (known-good path, no black screen).
///  2. It is switched on in flight only after ArmRealFrames real frames with gameplay and audio
///     running; the real-frame rate of that period is the game's baseline.
///  3. underrun_likely is NOT "below low-water": the cushion normally sits at ~27 ms of 80 and
///     runs dry ~19x/s while the device buffer (50 ms) still plays. A request needs either an
///     audible dry stretch reported by TvAudioOutput (cushion empty longer than the device
///     buffer can cover) or a sustained near-empty cushion (NearEmptyRuns runs below
///     NearEmptyMs). Hysteresis: the request state clears once fill reaches ClearMs.
///     Requests are rate-limited (MaxRequestsPerSec). The core ORs the flag in and clears it
///     after each skipped frame, so every request costs at most one skipped frame.
///  4. Watchdog: no real frame for WatchdogMs while on => off.
///  5. Rate guard: real frames over GuardWindowMs below 70% of the baseline (or below 20/s
///     for games whose baseline allows it) while skip requests were made => off.
///  6. After a trip: exponential cooldown of gameplay time before re-arming; after MaxTrips
///     watchdog or MaxGuardTrips guard trips it stays off for the game.
/// </summary>
internal sealed class FrameskipGovernor
{
    internal const int ArmRealFrames = 180;
    internal const double MinBaselineMs = 2000;
    internal const int StatusGraceRuns = 30;
    internal const double WatchdogMs = 1500;
    internal const double RecentFrameMs = 250;
    internal const double FrozenGapMs = 250;
    internal const int MaxTrips = 3;
    internal const string CoreInterval = "2";

    internal const double NearEmptyMs = 12;
    internal const double ClearMs = 24;
    internal const int NearEmptyRuns = 6;
    internal const double AudibleHoldMs = 300;
    internal const double StateMaxMs = 250;
    internal const double MaxRequestsPerSec = 6;
    internal const double RequestBurst = 3;

    internal const double GuardWindowMs = 2000;
    internal const double GuardRatio = 0.7;
    internal const double GuardFloorFps = 20;
    internal const int MaxGuardTrips = 3;
    internal const double CooldownBaseMs = 10000;

    private double _lastRealMs = double.NaN;
    private double _lastUpdateMs = double.NaN;
    private int _realSinceArm;
    private int _runsSinceEnable;
    private double _armMs;
    private int _armReal;
    private double _cooldownLeftMs;

    private double _winMs;
    private int _winReal, _winRequests;

    private bool _underrunState;
    private double _stateTriggerMs = double.NaN;
    private int _lowRuns;
    private int _lastAudibleCount = -1;
    private double _lastAudibleMs = double.NaN;
    private double _tokens;
    private double _lastTokenMs = double.NaN;

    internal bool CoreAuto { get; private set; }
    internal int Trips { get; private set; }
    internal int GuardTrips { get; private set; }
    internal bool LockedOff => Trips >= MaxTrips || GuardTrips >= MaxGuardTrips;
    internal int RealSinceArm => _realSinceArm;
    internal double BaselineFps { get; private set; }
    internal double LastWindowFps { get; private set; }
    internal double CooldownLeftMs => _cooldownLeftMs;
    internal int UnderrunRequests { get; private set; }

    internal double GuardThresholdFps
    {
        get
        {
            var t = GuardRatio * BaselineFps;
            if (BaselineFps * 0.9 >= GuardFloorFps)
                t = Math.Max(t, GuardFloorFps);
            return t;
        }
    }

    /// <summary>New game: always start disabled.</summary>
    internal void Reset()
    {
        CoreAuto = false;
        Trips = 0;
        GuardTrips = 0;
        BaselineFps = 0;
        LastWindowFps = 0;
        UnderrunRequests = 0;
        _cooldownLeftMs = 0;
        _runsSinceEnable = 0;
        _lastRealMs = double.NaN;
        _lastUpdateMs = double.NaN;
        _lastAudibleCount = -1;
        _lastAudibleMs = double.NaN;
        _lowRuns = 0;
        Rearm();
        ResetUnderrunState();
        ResetGuardWindow();
    }

    /// <param name="settingOn">"Pular quadros" (global or per game) is Automático.</param>
    /// <param name="gameplay">Emulation running (not paused, not warm-up, no fast-forward).</param>
    /// <param name="audioRunning">PCM cushion writer is running.</param>
    /// <param name="realFrame">This retro_run delivered at least one non-NULL video frame.</param>
    internal FrameskipChange Update(bool settingOn, bool gameplay, bool audioRunning, bool realFrame, double nowMs)
    {
        var dt = double.IsNaN(_lastUpdateMs) ? 0 : Math.Max(0, nowMs - _lastUpdateMs);
        var frozen = dt > FrozenGapMs;   // pause menu / background: not "no picture"
        if (frozen)
        {
            if (!double.IsNaN(_lastRealMs)) _lastRealMs += dt;
            ResetGuardWindow();
        }
        _lastUpdateMs = nowMs;
        var gdt = gameplay && !frozen ? dt : 0;

        if (realFrame)
        {
            _lastRealMs = nowMs;
            if (_realSinceArm < int.MaxValue) _realSinceArm++;
        }

        if (CoreAuto)
        {
            if (!gameplay)
            {
                _lastRealMs = nowMs;   // watchdog and guard measure gameplay time only
                ResetGuardWindow();
            }
            else if (_runsSinceEnable < int.MaxValue)
                _runsSinceEnable++;

            if (!settingOn)
            {
                TurnOff();
                return FrameskipChange.Disable;
            }
            if (gameplay && (double.IsNaN(_lastRealMs) || nowMs - _lastRealMs > WatchdogMs))
            {
                Trips++;
                TurnOff();
                StartCooldown();
                return FrameskipChange.WatchdogTrip;
            }
            if (gameplay)
            {
                _winMs += gdt;
                if (realFrame) _winReal++;
                if (_winMs >= GuardWindowMs)
                {
                    LastWindowFps = _winReal * 1000.0 / _winMs;
                    var skipped = _winRequests > 0;
                    ResetGuardWindow();
                    if (skipped && LastWindowFps < GuardThresholdFps)
                    {
                        GuardTrips++;
                        TurnOff();
                        StartCooldown();
                        return FrameskipChange.GuardTrip;
                    }
                }
            }
            return FrameskipChange.None;
        }

        if (gameplay)
        {
            _cooldownLeftMs = Math.Max(0, _cooldownLeftMs - gdt);
            _armMs += gdt;
            if (realFrame) _armReal++;
        }

        if (settingOn && !LockedOff && gameplay && audioRunning && _cooldownLeftMs <= 0
            && _realSinceArm >= ArmRealFrames && _armMs >= MinBaselineMs)
        {
            BaselineFps = _armReal * 1000.0 / _armMs;
            CoreAuto = true;
            _runsSinceEnable = 0;
            _lastRealMs = nowMs;   // watchdog counts from the switch
            ResetGuardWindow();
            ResetUnderrunState();
            return FrameskipChange.Enable;
        }
        return FrameskipChange.None;
    }

    /// <summary>Status for the core's audio-buffer callback.</summary>
    /// <param name="fillMs">Cushion fill in ms.</param>
    /// <param name="capacityMs">Cushion capacity in ms.</param>
    /// <param name="audibleUnderruns">Monotonic count of audible dry stretches (TvAudioOutput).</param>
    internal AudioBufferStatus Status(bool gameplay, bool audioRunning, double fillMs, double capacityMs,
        int audibleUnderruns, double nowMs)
    {
        if (audibleUnderruns != _lastAudibleCount)
        {
            if (_lastAudibleCount >= 0 && audibleUnderruns > _lastAudibleCount)
                _lastAudibleMs = nowMs;
            _lastAudibleCount = audibleUnderruns;
        }
        _lowRuns = fillMs < NearEmptyMs ? _lowRuns + 1 : 0;

        var active = CoreAuto && gameplay && audioRunning && capacityMs > 0;
        var occupancy = capacityMs > 0 ? (uint)Math.Clamp(fillMs * 100.0 / capacityMs, 0, 100) : 0u;
        if (!active)
        {
            ResetUnderrunState();
            return new AudioBufferStatus(active, occupancy, false);
        }

        var audibleRecent = !double.IsNaN(_lastAudibleMs) && nowMs - _lastAudibleMs <= AudibleHoldMs;
        var trigger = (audibleRecent && fillMs < ClearMs) || _lowRuns >= NearEmptyRuns;
        if (trigger)
        {
            _underrunState = true;
            _stateTriggerMs = nowMs;
        }
        else if (_underrunState && (fillMs >= ClearMs || nowMs - _stateTriggerMs > StateMaxMs))
            _underrunState = false;

        var frameRecent = !double.IsNaN(_lastRealMs) && nowMs - _lastRealMs <= RecentFrameMs;
        var request = _underrunState && _runsSinceEnable >= StatusGraceRuns && frameRecent && TakeToken(nowMs);
        if (request)
        {
            _winRequests++;
            UnderrunRequests++;
        }
        return new AudioBufferStatus(active, occupancy, request);
    }

    private bool TakeToken(double nowMs)
    {
        if (double.IsNaN(_lastTokenMs))
            _tokens = RequestBurst;
        else
            _tokens = Math.Min(RequestBurst, _tokens + Math.Max(0, nowMs - _lastTokenMs) * MaxRequestsPerSec / 1000.0);
        _lastTokenMs = nowMs;
        if (_tokens < 1)
            return false;
        _tokens -= 1;
        return true;
    }

    private void TurnOff()
    {
        CoreAuto = false;
        Rearm();
        ResetUnderrunState();
        ResetGuardWindow();
    }

    private void StartCooldown()
    {
        var n = Math.Max(1, Trips + GuardTrips);
        _cooldownLeftMs = CooldownBaseMs * Math.Pow(2, Math.Min(n - 1, 6));
    }

    private void Rearm()
    {
        _realSinceArm = 0;
        _armMs = 0;
        _armReal = 0;
    }

    internal void ResetUnderrunState()
    {
        _lowRuns = 0;
        _lastAudibleMs = double.NaN;
        _underrunState = false;
        _stateTriggerMs = double.NaN;
        _lastTokenMs = double.NaN;
    }

    private void ResetGuardWindow()
    {
        _winMs = 0;
        _winReal = 0;
        _winRequests = 0;
    }
}
