using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Xunit;

namespace PcsxTizenTv.Tests;

public sealed class FrameskipGovernorTests
{
    private const double Cap = 80; // TvAudioOutput.CushionMs
    private const double Run16 = 1000.0 / 60;

    /// <summary>Feeds n runs; real frame when (i % realEvery == 0).</summary>
    private static double Run(FrameskipGovernor g, int n, double t, int realEvery = 1, bool setting = true,
        bool gameplay = true, bool audio = true, Action<FrameskipChange>? onChange = null, double step = 16)
    {
        for (var i = 0; i < n; i++)
        {
            t += step;
            var c = g.Update(setting, gameplay, audio, realEvery > 0 && i % realEvery == 0, t);
            if (c != FrameskipChange.None) onChange?.Invoke(c);
        }
        return t;
    }

    private static double Arm(FrameskipGovernor g, double t, int realEvery = 1)
    {
        for (var i = 0; i < 20000 && !g.CoreAuto; i++)
        {
            t += 16;
            g.Update(true, true, true, i % realEvery == 0, t);
        }
        Assert.True(g.CoreAuto);
        return t;
    }

    [Fact]
    public void Starts_disabled_and_never_enables_without_real_frames()
    {
        var g = new FrameskipGovernor();
        g.Reset();
        var t = Run(g, 3000, 0, realEvery: 0);
        Assert.False(g.CoreAuto);
        Assert.Equal(0, g.RealSinceArm);
        var s = g.Status(true, true, 0, Cap, 0, t);
        Assert.False(s.Active);
        Assert.False(s.UnderrunLikely);
    }

    [Fact]
    public void Enables_only_after_arm_frames_and_baseline_time_with_gameplay_audio_and_setting()
    {
        var g = new FrameskipGovernor();
        var t = Run(g, FrameskipGovernor.ArmRealFrames - 1, 0);
        Assert.False(g.CoreAuto);
        t = Run(g, 10, t, gameplay: false);
        t = Run(g, 10, t, audio: false);
        t = Run(g, 10, t, setting: false);
        Assert.False(g.CoreAuto);
        FrameskipChange last = FrameskipChange.None;
        Run(g, 1, t, onChange: c => last = c);
        Assert.True(g.CoreAuto);
        Assert.Equal(FrameskipChange.Enable, last);
        Assert.InRange(g.BaselineFps, 55, 65);
    }

    [Fact]
    public void Normal_cushion_level_never_requests_a_skip()
    {
        var g = new FrameskipGovernor();
        var t = Arm(g, 0, realEvery: 2);
        var requests = 0;
        for (var i = 0; i < 6000; i++)
        {
            t += Run16;
            var s = g.Status(true, true, 27, Cap, 0, t);
            Assert.True(s.Active);
            Assert.Equal(33u, s.Occupancy);   // honest: 27 of 80 ms
            if (s.UnderrunLikely) requests++;
            g.Update(true, true, true, i % 2 == 0, t);
        }
        Assert.Equal(0, requests);
        Assert.True(g.CoreAuto);
    }

