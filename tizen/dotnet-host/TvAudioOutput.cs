using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Tizen.Multimedia;

namespace PcsxTizenTv;

/// <summary>
/// Libretro S16 stereo → PCM through a small cushion. The core thread appends to an
/// AudioCushion (blocking only when it is full, which keeps emulation paced by audio);
/// a writer thread drains it into AudioPlayback. A short core overrun (heavy 3D frames)
/// is absorbed by the cushion instead of underrunning the device.
/// Added latency ≈ CushionMs at most (on top of the device buffer).
/// </summary>
internal sealed class TvAudioOutput : IDisposable
{
    internal const int CushionMs = 80;     // cap: the core blocks above this
    internal const int PrefillMs = 40;     // writer waits for this much after start/empty
    internal const int LowWaterMs = 60;    // below this the core loop skips its frame sleep
    internal const int ChunkFrames = 512;  // device write granularity (~11.6 ms @ 44.1 kHz)
    // The cushion runs dry many times per second while the 50 ms device buffer keeps playing
    // (a normal dry stretch lasts ~PrefillMs while the prefill is rebuilt). The device runs out
    // only after ~50 ms + one chunk (~62 ms), so
    // only a dry stretch longer than this is treated as an audible underrun.
    internal const int AudibleDryMs = 65;
    private const int BlockTimeoutMs = 100;

    private sealed class WriterToken { internal volatile bool Stop; }

    private readonly object _sync = new();   // AudioPlayback lifetime and device writes
    private readonly object _ring = new();   // cushion state
    private AudioPlayback? _play;
    private AudioStreamPolicy? _policy;
    private AudioCushion? _cushion;
    private byte[]? _in;
    private byte[]? _out;
    private volatile WriterToken? _writer;
    private volatile bool _paused;
    private volatile int _fillBytes;
    private long _dryStartTicks;          // writer thread: cushion went empty mid-play
    private bool _dryCounted;
    private volatile int _audibleUnderruns;
    private bool _prefilling = true;
    private int _sampleRate = 44100;
    private int _prefillBytes, _lowWaterBytes;
    private int _deviceBufferBytes;
    private bool _recoveryBlocked;
    private volatile bool _startFailureBlocked;

    internal volatile int Writes;
    internal string Note { get; private set; } = "off";

    /// <summary>PCM writer running (gameplay audio active).</summary>
    internal bool PlaybackRunning => _writer != null && !_paused && !_startFailureBlocked;
    internal int CushionFillBytes => _fillBytes;
    internal int CushionCapacityBytes { get { lock (_ring) return _cushion?.Capacity ?? 0; } }
    internal int LowWaterBytes => _lowWaterBytes;
    internal double CushionFillMs => AudioCushion.MsForBytes(_sampleRate, _fillBytes);
    /// <summary>Monotonic count of dry stretches longer than AudibleDryMs.</summary>
    internal int AudibleUnderruns => _audibleUnderruns;

    /// <summary>True while playback runs and the cushion is below its low-water mark.</summary>
    internal bool WantsMoreAudio =>
        _writer != null && !_paused && !_startFailureBlocked && _fillBytes < _lowWaterBytes;

    internal void ReleasePlayback()
    {
        lock (_sync)
            ReleasePlaybackLocked();
    }

    /// <summary>Configure a sample rate now; create PCM only when gameplay starts.</summary>
    internal void ConfigureForGame(int sampleRate)
    {
        lock (_sync)
        {
            ReleasePlaybackLocked();
            Writes = 0;
            _recoveryBlocked = false;
            _startFailureBlocked = false;
            _sampleRate = NormalizeSampleRate(sampleRate);
            lock (_ring)
            {
                _cushion = new AudioCushion(AudioCushion.BytesForMs(_sampleRate, CushionMs));
                _prefillBytes = AudioCushion.BytesForMs(_sampleRate, PrefillMs);
                _lowWaterBytes = AudioCushion.BytesForMs(_sampleRate, LowWaterMs);
                _out = new byte[ChunkFrames * AudioCushion.BytesPerFrame];
                _prefilling = true;
                _fillBytes = 0;
            }
            Note = $"pcm standby {_sampleRate}";
            PerfDiag.AudioEvent("configure", $"rate={_sampleRate} cushionMs={CushionMs} prefillMs={PrefillMs} lowWaterMs={LowWaterMs} chunkFrames={ChunkFrames}");
        }
    }

    internal void EnsureRunning()
    {
        lock (_sync)
        {
            if (_play == null)
                _startFailureBlocked = !TryStartLocked(_sampleRate);
            else
                ResumeLocked();
        }
    }

