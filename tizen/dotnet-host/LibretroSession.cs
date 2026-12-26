using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PcsxTizenTv;

/// <summary>PCSX libretro on a single dedicated native thread (init + run).</summary>
internal sealed class LibretroSession : IDisposable
{
    private const uint EnvGetCanDupe = 3;
    private const uint EnvGetSystemDirectory = 9;
    private const uint EnvSetPixelFormat = 10;
    private const uint EnvGetVariable = 15;
    private const uint EnvGetVariableUpdate = 17;
    private const uint EnvSetSystemAvInfo = 32;
    private const uint EnvSetGeometry = 37;
    private const uint EnvGetLogInterface = 27;
    private const uint EnvGetContentDirectory = 30;
    private const uint EnvGetSaveDirectory = 31;
    private const uint EnvGetMessageInterfaceVersion = 59;
    private const uint EnvSetAudioBufferStatusCallback = 62;
    private const uint EnvSetMinimumAudioLatency = 63;
    private const uint EnvMask = 0xFFFF;

    private IntPtr _handle;
    private Thread? _coreThread;
    private volatile bool _stopRequested;
    private volatile bool _unloadRequested;
    private volatile bool _runLoopEnabled;
    private volatile CorePhase _phase = CorePhase.Waiting;
    private readonly ManualResetEventSlim _loadSignal = new(false);
    private readonly object _loadLock = new();
    private string? _pendingLoadPath;

    private string _gamesDir = "";
    private IntPtr _systemDirCStr = IntPtr.Zero;
    private IntPtr _saveDirCStr = IntPtr.Zero;
    private IntPtr _contentDirCStr = IntPtr.Zero;
    private IntPtr _hleBiosCStr = IntPtr.Zero;
    private IntPtr _gamePathCStr = IntPtr.Zero;

    private RetroEnvironmentFn? _environment;
    private RetroVideoRefreshFn? _videoRefresh;
    private RetroAudioSampleBatchFn? _audioBatch;
    private RetroInputPollFn? _inputPoll;
    private RetroInputStateFn? _inputState;

    private RetroSetEnvironmentFn? _setEnvironment;
    private RetroSetVideoRefreshFn? _setVideoRefresh;
    private RetroSetAudioSampleBatchFn? _setAudioSampleBatch;
    private RetroSetInputPollFn? _setInputPoll;
    private RetroSetInputStateFn? _setInputState;
    private RetroInitFn? _retroInit;
    private RetroDeinitFn? _retroDeinit;
    private RetroRunFn? _retroRun;
    private RetroSetControllerFn? _setController;
    private bool _analogOne, _analogTwo;
    private RetroLoadGameFn? _retroLoadGame;
    private RetroUnloadGameFn? _retroUnloadGame;
    private RetroSerializeSizeFn? _serializeSize;
    private RetroSerializeFn? _serialize;
    private RetroUnserializeFn? _unserialize;
    private RetroGetSystemInfoFn? _getSystemInfo;
    private RetroGetSystemAvInfoFn? _getSystemAvInfo;

    private readonly object _stateJobLock = new();
    private StateJobKind _stateJobKind = StateJobKind.None;
    private string? _stateJobPath;
    private byte[]? _stateJobPayload;
    private bool _stateJobDone;
    private bool _stateJobOk;
    private string _stateJobNote = "";
    private readonly TvAudioOutput _audio = new();
    private readonly CoreOptionMap _coreOptions = new();
    private readonly FrameskipGovernor _frameskip = new();
    private RetroAudioBufferStatusCallback? _audioBufferStatus; // core thread only
    private int _realFramesThisRun, _nullFramesThisRun;        // core thread only

    internal volatile int FrameCount;
    internal volatile int VideoCallbacks;
    internal volatile int RunTicks;
    internal volatile uint LastWidth;
    internal volatile uint LastHeight;
    internal volatile int PixelFormat = -1;
    private volatile float _contentAspect = 4f / 3f;
    private double _contentFps = 59.826;
    private int _sampleRate = 44100;
    internal float ContentAspect => _contentAspect;
    internal double ContentFps => Volatile.Read(ref _contentFps);
    internal readonly VideoFrameBuffer Video = new();
    internal string CoreInfo { get; private set; } = "?";
    internal string LastError { get; private set; } = "";
    internal string GameNote { get; private set; } = "";

    internal CorePhase Phase => _phase;
    internal bool IsInitialized => _phase is CorePhase.Ready or CorePhase.Running or CorePhase.WaitingForRom;
    internal bool IsRunning => _phase == CorePhase.Running;
    internal bool HasLoadedGame { get; private set; }
    internal volatile bool LoadPending;
    private volatile bool _emulationPaused;
    /// <summary>When true, core thread skips retro_run (pause menu / app background).</summary>
    private volatile bool _retroRunFrozen;
    private string _loadedGamePath = "";