    [Fact]
    public void Sustained_near_empty_requests_after_grace_with_hysteresis_and_rate_limit()
    {
        var g = new FrameskipGovernor();
        var t = Arm(g, 0, realEvery: 2);
        // Grace: no requests during the first runs even when empty.
        for (var i = 0; i < FrameskipGovernor.StatusGraceRuns; i++)
        {
            t += Run16;
            Assert.False(g.Status(true, true, 2, Cap, 0, t).UnderrunLikely);
            g.Update(true, true, true, i % 2 == 0, t);
        }
        // Recover, then single low samples never trigger.
        t += Run16;
        g.Status(true, true, 40, Cap, 0, t);
        var req = 0;
        for (var i = 0; i < 600; i++)
        {
            t += Run16;
            if (g.Status(true, true, i % 3 == 0 ? 4 : 40, Cap, 0, t).UnderrunLikely) req++;
            g.Update(true, true, true, i % 2 == 0, t);
        }
        Assert.Equal(0, req);
        // Sustained near-empty: requests start after NearEmptyRuns.
        var first = -1;
        for (var i = 0; i < 10; i++)
        {
            t += Run16;
            if (g.Status(true, true, 5, Cap, 0, t).UnderrunLikely && first < 0) first = i;
            g.Update(true, true, true, i % 2 == 0, t);
        }
        Assert.Equal(FrameskipGovernor.NearEmptyRuns - 1, first);
        // Hysteresis: between NearEmpty and Clear the state holds (bounded by rate limit)...
        req = 0;
        for (var i = 0; i < 20; i++)
        {
            t += Run16;
            if (g.Status(true, true, 18, Cap, 0, t).UnderrunLikely) req++;
            g.Update(true, true, true, i % 2 == 0, t);
        }
        Assert.InRange(req, 1, 20);
        // ...and clears as soon as fill recovers to ClearMs.
        t += Run16;
        Assert.False(g.Status(true, true, FrameskipGovernor.ClearMs, Cap, 0, t).UnderrunLikely);
        t += Run16;
        Assert.False(g.Status(true, true, 18, Cap, 0, t).UnderrunLikely);
    }

    [Fact]
    public void Requests_are_rate_limited()
    {
        var g = new FrameskipGovernor();
        var t = Arm(g, 0, realEvery: 2);
        t = Run(g, FrameskipGovernor.StatusGraceRuns, t, realEvery: 2);
        var req = 0;
        for (var i = 0; i < 60 * 5; i++)
        {
            t += Run16;
            if (g.Status(true, true, 1, Cap, 0, t).UnderrunLikely) req++;
            g.Update(true, true, true, i % 2 == 0, t);
        }
        // 5 s at <= 8/s plus the initial bucket.
        Assert.InRange(req, 25, (int)(5 * FrameskipGovernor.MaxRequestsPerSec + FrameskipGovernor.RequestBurst) + 1);
    }

    [Fact]
    public void Audible_dry_stretch_triggers_a_short_burst_only()
    {
        var g = new FrameskipGovernor();
        var t = Arm(g, 0, realEvery: 2);
        t = Run(g, FrameskipGovernor.StatusGraceRuns, t, realEvery: 2);
        var audible = 0;
        g.Status(true, true, 20, Cap, audible, t);
        audible++;
        var req = 0;
        for (var i = 0; i < 120; i++)
        {
            t += Run16;
            if (g.Status(true, true, 20, Cap, audible, t).UnderrunLikely) req++;
            g.Update(true, true, true, i % 2 == 0, t);
        }
        Assert.InRange(req, 1, 7);
    }

    [Fact]
    public void No_request_without_recent_real_frames_or_when_inactive()
    {
        var g = new FrameskipGovernor();
        var t = Arm(g, 0);
        t = Run(g, FrameskipGovernor.StatusGraceRuns, t);
        for (var i = 0; i < 10; i++) g.Status(true, true, 1, Cap, 0, t + i);
        Assert.False(g.Status(true, true, 1, Cap, 0, t + FrameskipGovernor.RecentFrameMs + 50).UnderrunLikely);
        Assert.False(g.Status(false, true, 1, Cap, 0, t).Active);
        Assert.False(g.Status(true, false, 1, Cap, 0, t).Active);
        Assert.False(g.Status(true, true, 1, 0, 0, t).Active);
    }