    private bool TryStartLocked(int sampleRate)
    {
        if (_play != null)
            return true;

        _sampleRate = NormalizeSampleRate(sampleRate);
        try
        {
            _policy = new AudioStreamPolicy(AudioStreamType.Media);
            _play = new AudioPlayback(_sampleRate, AudioChannel.Stereo, AudioSampleType.S16Le);
            _play.ApplyStreamPolicy(_policy);
            _play.Prepare();
            _play.Resume();
            try { _deviceBufferBytes = _play.GetBufferSize(); } catch { _deviceBufferBytes = -1; }
            _paused = false;
            _startFailureBlocked = false;
            Note = $"pcm {_sampleRate}";
            HostDiag.Note("audio " + Note + $" buf={_deviceBufferBytes}B cushion={CushionMs}ms");
            PerfDiag.AudioEvent("start", $"rate={_sampleRate} deviceBufferBytes={_deviceBufferBytes} deviceBufferMs={AudioCushion.MsForBytes(_sampleRate, Math.Max(0, _deviceBufferBytes)):F1} cushionMs={CushionMs} prefillMs={PrefillMs}");
            StartWriterLocked();
            return true;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("audio", ex);
            PerfDiag.AudioEvent("start_fail", ex.GetType().Name);
            ReleasePlaybackLocked();
            _startFailureBlocked = true;
            Note = ex.GetType().Name;
            return false;
        }
    }

    private void StartWriterLocked()
    {
        if (_writer != null) return;
        lock (_ring)
        {
            _cushion ??= new AudioCushion(AudioCushion.BytesForMs(_sampleRate, CushionMs));
            _out ??= new byte[ChunkFrames * AudioCushion.BytesPerFrame];
            if (_prefillBytes == 0) _prefillBytes = AudioCushion.BytesForMs(_sampleRate, PrefillMs);
            if (_lowWaterBytes == 0) _lowWaterBytes = AudioCushion.BytesForMs(_sampleRate, LowWaterMs);
            _prefilling = true;
        }
        var token = new WriterToken();
        _writer = token;
        new Thread(() => WriterLoop(token)) { IsBackground = true, Name = "pcm-writer" }.Start();
    }

    /// <summary>Core thread: queue one libretro audio batch.</summary>
    internal int WriteStereoS16(IntPtr src, int frames)
    {
        if (src == IntPtr.Zero || frames <= 0)
            return frames > 0 ? frames : 0;

        // Device.Write may block for a whole PCM chunk under _sync. Only
        // startup needs that lock. Never enqueue into a replacement session.
        var writer = _writer;
        if (writer == null)
        {
            lock (_sync)
            {
                if (_startFailureBlocked || !TryStartLocked(_sampleRate))
                    return frames;
                writer = _writer;
            }
        }

        var diagT0 = PadInputTrace.Enabled ? Stopwatch.GetTimestamp() : 0;
        var bytes = frames * AudioCushion.BytesPerFrame;
        lock (_ring)
        {
            var cushion = _cushion;
            if (writer == null || writer.Stop || writer != _writer || cushion == null || _paused)
                return frames;
            if (_in == null || _in.Length < bytes)
                _in = new byte[bytes];
            Marshal.Copy(src, _in, 0, bytes);
            var offset = 0;
            if (bytes > cushion.Capacity)
            {
                offset = bytes - cushion.Capacity;
                bytes = cushion.Capacity;
            }

            // Full cushion: wait for the writer, like the old synchronous Write did.
            var waitStart = Stopwatch.GetTimestamp();
            while (cushion.Free < bytes && !_paused && _writer != null)
            {
                Monitor.Wait(_ring, 20);
                if (writer.Stop || writer != _writer || _paused) return frames;
                if ((Stopwatch.GetTimestamp() - waitStart) * 1000 / Stopwatch.Frequency >= BlockTimeoutMs)
                    break;
            }
            if (cushion.Free < bytes)
            {
                var dropped = cushion.DropOldest(bytes - cushion.Free);
                PerfDiag.CushionOverflow(dropped);
            }
            cushion.Write(_in.AsSpan(offset, bytes));
            _fillBytes = cushion.Count;
            Monitor.PulseAll(_ring);
        }
        Interlocked.Increment(ref Writes);
        if (diagT0 != 0)
            PerfDiag.AudioWrite(diagT0, frames, true);
        return frames;
    }