    internal string LoadedGamePath => _loadedGamePath;
    internal bool EmulationPaused => _emulationPaused;

    /// <summary>Uma vez após retro_init (OK ou Failed) — UI não depende só do timer NUI.</summary>
    internal event Action? CoreReadyForLibrary;
    private int _libraryReadyFired;

    internal IReadOnlyList<GameEntry> ListGames() => GameLibrary.Scan(_gamesDir);

    internal void ApplyRenderProfile(RenderProfile profile) => _coreOptions.ApplyProfile(profile);

    /// <param name="freezeRun">Skip retro_run while paused (menu / lifecycle). False keeps the loop warm for video frames.</param>
    internal void SetEmulationPaused(bool paused, bool freezeRun = true)
    {
        if (paused)
        {
            _emulationPaused = true;
            _retroRunFrozen = freezeRun;
            _audio.Pause();
        }
        else
        {
            _audio.EnsureRunning();
            _emulationPaused = false;
            _retroRunFrozen = false;
        }
    }

    internal void UnpauseGameplay()
    {
        _audio.EnsureRunning();
        _emulationPaused = false;
        _retroRunFrozen = false;
    }

    internal void PrepareDirectories(string systemDir, string saveDir, string gamesDir)
    {
        Directory.CreateDirectory(systemDir);
        Directory.CreateDirectory(saveDir);
        try { Directory.CreateDirectory(Path.Combine(saveDir, "memcards")); } catch { /* opcional */ }
        Directory.CreateDirectory(gamesDir);
        _gamesDir = gamesDir;
        FreeCString(_systemDirCStr);
        FreeCString(_saveDirCStr);
        FreeCString(_contentDirCStr);
        _systemDirCStr = NativeCore.AllocCString(systemDir);
        _saveDirCStr = NativeCore.AllocCString(saveDir);
        _contentDirCStr = NativeCore.AllocCString(gamesDir);
        if (_hleBiosCStr == IntPtr.Zero)
            _hleBiosCStr = NativeCore.AllocCString("HLE");
        _coreOptions.ApplyProfile(RenderProfileStore.Current);
        HostDiag.Note($"dirs ok games={gamesDir}");
    }

    internal void Start(bool enableRunLoopAfterInit)
    {
        if (_coreThread != null)
            return;

        _runLoopEnabled = enableRunLoopAfterInit;
        _stopRequested = false;
        _phase = CorePhase.Dlopen;
        _coreThread = new Thread(CoreThreadMain)
        {
            Name = "pcsx-libretro",
            IsBackground = true,
        };
        _coreThread.Start();
    }

    internal void RequestStop()
    {
        _stopRequested = true;
        try
        {
            _coreThread?.Join(TimeSpan.FromSeconds(8));
        }
        catch (Exception ex)
        {
            HostDiag.Fail("join-core", ex);
        }
        finally
        {
            _coreThread = null;
        }
    }

    internal bool NeedsRestart =>
        _coreThread == null && _phase is CorePhase.Stopped or CorePhase.Failed;

    public void Dispose() => RequestStop();

    internal string StatusLine() => _phase switch
    {
        CorePhase.Waiting => "aguardando",
        CorePhase.Dlopen => "dlopen PCSX…",
        CorePhase.Wiring => "callbacks libretro…",
        CorePhase.Initializing => "retro_init… (nao fechar)",
        CorePhase.Ready => $"pronto — {CoreInfo}",
        CorePhase.WaitingForRom => $"init OK — aguarda ROM",
        CorePhase.Running => $"correndo — {CoreInfo}",
        CorePhase.Failed => "falhou: " + LastError,
        CorePhase.Stopped => "parado",
        _ => _phase.ToString(),
    };