    [Fact]
    public void Rate_guard_trips_when_real_frames_collapse_and_backs_off()
    {
        var g = new FrameskipGovernor();
        var t = Arm(g, 0, realEvery: 2);   // ~30 fps baseline like Rumble Arena
        Assert.InRange(g.BaselineFps, 28, 33);
        Assert.Equal(Math.Max(FrameskipGovernor.GuardFloorFps, FrameskipGovernor.GuardRatio * g.BaselineFps), g.GuardThresholdFps, 3);
        var trip = FrameskipChange.None;
        for (var i = 0; i < 60 * 5 && trip == FrameskipChange.None; i++)
        {
            t += Run16;
            g.Status(true, true, 3, Cap, 0, t);              // starving: requests
            var c = g.Update(true, true, true, i % 6 == 0, t); // 10 real frames/s
            if (c != FrameskipChange.None) trip = c;
        }
        Assert.Equal(FrameskipChange.GuardTrip, trip);
        Assert.False(g.CoreAuto);
        Assert.Equal(1, g.GuardTrips);
        Assert.Equal(FrameskipGovernor.CooldownBaseMs, g.CooldownLeftMs);
        // Cooldown: no re-arm before it elapses even with plenty of frames.
        t = Run(g, (int)(FrameskipGovernor.CooldownBaseMs / 16) - 50, t, realEvery: 2);
        Assert.False(g.CoreAuto);
        // Paused time does not consume the cooldown.
        t = Run(g, 2000, t, gameplay: false);
        Assert.False(g.CoreAuto);
        t = Run(g, 400, t, realEvery: 2);
        Assert.True(g.CoreAuto);
    }

    [Fact]
    public void Frame_drops_without_skip_requests_do_not_trip_the_guard()
    {
        var g = new FrameskipGovernor();
        var t = Arm(g, 0, realEvery: 2);
        t = Run(g, 60 * 10, t, realEvery: 6);   // slow scene, but we never asked to skip
        Assert.True(g.CoreAuto);
        Assert.Equal(0, g.GuardTrips);
    }

    [Fact]
    public void Guard_locks_off_after_max_trips_with_exponential_cooldown()
    {
        var g = new FrameskipGovernor();
        var t = 0.0;
        for (var n = 1; n <= FrameskipGovernor.MaxGuardTrips; n++)
        {
            t = Arm(g, t, realEvery: 2);
            for (var i = 0; i < 60 * 5 && g.CoreAuto; i++)
            {
                t += Run16;
                g.Status(true, true, 3, Cap, 0, t);
                g.Update(true, true, true, i % 6 == 0, t);
            }
            Assert.False(g.CoreAuto);
            Assert.Equal(n, g.GuardTrips);
            Assert.Equal(FrameskipGovernor.CooldownBaseMs * Math.Pow(2, n - 1), g.CooldownLeftMs);
        }
        Assert.True(g.LockedOff);
        t = Run(g, 60 * 200, t, realEvery: 2);
        Assert.False(g.CoreAuto);
    }

    [Fact]
    public void Watchdog_turns_it_off_and_locks_after_max_trips()
    {
        var g = new FrameskipGovernor();
        var t = 0.0;
        var trips = 0;
        for (var round = 1; round <= FrameskipGovernor.MaxTrips; round++)
        {
            t = Arm(g, t);
            var runs = (int)(FrameskipGovernor.WatchdogMs / 16) + 2;
            t = Run(g, runs, t, realEvery: 0, onChange: c => { if (c == FrameskipChange.WatchdogTrip) trips++; });
            Assert.False(g.CoreAuto);
            Assert.Equal(round, trips);
            Assert.Equal(0, g.RealSinceArm);
            Assert.True(g.CooldownLeftMs > 0);
        }
        Assert.True(g.LockedOff);
        t = Run(g, 60 * 200, t);
        Assert.False(g.CoreAuto);
        g.Reset();
        Assert.False(g.LockedOff);
        Assert.Equal(0, g.Trips);
        Assert.Equal(0, g.GuardTrips);
        Assert.Equal(0, g.CooldownLeftMs);
    }

    [Fact]
    public void Frozen_loop_or_non_gameplay_time_does_not_trip_the_watchdog()
    {
        var g = new FrameskipGovernor();
        var t = Arm(g, 0);
        t += 10_000;
        Assert.Equal(FrameskipChange.None, g.Update(true, true, true, false, t));
        Assert.True(g.CoreAuto);
        t = Run(g, 300, t, realEvery: 0, gameplay: false);
        Assert.Equal(FrameskipChange.None, g.Update(true, true, true, false, t + 16));
        Assert.True(g.CoreAuto);
        Assert.Equal(0, g.Trips);
    }