    private void WriterLoop(WriterToken token)
    {
        byte[]? partial = null;
        while (!token.Stop)
        {
            byte[]? chunk = null;
            lock (_ring)
            {
                var cushion = _cushion;
                var outBuf = _out;
                if (token.Stop || token != _writer) return;
                if (_paused || cushion == null || outBuf == null)
                {
                    _dryStartTicks = 0;
                    Monitor.Wait(_ring, 20);
                    continue;
                }
                if (_prefilling)
                {
                    if (cushion.Count < _prefillBytes)
                    {
                        if (_dryStartTicks != 0 && !_dryCounted && DryMs() >= AudibleDryMs)
                        {
                            _dryCounted = true;
                            _audibleUnderruns++;
                        }
                        Monitor.Wait(_ring, 5);
                        continue;
                    }
                    _prefilling = false;
                    if (_dryStartTicks != 0)
                    {
                        PerfDiag.CushionDry(DryMs(), _dryCounted);
                        _dryStartTicks = 0;
                    }
                }
                if (cushion.Count == 0)
                {
                    // Cushion ran dry: the core fell behind real time. Rebuild the prefill.
                    _prefilling = true;
                    if (_dryStartTicks == 0)
                    {
                        _dryStartTicks = Stopwatch.GetTimestamp();
                        _dryCounted = false;
                    }
                    PerfDiag.CushionUnderrun();
                    continue;
                }
                PerfDiag.CushionFill(cushion.Count);
                if (cushion.Count >= outBuf.Length)
                {
                    cushion.Read(outBuf);
                    chunk = outBuf;
                }
                else
                {
                    var n = cushion.Count - cushion.Count % AudioCushion.BytesPerFrame;
                    if (partial == null || partial.Length != n) partial = new byte[n];
                    cushion.Read(partial);
                    chunk = partial;
                    PerfDiag.CushionPartial();
                }
                _fillBytes = cushion.Count;
                Monitor.PulseAll(_ring);
            }

            lock (_sync)
            {
                if (token.Stop || _play == null || _paused)
                    continue;
                var t0 = PadInputTrace.Enabled ? Stopwatch.GetTimestamp() : 0;
                try
                {
                    _play.Write(chunk!);
                    _recoveryBlocked = false;
                }
                catch (Exception ex)
                {
                    Note = ex.GetType().Name;
                    HostDiag.Fail("audio-write", ex);
                    PerfDiag.AudioWrite(t0 != 0 ? t0 : Stopwatch.GetTimestamp(), chunk!.Length / AudioCushion.BytesPerFrame, false);
                    if (!_recoveryBlocked)
                        RecoverDeviceLocked();
                }
                if (t0 != 0)
                    PerfDiag.DeviceWrite(t0);
            }
        }
    }

    private double DryMs() => (Stopwatch.GetTimestamp() - _dryStartTicks) * 1000.0 / Stopwatch.Frequency;

    internal void Pause()
    {
        lock (_sync)
        {
            _paused = true;
            try { _play?.Pause(); } catch { /* já parado */ }
        }
        lock (_ring) Monitor.PulseAll(_ring);
    }

    internal void Resume()
    {
        lock (_sync)
            ResumeLocked();
    }

    public void Dispose() => ReleasePlayback();

    private void ResumeLocked()
    {
        _recoveryBlocked = false;
        _startFailureBlocked = false;
        try { _play?.Resume(); } catch { /* já a tocar */ }
        _paused = false;
        lock (_ring) Monitor.PulseAll(_ring);
    }

    private void RecoverDeviceLocked()
    {
        _recoveryBlocked = true;
        PerfDiag.AudioEvent("recover_begin", Note);
        try
        {
            try { _play?.Pause(); } catch { /* ok */ }
            try { _play?.Unprepare(); } catch { /* ok */ }
            try { _play?.Dispose(); } catch { /* ok */ }
            _play = null;
            try { _policy?.Dispose(); } catch { /* ok */ }
            _policy = null;
            _policy = new AudioStreamPolicy(AudioStreamType.Media);
            _play = new AudioPlayback(_sampleRate, AudioChannel.Stereo, AudioSampleType.S16Le);
            _play.ApplyStreamPolicy(_policy);
            _play.Prepare();
            _play.Resume();
            Note = $"pcm {_sampleRate}";
            PerfDiag.AudioEvent("recover_ok", Note);
        }
        catch (Exception ex)
        {
            Note = ex.GetType().Name;
            PerfDiag.AudioEvent("recover_fail", Note);
            HostDiag.Fail("audio-write-recovery", ex);
            _startFailureBlocked = true;
            StopWriterLocked();
            try { _play?.Dispose(); } catch { /* ok */ }
            _play = null;
        }
    }

    private void StopWriterLocked()
    {
        var w = _writer;
        _writer = null;
        if (w != null) w.Stop = true;
        lock (_ring)
        {
            _cushion?.Clear();
            _fillBytes = 0;
            _prefilling = true;
            _dryStartTicks = 0;
            Monitor.PulseAll(_ring);
        }
    }

    private void ReleasePlaybackLocked()
    {
        StopWriterLocked();
        try { _play?.Pause(); } catch { /* já parado */ }
        try { _play?.Unprepare(); } catch { /* ok */ }
        try { _play?.Dispose(); } catch { /* já encerrado */ }
        _play = null;
        try { _policy?.Dispose(); } catch { /* já encerrada */ }
        _policy = null;
        Note = "off";
    }

    private static int NormalizeSampleRate(int sampleRate) =>
        sampleRate is >= 8000 and <= 192000 ? sampleRate : 44100;
}