    private void CoreThreadMain()
    {
        try
        {
            _handle = NativeCore.OpenHandle(NativeCore.CoreSoname, "pcsx");
            if (_handle == IntPtr.Zero)
            {
                Fail("PCSX dlopen");
                return;
            }

            _phase = CorePhase.Wiring;
            if (!BindSymbols())
            {
                Fail(LastError);
                NativeCore.CloseHandle(_handle, "pcsx");
                _handle = IntPtr.Zero;
                return;
            }

            WireCallbacks();
            _phase = CorePhase.Initializing;
            HostDiag.Note("retro_init begin (core thread)");
            _retroInit!();
            HostDiag.Note("retro_init ok");

            if (!_runLoopEnabled || _stopRequested)
            {
                _phase = CorePhase.Ready;
                FireLibraryReadyOnce();
                return;
            }

            while (!_stopRequested)
            {
                _unloadRequested = false;
                _phase = CorePhase.WaitingForRom;
                FireLibraryReadyOnce();
                GameNote = "escolha um jogo";
                HostDiag.Note("aguarda selecao de ROM");
                while (!_stopRequested && !HasLoadedGame)
                {
                    if (!_loadSignal.Wait(300))
                        continue;
                    _loadSignal.Reset();
                    string? path;
                    lock (_loadLock)
                        path = _pendingLoadPath;
                    if (string.IsNullOrEmpty(path))
                        continue;
                    if (LoadGameAtPath(path))
                        break;
                    _phase = CorePhase.WaitingForRom;
                }

                if (_stopRequested || !HasLoadedGame)
                    break;

                _emulationPaused = true;
                _retroRunFrozen = false;
                // Configure per-game timing now, but create AudioPlayback only on gameplay
                // unpause so the empty video-warmup period cannot leave an idle PCM stream.
                _sampleRate = ReadSampleRate();
                _audio.ConfigureForGame(_sampleRate);
                _phase = CorePhase.Running;
                HostDiag.Note("retro_run loop (warmup, sem som)");
                if (TryReadAvInfo(out var initialAv))
                    ApplyAvInfo(initialAv, updateTiming: true);
                while (!_stopRequested && !_unloadRequested)
                {
                    if (_retroRunFrozen)
                    {
                        _frameskip.ResetUnderrunState();
                        TryProcessStateJob();
                        Thread.Sleep(16);
                        continue;
                    }

                    var ff = FastForwardStore.Multiplier;
                    var frameMs = 1000.0 / ContentFps / Math.Max(1, ff);

                    var gameplay = !_emulationPaused && ff <= 1;
                    PublishAudioBufferStatus(gameplay);
                    _realFramesThisRun = _nullFramesThisRun = 0;

                    var t0 = Stopwatch.GetTimestamp();
                    PerfDiag.RunBegin();
                    Interlocked.Increment(ref RunTicks);
                    _retroRun!();
                    var elapsedMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    PerfDiag.RunEnd(t0, frameMs);
                    PerfDiag.VideoFrames(_realFramesThisRun, _nullFramesThisRun, _frameskip.CoreAuto);
                    UpdateFrameskip(gameplay);
                    // Audio cushion below its low-water mark: the core is behind real time, so skip
                    // the frame sleep and let it catch up (the cushion cap still blocks it when full).
                    if (_audio.WantsMoreAudio)
                        PerfDiag.SleepSkipped();
                    else
                        Thread.Sleep(FramePacing.SleepMilliseconds(frameMs, elapsedMs));
                }

                if (_stopRequested)
                    break;

                if (_unloadRequested)
                    UnloadCurrentGame();
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("core-thread", ex);
            Fail(ex.Message);
        }
        finally
        {
            _audioBufferStatus = null;
            _audio.Dispose();
            TeardownNative();
            _phase = CorePhase.Stopped;
        }
    }

    private static double NowMs() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    /// <summary>Before retro_run: feed the core's auto frameskip from the audio cushion.</summary>
    private void PublishAudioBufferStatus(bool gameplay)
    {
        var report = _audioBufferStatus;
        if (report == null)
            return;
        var status = _frameskip.Status(gameplay, _audio.PlaybackRunning, _audio.CushionFillMs,
            TvAudioOutput.CushionMs, _audio.AudibleUnderruns, NowMs());
        try
        {
            report(status.Active, status.Occupancy, status.UnderrunLikely);
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("audio-buff-status", ex);
        }
        PerfDiag.FrameskipStatus(status.Active, status.Occupancy, status.UnderrunLikely);
    }

    /// <summary>After retro_run: enable/disable core frameskip (never before real frames; watchdog).</summary>
    private void UpdateFrameskip(bool gameplay)
    {
        bool settingOn;
        try { settingOn = VideoCoreSettingsStore.FrameSkipEffective; }
        catch { settingOn = false; }
        var change = _frameskip.Update(settingOn, gameplay, _audio.PlaybackRunning, _realFramesThisRun > 0, NowMs());
        if (change == FrameskipChange.None)
            return;
        _coreOptions.SetFrameskipAuto(_frameskip.CoreAuto);
        var detail = $"{change} auto={(_frameskip.CoreAuto ? 1 : 0)} trips={_frameskip.Trips} guardTrips={_frameskip.GuardTrips} baselineFps={_frameskip.BaselineFps:F1} windowFps={_frameskip.LastWindowFps:F1} cooldownMs={_frameskip.CooldownLeftMs:F0} requests={_frameskip.UnderrunRequests}";
        HostDiag.Note("frameskip " + detail);
        PerfDiag.FrameskipEvent(change, detail);
    }

    private void ResetFrameskip()
    {
        _frameskip.Reset();
        _audioBufferStatus = null;
        _coreOptions.SetFrameskipAuto(false);
    }

    private bool BindSymbols()
    {
        _setEnvironment = NativeCore.GetCoreFn<RetroSetEnvironmentFn>(_handle, "retro_set_environment");
        _setVideoRefresh = NativeCore.GetCoreFn<RetroSetVideoRefreshFn>(_handle, "retro_set_video_refresh");
        _setAudioSampleBatch = NativeCore.GetCoreFn<RetroSetAudioSampleBatchFn>(_handle, "retro_set_audio_sample_batch");
        _setInputPoll = NativeCore.GetCoreFn<RetroSetInputPollFn>(_handle, "retro_set_input_poll");
        _setInputState = NativeCore.GetCoreFn<RetroSetInputStateFn>(_handle, "retro_set_input_state");
        _retroInit = NativeCore.GetCoreFn<RetroInitFn>(_handle, "retro_init");
        _retroDeinit = NativeCore.GetCoreFn<RetroDeinitFn>(_handle, "retro_deinit");
        _retroRun = NativeCore.GetCoreFn<RetroRunFn>(_handle, "retro_run");
        _setController = NativeCore.GetCoreFn<RetroSetControllerFn>(_handle, "retro_set_controller_port_device");
        _retroLoadGame = NativeCore.GetCoreFn<RetroLoadGameFn>(_handle, "retro_load_game");
        _retroUnloadGame = NativeCore.GetCoreFn<RetroUnloadGameFn>(_handle, "retro_unload_game");
        _serializeSize = NativeCore.GetCoreFn<RetroSerializeSizeFn>(_handle, "retro_serialize_size");
        _serialize = NativeCore.GetCoreFn<RetroSerializeFn>(_handle, "retro_serialize");
        _unserialize = NativeCore.GetCoreFn<RetroUnserializeFn>(_handle, "retro_unserialize");
        _getSystemInfo = NativeCore.GetCoreFn<RetroGetSystemInfoFn>(_handle, "retro_get_system_info");
        _getSystemAvInfo = NativeCore.GetCoreFn<RetroGetSystemAvInfoFn>(_handle, "retro_get_system_av_info");

        if (_setEnvironment == null || _retroInit == null || _retroDeinit == null || _retroRun == null)
        {
            LastError = "faltam simbolos libretro";
            return false;
        }

        if (_getSystemInfo != null)
        {
            var info = new RetroSystemInfoNative();
            _getSystemInfo(ref info);
            CoreInfo = $"{NativeCore.PtrToStringAnsi(info.library_name)} {NativeCore.PtrToStringAnsi(info.library_version)}".Trim();
        }

        return true;
    }

    internal bool RequestLoadGame(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        lock (_loadLock)
            _pendingLoadPath = path;
        LoadPending = true;

        if (_phase == CorePhase.Running)
        {
            _unloadRequested = true;
            GameNote = "a trocar de jogo…";
            HostDiag.Note("troca de jogo " + Path.GetFileName(path));
            return true;
        }

        if (_phase is not (CorePhase.WaitingForRom or CorePhase.Ready))
            return false;

        _loadSignal.Set();
        return true;
    }

    internal bool RequestReturnToLibrary()
    {
        if (_phase != CorePhase.Running)
            return false;
        _unloadRequested = true;
        GameNote = "voltar biblioteca";
        HostDiag.Note("pedido unload");
        return true;
    }

    internal bool SupportsSaveState =>
        _serializeSize != null && _serialize != null && _unserialize != null;

    internal bool TrySaveStateFile(string filePath, TimeSpan timeout)
    {
        if (!SupportsSaveState || _phase != CorePhase.Running || !HasLoadedGame)
            return false;
        if (string.IsNullOrWhiteSpace(filePath))
            return false;
        return RunStateJob(StateJobKind.SaveFile, filePath, null, timeout, out _);
    }

    internal bool TryLoadStateFile(string filePath, TimeSpan timeout, out string? note)
    {
        note = null;
        if (!SupportsSaveState || _phase != CorePhase.Running || !HasLoadedGame)
            return false;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;
        byte[] payload;
        try
        {
            payload = File.ReadAllBytes(filePath);
        }
        catch (Exception ex)
        {
            note = ex.Message;
            return false;
        }

        return RunStateJob(StateJobKind.LoadBytes, filePath, payload, timeout, out note);
    }

    private bool RunStateJob(StateJobKind kind, string path, byte[]? payload, TimeSpan timeout, out string? note)
    {
        note = null;
        lock (_stateJobLock)
        {
            if (_stateJobKind != StateJobKind.None)
            {
                note = "ocupado";
                return false;
            }

            _stateJobKind = kind;
            _stateJobPath = path;
            _stateJobPayload = payload;
            _stateJobDone = false;
            _stateJobOk = false;
            _stateJobNote = "";
        }

        var deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < deadline)
        {
            lock (_stateJobLock)
            {
                if (_stateJobDone)
                {
                    note = string.IsNullOrEmpty(_stateJobNote) ? null : _stateJobNote;
                    return _stateJobOk;
                }
            }

            Thread.Sleep(16);
        }

        lock (_stateJobLock)
            _stateJobKind = StateJobKind.None;
        note = "timeout";
        return false;
    }