    [Fact]
    public void Setting_off_disables_without_cooldown()
    {
        var g = new FrameskipGovernor();
        var t = Arm(g, 0);
        FrameskipChange last = FrameskipChange.None;
        t = Run(g, 1, t, setting: false, onChange: c => last = c);
        Assert.Equal(FrameskipChange.Disable, last);
        Assert.Equal(0, g.CooldownLeftMs);
        Assert.Equal(0, g.Trips + g.GuardTrips);
    }

    /// <summary>
    /// Model of vendor/pcsx_rearmed/frontend/libretro.c (FRAMESKIP_AUTO):
    /// status cb: underrun |= underrun_likely; retro_run: if counter &lt; interval, force = active &amp;&amp; underrun;
    /// on a flip (fskip_dirty): counter update, and if force: underrun = false.
    /// </summary>
    private sealed class CoreSkipModel
    {
        private const int Interval = 2;
        private bool _active, _underrun, _force;
        private int _counter;
        internal int Skipped, Rendered;
        internal void StatusCb(AudioBufferStatus s) { _active = s.Active; _underrun |= s.UnderrunLikely; }
        internal bool Run(bool flip)
        {
            if (_counter < Interval)
                _force = _active && _underrun;
            if (!flip) return false;
            var skipped = _force;
            if (_counter >= Interval || !_force) _counter = 0; else _counter++;
            if (_force) _underrun = false;
            _force = false;
            if (skipped) Skipped++; else Rendered++;
            return skipped;
        }
    }

    [Fact]
    public void Core_sticky_flag_clears_after_one_skip_per_request()
    {
        var core = new CoreSkipModel();
        core.StatusCb(new AudioBufferStatus(true, 10, true));
        for (var i = 0; i < 200; i++)
        {
            if (i > 0) core.StatusCb(new AudioBufferStatus(true, 40, false));
            core.Run(flip: i % 2 == 0);
        }
        Assert.Equal(1, core.Skipped);

        // Continuous requests: never more than Interval skips in a row.
        var c2 = new CoreSkipModel();
        var run = 0; var maxRun = 0;
        for (var i = 0; i < 200; i++)
        {
            c2.StatusCb(new AudioBufferStatus(true, 0, true));
            if (i % 2 != 0) { c2.Run(false); continue; }
            if (c2.Run(true)) { run++; maxRun = Math.Max(maxRun, run); } else run = 0;
        }
        Assert.Equal(2, maxRun);
        Assert.True(c2.Rendered > 0);
    }

    [Fact]
    public void Replay_session_954ba08b_numbers_gives_near_zero_skips()
    {
        // 954ba08b (Digimon Rumble Arena): cushion fill avg ~26.7 ms, min ~2 ms, max ~50-67 ms,
        // ~19 dry events/s, 60 runs/s, game flips every 2nd run (~28-30 real frames/s),
        // no audible underruns (audio was good). The old governor requested a skip on every run.
        var rng = new Random(954);
        var g = new FrameskipGovernor();
        var core = new CoreSkipModel();
        var t = Arm(g, 0, realEvery: 2);
        double fillSum = 0; long occSum = 0; var n = 0;
        var real = 0;
        var phase = 0;
        for (var i = 0; i < 60 * 300; i++)   // 5 minutes
        {
            t += Run16 + (rng.NextDouble() - 0.5) * 4;
            // Sawtooth like the trace: refill to ~40-60 ms, drain, brief dry (~19/s).
            phase = (phase + 1) % 3;
            var fill = phase switch
            {
                0 => 38 + rng.NextDouble() * 22,
                1 => 18 + rng.NextDouble() * 14,
                _ => 2 + rng.NextDouble() * 14,
            };
            fillSum += fill; n++;
            var s = g.Status(true, true, fill, Cap, 0, t);
            occSum += s.Occupancy;
            core.StatusCb(s);
            var flip = i % 2 == 0;
            var skipped = core.Run(flip);
            var realFrame = flip && !skipped;
            if (realFrame) real++;
            g.Update(true, true, true, realFrame, t);
        }
        Assert.InRange(fillSum / n, 24, 30);
        Assert.InRange(occSum / (double)n, 30, 40);
        Assert.True(g.UnderrunRequests <= 3, "requests=" + g.UnderrunRequests);
        Assert.True(core.Skipped <= 3, "skipped=" + core.Skipped);
        Assert.InRange(real / 300.0, 29, 31);
        Assert.True(g.CoreAuto);
        Assert.Equal(0, g.Trips + g.GuardTrips);
    }