    private void TryProcessStateJob()
    {
        StateJobKind kind;
        string? path;
        byte[]? payload;
        lock (_stateJobLock)
        {
            kind = _stateJobKind;
            if (kind == StateJobKind.None)
                return;
            path = _stateJobPath;
            payload = _stateJobPayload;
        }

        var ok = false;
        var note = "";
        try
        {
            if (_serializeSize == null || _serialize == null || _unserialize == null)
                note = "sem serialize";
            else if (kind == StateJobKind.SaveFile && path != null)
                ok = SerializeToFile(path);
            else if (kind == StateJobKind.LoadBytes && payload != null)
                ok = UnserializeFromBuffer(payload, out note);
            else
                note = "job invalido";
        }
        catch (Exception ex)
        {
            HostDiag.Fail("savestate", ex);
            note = ex.Message;
        }

        lock (_stateJobLock)
        {
            _stateJobKind = StateJobKind.None;
            _stateJobPath = null;
            _stateJobPayload = null;
            _stateJobDone = true;
            _stateJobOk = ok;
            _stateJobNote = note;
        }
    }

    private bool SerializeToFile(string filePath)
    {
        var sizeU = _serializeSize!.Invoke().ToUInt64();
        if (sizeU == 0 || sizeU > 96 * 1024 * 1024)
            return false;
        var size = (int)sizeU;

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var buffer = new byte[size];
        var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            if (!_serialize!(pin.AddrOfPinnedObject(), (UIntPtr)size))
                return false;
        }
        finally
        {
            pin.Free();
        }

        File.WriteAllBytes(filePath, buffer);
        HostDiag.Note($"savestate {size / 1024} KiB");
        return true;
    }

    private bool UnserializeFromBuffer(byte[] payload, out string note)
    {
        note = "";
        var sizeU = _serializeSize!.Invoke().ToUInt64();
        if (sizeU == 0 || payload.Length < (int)sizeU)
        {
            note = "ficheiro invalido";
            return false;
        }

        var pin = GCHandle.Alloc(payload, GCHandleType.Pinned);
        bool ok;
        try
        {
            ok = _unserialize!(pin.AddrOfPinnedObject(), (UIntPtr)payload.Length);
        }
        finally
        {
            pin.Free();
        }

        if (!ok)
            note = "core rejeitou o save";
        else
            HostDiag.Note("savestate carregado");
        return ok;
    }

    private void UnloadCurrentGame()
    {
        _unloadRequested = false;
        try
        {
            _audio.ReleasePlayback();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("audio-unload", ex);
        }

        if (_retroUnloadGame != null)
        {
            try
            {
                HostDiag.Note("retro_unload_game");
                _retroUnloadGame();
            }
            catch (Exception ex)
            {
                HostDiag.Fail("retro_unload_game", ex);
            }
        }

        HasLoadedGame = false;
        ResetFrameskip();
        _loadedGamePath = "";
        _emulationPaused = false;
        _retroRunFrozen = false;
        FrameCount = 0;
        Video.Clear();
        FreeCString(_gamePathCStr);
        _gamePathCStr = IntPtr.Zero;

        var loadNext = false;
        lock (_loadLock)
        {
            loadNext = LoadPending && !string.IsNullOrEmpty(_pendingLoadPath);
            if (!loadNext)
                _pendingLoadPath = null;
        }

        if (loadNext)
        {
            GameNote = "a carregar…";
            HostDiag.Note("unload ok — load seguinte");
            _loadSignal.Set();
        }
        else
        {
            GameNote = "escolha um jogo";
            LoadPending = false;
            HostDiag.Note("unload ok");
        }
    }

    private bool LoadGameAtPath(string pick)
    {
        if (_retroLoadGame == null)
        {
            GameNote = "sem retro_load_game";
            LoadPending = false;
            return false;
        }

        // Every game loads with core frameskip disabled (FrameskipGovernor enables it later).
        ResetFrameskip();
        // Start a fresh presentation generation before the core can emit frames.
        Video.Clear();
        _contentAspect = 4f / 3f;
        Video.SetAspect(_contentAspect);
        Volatile.Write(ref _contentFps, 59.826);
        FreeCString(_gamePathCStr);
        _gamePathCStr = NativeCore.AllocCString(pick);
        var info = new RetroGameInfoNative
        {
            path = _gamePathCStr,
            data = IntPtr.Zero,
            size = UIntPtr.Zero,
            meta = IntPtr.Zero,
        };

        HostDiag.Note("retro_load_game " + Path.GetFileName(pick));
        var ok = false;
        try
        {
            ok = _retroLoadGame(ref info);
        }
        catch (Exception ex)
        {
            HostDiag.Fail("retro_load_game", ex);
            GameNote = ex.Message;
            LoadPending = false;
            return false;
        }

        if (!ok)
        {
            GameNote = "load falhou: " + Path.GetFileName(pick);
            HostDiag.Note(GameNote);
            LoadPending = false;
            return false;
        }

        // PCSX resets all ports to STANDARD inside retro_load_game, so configure
        // the ports here on the core thread, before its first retro_run.
        _analogOne = ConfigureController(0);
        _analogTwo = ConfigureController(1);
        HasLoadedGame = true;
        LoadPending = false;
        GameNote = Path.GetFileName(pick) ?? pick;
        HostDiag.Note("retro_load_game ok");
        _loadedGamePath = pick;
        PerfDiag.GameStart(pick, ReadSampleRate(), ContentFps);
        return true;
    }

    private void WireCallbacks()
    {
        _environment = OnEnvironment;
        _videoRefresh = OnVideoRefresh;
        _audioBatch = OnAudioBatch;
        _inputPoll = OnInputPoll;
        _inputState = OnInputState;

        _setEnvironment!(_environment);
        _setVideoRefresh?.Invoke(_videoRefresh);
        _setAudioSampleBatch?.Invoke(_audioBatch);
        _setInputPoll?.Invoke(_inputPoll);
        _setInputState?.Invoke(_inputState);
    }

    private void TeardownNative()
    {
        if (_retroDeinit != null)
        {
            try
            {
                HostDiag.Note("retro_deinit begin");
                _retroDeinit();
                HostDiag.Note("retro_deinit ok");
            }
            catch (Exception ex)
            {
                HostDiag.Fail("retro_deinit", ex);
            }
        }

        if (_handle != IntPtr.Zero)
        {
            NativeCore.CloseHandle(_handle, "pcsx");
            _handle = IntPtr.Zero;
        }

        FreeCString(_gamePathCStr);
        _gamePathCStr = IntPtr.Zero;
        _coreOptions.Dispose();
    }

    private void Fail(string msg)
    {
        LastError = msg;
        _phase = CorePhase.Failed;
        HostDiag.Note("FAIL " + msg);
        FireLibraryReadyOnce();
    }

    private void FireLibraryReadyOnce()
    {
        if (Interlocked.Exchange(ref _libraryReadyFired, 1) != 0)
            return;
        try { CoreReadyForLibrary?.Invoke(); }
        catch (Exception ex) { HostDiag.FailOnce("core-ready-signal", ex); }
    }

    private static void FreeCString(IntPtr p)
    {
        if (p == IntPtr.Zero)
            return;
        Marshal.FreeHGlobal(p);
    }

    private bool OnEnvironment(uint cmd, IntPtr data)
    {
        var id = cmd & EnvMask;
        try
        {
            switch (id)
            {
                case EnvGetCanDupe:
                    if (data != IntPtr.Zero)
                        Marshal.WriteByte(data, 1);
                    return true;

                case EnvGetSystemDirectory:
                    if (data != IntPtr.Zero && _systemDirCStr != IntPtr.Zero)
                    {
                        Marshal.WriteIntPtr(data, _systemDirCStr);
                        return true;
                    }
                    return false;

                case EnvGetSaveDirectory:
                    if (data != IntPtr.Zero && _saveDirCStr != IntPtr.Zero)
                    {
                        Marshal.WriteIntPtr(data, _saveDirCStr);
                        return true;
                    }
                    return false;

                case EnvGetContentDirectory:
                    if (data != IntPtr.Zero && _contentDirCStr != IntPtr.Zero)
                    {
                        Marshal.WriteIntPtr(data, _contentDirCStr);
                        return true;
                    }
                    return false;

                case EnvSetPixelFormat:
                    if (data == IntPtr.Zero) return false;
                    var format = Marshal.ReadInt32(data);
                    if (format is < 0 or > 2) return false;
                    PixelFormat = format;
                    return true;

                case EnvSetGeometry:
                    if (data == IntPtr.Zero)
                        return false;
                    ApplyGeometry(Marshal.PtrToStructure<RetroGameGeometry>(data));
                    return true;

                case EnvSetSystemAvInfo:
                    if (data == IntPtr.Zero)
                        return false;
                    ApplyAvInfo(Marshal.PtrToStructure<RetroSystemAvInfo>(data), updateTiming: true);
                    return true;

                case EnvGetVariable:
                    return HandleGetVariable(data);

                case EnvGetVariableUpdate:
                    if (data != IntPtr.Zero)
                        Marshal.WriteByte(data, _coreOptions.ConsumeDirty() ? (byte)1 : (byte)0);
                    return true;

                case EnvGetLogInterface:
                    // Never expose a C# log callback — varargs ABI mismatch crashes the process.
                    return false;

                case EnvGetMessageInterfaceVersion:
                    if (data != IntPtr.Zero)
                        Marshal.WriteInt32(data, 0);
                    return true;

                case 11:
                case 35:
                case 51: // GET_INPUT_BITMASKS — PCSX usa máscara se true
                case 52:
                    return true;

                case 45:
                    return false;

                case EnvSetAudioBufferStatusCallback:
                    // Registered by the core only while pcsx_rearmed_frameskip_type != disabled.
                    _audioBufferStatus = null;
                    if (data != IntPtr.Zero)
                    {
                        var fn = Marshal.ReadIntPtr(data);
                        if (fn != IntPtr.Zero)
                            _audioBufferStatus = Marshal.GetDelegateForFunctionPointer<RetroAudioBufferStatusCallback>(fn);
                    }
                    PerfDiag.FrameskipEvent(FrameskipChange.None, "status_cb=" + (_audioBufferStatus != null ? 1 : 0));
                    return true;

                case EnvSetMinimumAudioLatency:
                    // The core asks for (4 + 2*interval) frames when frameskip is on (~160 ms).
                    // Kept at the confirmed-good 80 ms cushion: skip requests come from the
                    // cushion low-water mark instead of a bigger buffer.
                    if (data != IntPtr.Zero)
                        PerfDiag.FrameskipEvent(FrameskipChange.None,
                            $"min_audio_latency={Marshal.ReadInt32(data)}ms kept_cushion={TvAudioOutput.CushionMs}ms");
                    return true;

                case 53:
                case 54:
                case 67:
                case 68:
                case 69:
                    return true;

                default:
                    if (id is 6 or 7 or 8 or 13 or 14 or 16 or 17 or 18)
                        return true;
                    return false;
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail($"env-{id}", ex);
            return false;
        }
    }

    private bool HandleGetVariable(IntPtr data)
    {
        if (data == IntPtr.Zero)
            return false;

        var keyPtr = Marshal.ReadIntPtr(data);
        var key = NativeCore.PtrToStringAnsi(keyPtr);
        if (_coreOptions.TryGetValuePointer(key, out var opt))
        {
            Marshal.WriteIntPtr(IntPtr.Add(data, IntPtr.Size), opt);
            return true;
        }

        if (key == "pcsx_rearmed_bios" && _hleBiosCStr != IntPtr.Zero)
        {
            Marshal.WriteIntPtr(IntPtr.Add(data, IntPtr.Size), _hleBiosCStr);
            return true;
        }

        return false;
    }

    private void OnVideoRefresh(IntPtr data, uint width, uint height, UIntPtr pitch)
    {
        Interlocked.Increment(ref VideoCallbacks);
        if (width > 0)
            LastWidth = width;
        if (height > 0)
            LastHeight = height;
        if (data == IntPtr.Zero)
            _nullFramesThisRun++;   // dupe or skipped frame (GET_CAN_DUPE=true)
        else
            _realFramesThisRun++;
        if (data != IntPtr.Zero)
        {
            Interlocked.Increment(ref FrameCount);
            var fmt = PixelFormat >= 0 ? PixelFormat : 2;
            var diagVideoT0 = PerfDiag.Stamp();
            Video.Push(data, width, height, pitch.ToUInt64(), fmt);
            PerfDiag.VideoCallback(diagVideoT0);
        }
    }

    internal string AudioNote => _audio.Note;
    internal int AudioWrites => _audio.Writes;

    internal void PauseAudio() => _audio.Pause();
    internal void ResumeAudio() => _audio.Resume();

    private bool TryReadAvInfo(out RetroSystemAvInfo info)
    {
        info = default;
        if (_getSystemAvInfo == null)
            return false;
        try
        {
            _getSystemAvInfo(ref info);
            return true;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("av-info", ex);
            return false;
        }
    }

    private int ReadSampleRate()
    {
        if (!TryReadAvInfo(out var info))
            return 44100;
        var rate = (int)info.Timing.SampleRate;
        return rate is >= 8000 and <= 192000 ? rate : 44100;
    }

    private void ApplyGeometry(RetroGameGeometry geometry)
    {
        if (float.IsFinite(geometry.Aspect) && geometry.Aspect >= 0.5f && geometry.Aspect <= 4f)
        {
            _contentAspect = geometry.Aspect;
            Video.SetAspect(geometry.Aspect);
        }
    }

    private void ApplyAvInfo(RetroSystemAvInfo info, bool updateTiming)
    {
        ApplyGeometry(info.Geometry);
        if (updateTiming && double.IsFinite(info.Timing.Fps) && info.Timing.Fps is >= 10 and <= 120)
            Volatile.Write(ref _contentFps, info.Timing.Fps);
        var rate = info.Timing.SampleRate;
        if (_phase == CorePhase.Running && rate is >= 8000 and <= 192000 && (int)rate != _sampleRate)
        {
            _sampleRate = (int)rate;
            _audio.ConfigureForGame(_sampleRate);
            if (!_emulationPaused) _audio.EnsureRunning();
        }
    }

    private bool ConfigureController(int port)
    {
        if (_setController == null) return false;
        uint device = ControllerModes.Device(port);
        _setController((uint)port, device);
        HostDiag.Note($"pad {port+1} libretro device {device}");
        return device != ControllerModes.Standard;
    }

    private void OnInputPoll() => PadState.LatchForCore(_analogOne, _analogTwo);

    private const uint JoypadMaskId = 256;
    private const uint DevJoypad = 1;
    private const uint DevAnalog = 5;

    private short OnInputState(uint port, uint device, uint index, uint id)
    {
        if (port > 1 || _retroRunFrozen)
            return 0;

        var dev = device & 0xFF;
        if (dev == DevAnalog)
            return PadState.LatchedAnalogAxis((int)port, index, id);

        if (dev != DevJoypad)
            return 0;
        if (index != 0)
            return 0;

        var bits = PauseMenuChord.FilterForCore(PadState.LatchedBits((int)port));
        if (id == JoypadMaskId)
            return (short)(bits & 0xFFFF);
        if (id >= 16)
            return 0;
        // Combos de menu são capturados pelo host em qualquer porta.
        return (bits & (1 << (int)id)) != 0 ? (short)1 : (short)0;
    }

    private int OnAudioBatch(IntPtr data, UIntPtr frames)
    {
        var n = (int)frames.ToUInt32();
        if (_emulationPaused || data == IntPtr.Zero || n <= 0)
            return n;
        var diagAudioT0 = PerfDiag.Stamp();
        var written = _audio.WriteStereoS16(data, n);
        PerfDiag.AudioCallback(diagAudioT0);
        return written;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroGetSystemAvInfoFn(ref RetroSystemAvInfo info);

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct RetroGameGeometry
    {
        public uint BaseWidth;
        public uint BaseHeight;
        public uint MaxWidth;
        public uint MaxHeight;
        public float Aspect;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct RetroSystemTiming
    {
        public double Fps;
        public double SampleRate;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct RetroSystemAvInfo
    {
        public RetroGameGeometry Geometry;
        public RetroSystemTiming Timing;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool RetroEnvironmentFn(uint cmd, IntPtr data);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroAudioBufferStatusCallback(
        [MarshalAs(UnmanagedType.I1)] bool active, uint occupancy, [MarshalAs(UnmanagedType.I1)] bool underrunLikely);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroVideoRefreshFn(IntPtr data, uint width, uint height, UIntPtr pitch);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int RetroAudioSampleBatchFn(IntPtr data, UIntPtr frames);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroInputPollFn();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate short RetroInputStateFn(uint port, uint device, uint index, uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroSetEnvironmentFn(RetroEnvironmentFn cb);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroSetVideoRefreshFn(RetroVideoRefreshFn cb);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroSetAudioSampleBatchFn(RetroAudioSampleBatchFn cb);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroSetInputPollFn(RetroInputPollFn cb);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroSetInputStateFn(RetroInputStateFn cb);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroInitFn();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroDeinitFn();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroRunFn();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroSetControllerFn(uint port, uint device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool RetroLoadGameFn(ref RetroGameInfoNative info);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroUnloadGameFn();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate UIntPtr RetroSerializeSizeFn();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool RetroSerializeFn(IntPtr data, UIntPtr size);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool RetroUnserializeFn(IntPtr data, UIntPtr size);

    private enum StateJobKind
    {
        None,
        SaveFile,
        LoadBytes,
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RetroGetSystemInfoFn(ref RetroSystemInfoNative info);

    [StructLayout(LayoutKind.Sequential)]
    private struct RetroSystemInfoNative
    {
        public IntPtr library_name;
        public IntPtr library_version;
        public IntPtr valid_extensions;
        [MarshalAs(UnmanagedType.I1)] public bool need_fullpath;
        [MarshalAs(UnmanagedType.I1)] public bool block_extract;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RetroGameInfoNative
    {
        public IntPtr path;
        public IntPtr data;
        public UIntPtr size;
        public IntPtr meta;
    }
}

internal enum CorePhase
{
    Waiting,
    Dlopen,
    Wiring,
    Initializing,
    Ready,
    WaitingForRom,
    Running,
    Failed,
    Stopped,
}