    private static string Value(CoreOptionMap map, string key)
    {
        Assert.True(map.TryGetValuePointer(key, out var p));
        return Marshal.PtrToStringAnsi(p)!;
    }

    [Fact]
    public void CoreOptionMap_loads_disabled_and_switches_in_flight()
    {
        using var map = new CoreOptionMap();
        map.ApplyProfile(RenderProfile.Balanced);
        Assert.Equal("disabled", Value(map, "pcsx_rearmed_frameskip_type"));
        Assert.Equal(FrameskipGovernor.CoreInterval, Value(map, "pcsx_rearmed_frameskip_interval"));
        Assert.True(map.ConsumeDirty());
        Assert.False(map.ConsumeDirty());

        Assert.True(map.SetFrameskipAuto(true));
        Assert.Equal("auto", Value(map, "pcsx_rearmed_frameskip_type"));
        Assert.True(map.ConsumeDirty());
        Assert.False(map.SetFrameskipAuto(true));
        Assert.False(map.ConsumeDirty());

        var threadBefore = Value(map, "pcsx_rearmed_gpu_thread_rendering");
        map.ApplyProfile(RenderProfile.Performance);
        Assert.Equal("auto", Value(map, "pcsx_rearmed_frameskip_type"));
        Assert.Equal(threadBefore, Value(map, "pcsx_rearmed_gpu_thread_rendering"));

        Assert.True(map.SetFrameskipAuto(false));
        Assert.Equal("disabled", Value(map, "pcsx_rearmed_frameskip_type"));
        Assert.True(map.ConsumeDirty());
    }

    [Fact]
    public void Presets_never_enable_frameskip()
    {
        foreach (RenderProfile p in Enum.GetValues(typeof(RenderProfile)))
        {
            using var map = new CoreOptionMap();
            map.ApplyProfile(p);
            Assert.Equal("disabled", Value(map, "pcsx_rearmed_frameskip_type"));
        }
    }

    [Fact]
    public void Setting_is_global_with_per_game_override_and_listed_in_game()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            VideoCoreSettingsStore.Load(dir.FullName);
            Assert.True(VideoCoreSettingsStore.FrameSkipEffective);
            VideoOptionCatalog.Cycle(VideoOptionId.FrameSkip);
            Assert.False(VideoCoreSettingsStore.FrameSkipEffective);
            Assert.Equal("disabled", File.ReadAllText(Path.Combine(dir.FullName, "video-core-frameskip.txt")).Trim());
            VideoCoreSettingsStore.Load(dir.FullName);
            Assert.False(VideoCoreSettingsStore.FrameSkipGlobalAuto);
            VideoOptionCatalog.Cycle(VideoOptionId.FrameSkip);
            Assert.True(VideoCoreSettingsStore.FrameSkipEffective);

            var pause = VideoOptionCatalog.List(VideoCategory.Performance, true);
            Assert.Contains(pause, o => o.Id == VideoOptionId.FrameSkip);
            Assert.Equal(VideoOptionPolicy.Immediate, VideoOptionCatalog.Get(VideoOptionId.FrameSkip).Policy);
            Assert.NotEmpty(VideoOptionCatalog.Get(VideoOptionId.FrameSkip).Label);

            Assert.True(GameVideoProfileStore.Supported(VideoOptionId.FrameSkip));
            Assert.Contains(VideoOptionId.FrameSkip, GameVideoProfileStore.EditorOptions);

            VideoCoreSettingsStore.Reset();
            Assert.True(VideoCoreSettingsStore.FrameSkipGlobalAuto);
        }
        finally { VideoCoreSettingsStore.Load(null); dir.Delete(true); }
    }
}
