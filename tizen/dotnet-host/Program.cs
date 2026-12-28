using System;
using System.Collections.Generic;
using System.IO;
using Tizen.Applications;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

internal sealed class Program : NUIApplication
{
    private TextLabel? _status;
    private Timer? _bootTimer;
    private Timer? _uiTimer;
    private uint _uiInterval = 80;
    private LibretroSession? _session;
    private VideoCompositor? _compositor;
    private int _bootPhase;
    private bool _coreStarted;
    private bool _overlayHidden;
    private bool _glVideoPromoted;
    private bool _appExiting;
    private bool _pausedInBackground;
    private Rectangle? _fullScreen;
    private GamePickerView? _picker;
    private LoadingOverlayView? _loadingOverlay;
    private BootSplashView? _bootSplash;
    private TvUiScreen _uiScreen = TvUiScreen.Boot;
    private bool _pickerVisible;
    private bool _loadingGame;
    private bool _networkPreparing;
    private System.Threading.CancellationTokenSource? _romTransfer;
    private int _romTransferGen;
    private long _networkTransferStartMs;
    private long _coreLoadGraceUntilMs;
    private bool _loadVideoWarmup;
    private int _prevPadBits;
    private int _prevInGamePad0;
    private int _prevInGamePad1;
    private int _pickerRescanTicks;
    private bool _scanBusy, _scanPending;
    private int _scanVersion;
    private long _clearCoverConfirmUntil;
    private long _clearPartialConfirmUntil;
    private long _lastLibraryScanMs;
    private bool _returningToMenu;
    private string? _activeLoadPath;
    private GameEntry? _launchVideoGame;
    private int _loadingStuckTicks;
    private int _pickerNavHold;
    private UiNavDir _pickerNavLast = UiNavDir.None;
    private int _pauseNavHold;
    private UiNavDir _pauseNavLast = UiNavDir.None;
    private InGameMenuView? _pauseMenu;
    private TvKeyFocusLayer? _keyFocus;
    private TvEcoreRemote? _ecoreRemote;
    private int _remoteKeyLogBudget = 48;
    private string _appDataDir = "";
    private bool _awaitingGameplayUnpause;
    private int _gameplayUnpauseTicks;
    private int _menuChordTicks;
    private readonly PauseMenuChordGate _pauseChordGate = new();
    private long _padDiagHudUntilMs;
    private const long PadDiagHudDurationMs = 120_000;
    private bool _pendingResumeOffer;
    private long _coreStartMs;

    private static void Main(string[] args) => new Program().Run(args);

    protected override void OnCreate()
    {
        base.OnCreate();

        try
        {
            HostDiag.Note("OnCreate begin");

            var main = Window.Instance;
            main.BackgroundColor = UiTheme.Bg;

            var size = main.WindowSize;
            var rect = new Rectangle(0, 0, (int)size.Width, (int)size.Height);
            _fullScreen = rect;
            _session = new LibretroSession();
            _session.CoreReadyForLibrary += OnCoreReadyForLibrary;
            _appDataDir = Application.Current?.DirectoryInfo?.Data ?? "";
            PrepareDataDirs(_session);
            _compositor = new VideoCompositor(_session.Video);
            _compositor.LoadPreference(_appDataDir);
            ApplyHudMetricsPreference();

            _status = new TextLabel
            {
                Text = BuildStaticIntro(),
                PointSize = 17.0f,
                TextColor = UiTheme.TextOnAccent,
                BackgroundColor = UiTheme.Header,
                MultiLine = true,
                Ellipsis = true,
                Padding = new Extents(16, 16, 12, 12),
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Begin,
            };
            main.Add(_status);
            _status.Hide();

            _bootSplash = new BootSplashView();
            main.Add(_bootSplash.Root);
            _bootSplash.SetPhase("A preparar", "UI e video");
            ShowUi(TvUiScreen.Boot);

            main.Show();
            main.Raise();

            _bootTimer = new Timer(1200);
            _bootTimer.Tick += OnBootTimer;
            _bootTimer.Start();

            _uiTimer = new Timer(80);
            _uiTimer.Tick += OnUiTimer;
            main.KeyEvent += OnWindowKey;
            TvInputBootstrap.RegisterExtraKeys(main);

            _picker = new GamePickerView(_appDataDir);
            UiLocale.Changed += OnUiLocaleChanged;
            main.Add(_picker.Root);
            _picker.Root.Hide();
            _loadingOverlay = new LoadingOverlayView();
            main.Add(_loadingOverlay.Root);
            _loadingOverlay.Root.Hide();
            _pauseMenu = new InGameMenuView();
            main.Add(_pauseMenu.Root);
            _keyFocus = new TvKeyFocusLayer();
            main.Add(_keyFocus.Root);
            _keyFocus.KeyPressed += (name, keyCode, state) =>
            {
                TraceKey("focus", name, keyCode, state, TraceGameKeyEvents);
                RouteKey(name, keyCode, state);
            };

            _compositor.Attach(main);
            _compositor.ApplySettings(RenderProfileStore.PresentSettings);

            try
            {
                main.Resized += (_, e) => LayoutVisibleUi(e.WindowSize);
            }
            catch
            {
                // best-effort
            }

            _ecoreRemote = new TvEcoreRemote();
            _ecoreRemote.Key += (name, code, down) =>
            {
                var state = down ? Key.StateType.Down : Key.StateType.Up;
                TraceKey("ecore", name, code, state, TraceGameKeyEvents);
                RouteKey(name, code, state);
            };
            _ecoreRemote.Start();

            HostDiag.Note("OnCreate ok");
            try { PadInputTrace.Start(); }
            catch (Exception ex) { HostDiag.FailOnce("pad-trace", ex); }
            EvdevPad.Start();
            SyncShellInput();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("OnCreate", ex);
            try
            {
                _status ??= new TextLabel { MultiLine = true };
                _status.Text = "Falha ao iniciar:\n" + ex.Message;
                Window.Instance.Add(_status);
                _status.Show();
            }
            catch
            {
                /* retail */
            }
        }
    }

    protected override void OnPause()
    {
        base.OnPause();
        PadInputTelemetry.RecordFocus(false);
        TvGamePad.StopPolling();
        if (_appExiting)
        {
            HostDiag.Note("OnPause (saindo)");
            _uiTimer?.Stop();
            _bootTimer?.Stop();
            ReleaseCompositor(clearHudText: true);
            return;
        }

        if (_session?.Phase == CorePhase.Running)
        {
            if (_overlayHidden && !_loadingGame && !_awaitingGameplayUnpause && _pauseMenu?.IsOpen != true)
                _pausedInBackground = true;
            HostDiag.Note("OnPause pausa core");
            PadState.ClearTransientInput();
            _session.SetEmulationPaused(true);
            _compositor?.SetContinuous(false);
            UserConfigStore.SaveVideoAndLibraryUi();
            if (_overlayHidden)
                return;
        }

        if (!_overlayHidden && (_loadingGame || _session?.Phase is CorePhase.Dlopen or CorePhase.Wiring
            or CorePhase.Initializing or CorePhase.Ready or CorePhase.WaitingForRom))
        {
            HostDiag.Note(_loadingGame ? "OnPause (carregamento — mantém timer)" : "OnPause (init/biblioteca — mantém timer)");
            PadState.ClearTransientInput();
            _session?.PauseAudio();
            return;
        }

        HostDiag.Note("OnPause (shell)");
        PadState.ClearTransientInput();
        _session?.PauseAudio();
        _uiTimer?.Stop();
        if (!_coreStarted)
            _bootTimer?.Stop();
    }

    protected override void OnResume()
    {
        base.OnResume();
        var keepPaused = _pausedInBackground;
        _pausedInBackground = false;
        PadInputTelemetry.RecordFocus(true);
        EvdevPad.RequestResync();
        HostDiag.Note("OnResume");
        EnsureGamepadPoll();
        try
        {
            Window.Instance.BackgroundColor = UiTheme.Bg;
            Window.Instance.Show();
            Window.Instance.Raise();

            EnsureCoreAfterResume();

            if (_overlayHidden && _session?.Phase == CorePhase.Running && _pauseMenu?.IsOpen != true)
            {
                _uiTimer?.Start();
                ShowGameFullscreen();
                if (keepPaused && !_awaitingGameplayUnpause)
                    OpenPauseMenu();
                if (!_awaitingGameplayUnpause && _pauseMenu?.IsOpen != true)
                    _session.SetEmulationPaused(false);
                return;
            }

            _session?.ResumeAudio();
            _uiTimer?.Start();
            ApplyPresentSettings();
            RecoverUiAfterResume();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("OnResume-gl", ex);
        }
    }

    protected override void OnTerminate()
    {
        _appExiting = true;
        try
        {
            ShutdownAll();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("OnTerminate", ex);
        }

        base.OnTerminate();
    }

    private void ShutdownAll()
    {
        CoverPipeline.Cancel();
        _romTransfer?.Cancel();
        UserConfigStore.SaveAll();
        _uiTimer?.Stop();
        _bootTimer?.Stop();
        TvGamePad.ShutdownPolling();
        _compositor?.RequestStop();
        _compositor?.TeardownGl();
        _session?.RequestStop();
        _ecoreRemote?.Dispose();
        EvdevPad.Stop();
        ReleaseCompositor(clearHudText: true);
    }

    private int StatusBarHeight() => 130;

    // HUD compacto no canto (PositionY em baixo falha na TV e tapava o ecran).
    private void LayoutStatusBar()
    {
        if (_status == null)
            return;

        var barH = StatusBarHeight();
        var width = (int)Window.Instance.WindowSize.Width;
        _status.PositionX = 0f;
        _status.PositionY = 0f;
        _status.WidthResizePolicy = ResizePolicyType.Fixed;
        _status.WidthSpecification = Math.Max(200, width);
        _status.HeightResizePolicy = ResizePolicyType.Fixed;
        _status.HeightSpecification = barH;
    }

    private void ShowGameFullscreen()
    {
        _compositor?.EnterFullscreen();
        try
        {
            Window.Instance.Show();
            Window.Instance.Raise();
            _compositor?.RaisePresentation();
            // Abaixo do vídeo (não tapa pixels); mantém foco de teclado para repeat do comando.
            _keyFocus?.Show();
            try
            {
                _keyFocus?.Root.Lower();
            }
            catch
            {
                /* best-effort */
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("game-input-focus", ex);
        }
    }

    private void ReleaseCompositor(bool clearHudText = false)
    {
        _glVideoPromoted = false;
        _compositor?.ExitFullscreen();
        try
        {
            Window.Instance.BackgroundColor = UiTheme.Bg;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("release-win", ex);
        }

        if (_status != null)
        {
            if (clearHudText)
                _status.Text = " ";
            _status.Hide();
        }
    }

    private void RestorePinkShell()
    {
        Window.Instance.BackgroundColor = UiTheme.Bg;
        try
        {
            Window.Instance.Show();
            Window.Instance.Raise();
        }
        catch
        {
            // já visível
        }
        _overlayHidden = false;
        _glVideoPromoted = false;
        _compositor?.ExitFullscreen();
        SyncShellInput();
        if (_session?.Phase == CorePhase.WaitingForRom && !_loadingGame)
        {
            ShowGamePicker();
            return;
        }

        if (_status == null)
            return;
        _status.Show();
        LayoutStatusBar();
        _status.Raise();
    }

    private static void PrepareDataDirs(LibretroSession session)
    {
        var data = Application.Current?.DirectoryInfo?.Data;
        if (string.IsNullOrEmpty(data))
        {
            HostDiag.Note("sem DirectoryInfo.Data");
            return;
        }

        var system = System.IO.Path.Combine(data, "system");
        var save = System.IO.Path.Combine(data, "save");
        var games = System.IO.Path.Combine(data, "games");
        UserConfigStore.LoadAll(data);
        GameSaveStateStore.Init(data);
        session.PrepareDirectories(system, save, games);
    }

    private bool OnBootTimer(object? sender, Timer.TickEventArgs e)
    {
        if (_bootPhase == 0)
        {
            _bootPhase = 1;
            _bootSplash?.SetPhase("A preparar", "Compositor da TV");
            _bootSplash?.SetProgress(0.12f);
            return true;
        }

        if (_bootPhase == 1)
        {
            _bootPhase = 2;
            _bootSplash?.SetPhase("Quase pronto", "BIOS HLE integrada");
            _bootSplash?.SetProgress(0.22f);
            return true;
        }

        _bootTimer?.Stop();
        BeginCoreIfNeeded();
        return false;
    }

    private void ScheduleCoreStart()
    {
        if (_coreStarted || _session == null || _bootTimer == null)
            return;
        _bootTimer.Stop();
        _bootTimer = new Timer(1500);
        _bootTimer.Tick += OnBootTimer;
        _bootPhase = 2;
        _bootTimer.Start();
        _bootSplash?.SetPhase("A retomar", "Core em 1,5s");
    }

    private void BeginCoreIfNeeded()
    {
        if (_session == null)
            return;
        if (_session.NeedsRestart)
        {
            _coreStarted = false;
            HostDiag.Note("core restart");
        }

        if (_coreStarted)
            return;
        _coreStarted = true;
        _coreStartMs = Environment.TickCount64;
        HostDiag.Note("core thread start");
        _compositor?.SetContinuous(false);
        _session.Start(enableRunLoopAfterInit: true);
        _uiTimer?.Start();
        ShowUi(TvUiScreen.Boot);
        UpdateBootSplash();
    }

    private void EnsureCoreAfterResume()
    {
        if (_session == null)
            return;
        if (_session.NeedsRestart)
        {
            _coreStarted = false;
            _overlayHidden = false;
            _loadingGame = false;
            _pickerVisible = false;
            BeginCoreIfNeeded();
            return;
        }

        if (!_coreStarted)
        {
            if (_bootTimer != null)
                _bootTimer.Start();
            else
                ScheduleCoreStart();
        }
    }

    private void RecoverUiAfterResume()
    {
        if (_session == null)
            return;

        if (_loadingGame)
        {
            if (_session.Phase == CorePhase.Running)
            {
                ShowUi(TvUiScreen.Loading);
                return;
            }

            if (!_networkPreparing && InCoreLoadGracePeriod())
            {
                ShowUi(TvUiScreen.Loading);
                _loadingOverlay?.Show(_picker?.SelectedGame?.DisplayName);
                return;
            }

            ShowUi(TvUiScreen.Loading);
            _loadingOverlay?.Show(_picker?.SelectedGame?.DisplayName);
            _loadingOverlay?.SetTransferMode(_networkPreparing);
            return;
        }

        if (_overlayHidden)
        {
            try
            {
                Window.Instance.Show();
                Window.Instance.Raise();
            }
            catch { /* best-effort */ }
            ShowGameFullscreen();
            return;
        }

        if (_session.Phase == CorePhase.WaitingForRom && !_pickerVisible && !_loadingGame)
        {
            ShowGamePicker();
            return;
        }

        if (_pauseMenu?.IsOpen == true)
        {
            _pauseMenu.Open();
            return;
        }

        if (_uiScreen == TvUiScreen.Boot || !_coreStarted ||
            _session.Phase is CorePhase.Dlopen or CorePhase.Wiring or CorePhase.Initializing)
        {
            ShowUi(TvUiScreen.Boot);
            _bootSplash?.Show();
            UpdateBootSplash();
            return;
        }

        if (_pickerVisible)
        {
            ShowUi(TvUiScreen.Library);
            return;
        }

        RestorePinkShell();
    }

    private bool OnUiTimer(object? sender, Timer.TickEventArgs e)
    {
        try { return RunUiTick(); }
        catch (Exception ex) { HostDiag.FailOnce("ui-tick", ex); return true; }
    }

    private void EnsureGamepadPoll()
    {
        TvGamePad.StartPolling();
    }

    private void OnCoreReadyForLibrary() => PostToUiThread(OpenLibraryAfterCoreInit);

    private void PostToUiThread(Action work)
    {
        if (ElmSharp.EcoreMainloop.IsMainThread)
            work();
        else
            ElmSharp.EcoreMainloop.PostAndWakeUp(work);
    }

    private void OpenLibraryAfterCoreInit()
    {
        try
        {
            if (_appExiting || _session == null)
                return;
            _uiTimer?.Start();
            UpdateBootSplash();
            if (_session.Phase == CorePhase.Failed)
            {
                _status?.Show();
                return;
            }

            if (_loadingGame || _pickerVisible)
                return;
            if (_session.Phase is CorePhase.WaitingForRom or CorePhase.Ready)
                ShowGamePicker();
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("core-ready-ui", ex);
            _bootSplash?.Show();
            _bootSplash?.SetPhase("Erro UI", ex.Message);
        }
    }

    private bool InGameplaySession() =>
        _session is { Phase: CorePhase.Running, HasLoadedGame: true }
        && !_pickerVisible
        && !_loadingGame
        && _pauseMenu?.IsOpen != true;

    private bool RunUiTick()
    {
        if (_padDiagHudUntilMs != 0 && Environment.TickCount64 >= _padDiagHudUntilMs)
        {
            _padDiagHudUntilMs = 0;
            _compositor?.SetMetricsHud(LibraryUiStore.HudMetricsEnabled);
        }

        if (_pickerVisible || _overlayHidden || InGameplaySession() || _pauseMenu?.IsOpen == true)
            PadState.SustainHeldButtons();

        if (_session?.Phase == CorePhase.WaitingForRom && !_pickerVisible && !_loadingGame)
            ShowGamePicker();

        if (_loadingGame && _session?.Phase == CorePhase.Running)
        {
            if (!_loadVideoWarmup)
            {
                _loadVideoWarmup = true;
                _compositor?.EnsureWarmupVisible();
                try
                {
                    _loadingOverlay?.Root.Raise();
                }
                catch
                {
                    /* best-effort */
                }
            }

            _compositor?.NudgeRender();
            MaybeForceVideoVisibleWhileLoading();
            var hasPicture = _compositor is { HasDrawn: true, ResourceReady: true };
            if (hasPicture)
            {
                _loadingGame = false;
                _activeLoadPath = null;
                _loadingOverlay?.Hide();
                var loaded = _session.LoadedGamePath;
                if (!string.IsNullOrEmpty(loaded)
                    && GameSaveStateStore.AnyHasSave(loaded)
                    && !_pendingResumeOffer)
                {
                    OfferResumeFromSaveState();
                    return true;
                }

                EnterGameplay();
            }
        }

        if (!_pausedInBackground && _session is { Phase: CorePhase.Running, HasLoadedGame: true, EmulationPaused: true }
            && _overlayHidden && !_loadingGame && !_awaitingGameplayUnpause && !_returningToMenu
            && _pauseMenu?.IsOpen != true)
            _session.UnpauseGameplay();

        if (_returningToMenu && !_loadingGame
            && _session is { Phase: CorePhase.WaitingForRom, HasLoadedGame: false })
            FinishReturnToLibrary();

        if (_session?.Phase == CorePhase.Running && !_overlayHidden && !_loadingGame)
        {
            if (_compositor is { HasDrawn: true, ResourceReady: true })
                HideDebugOverlay();
        }

        if (_pauseMenu?.IsOpen == true)
        {
            _compositor?.NudgeRender();
            PollPauseMenuInput();
        }
        else if (_overlayHidden)
        {
            if (_session != null)
            {
                TvHardwareMetrics.NoteCoreFrames(_session.FrameCount);
                _compositor?.SetCoreFps(_session.ContentFps);
            }
            _compositor?.NudgeRender();
            TryUnpauseAfterFirstFrame();
            PollInGameOverlayInput();
        }
        else if (InGameplaySession())
            PollInGameOverlayInput();
        else if (_pickerVisible)
        {
            _pickerRescanTicks++;
            var now = Environment.TickCount64;
            if (LibraryUiStore.AutoRefreshEnabled
                && _session != null
                && now - _lastLibraryScanMs >= 30_000)
            {
                _lastLibraryScanMs = now;
                RequestLibraryScan(false);
            }

            PollPickerInput();
            if (_pickerVisible) _picker?.Tick();
            if (_pickerRescanTicks % 40 == 0) RefreshLibraryFooter();
        }
        else if (_uiScreen == TvUiScreen.Boot)
            UpdateBootSplash();
        else if (_loadingGame)
        {
            if (!_networkPreparing)
                _loadingStuckTicks++;
            _loadingOverlay?.Tick();
            if (_networkPreparing)
            {
                int current = PadState.UiBits;
                var command = PadMenuButtons.FromEdge(current & ~_prevPadBits);
                _prevPadBits = current;
                if (command == PadMenuAction.Back && !TvNavThrottle.Duplicate(TvRemoteNav.PickerAction.Back, true))
                {
                    BeginReturnToLibrary();
                    return true;
                }
                UpdateNetworkTransferOverlay();
                if (Environment.TickCount64 - _networkTransferStartMs > 45 * 60 * 1000)
                {
                    _romTransfer?.Cancel();
                    _networkPreparing = false;
                    _loadingGame = false;
                    ShowGamePicker();
                    _picker?.Notify(UiLocale.Pick("Rede: tempo limite da transferência (45 min).", "Network transfer timed out (45 min).", "Se agotó el tiempo de transferencia (45 min)."));
                }
            }
            else if (_session != null)
            {
                var status = TvUiCopy.LoadingStatus(_session.Phase);
                if (_session.Phase == CorePhase.Running)
                {
                    if (_compositor is { HasDrawn: false, UrlBound: false })
                        status = "A preparar imagem na TV (NUI)…";
                    else if (_compositor is { ResourceReady: false })
                        status = "A confirmar textura GPU…";
                }

                _loadingOverlay?.SetStatus(status);
                _loadingOverlay?.SetProgress(ComputeGameLoadProgress());
            }

            MaybeAbortCoreLoadFailure();

            if (!_networkPreparing && !InCoreLoadGracePeriod() && _loadingStuckTicks > 160 &&
                _session is { Phase: CorePhase.WaitingForRom, LoadPending: false, HasLoadedGame: false })
                OnGameLoadFailed();
        }
        else
            _loadingStuckTicks = 0;

        if (_uiScreen == TvUiScreen.Boot && _session != null)
            UpdateBootSplash();

        return true;
    }

    private string _lastBody = "";

    private string LastBody() => _lastBody;

    private void EnterGameplay()
    {
        if (_overlayHidden)
            return;
        if (_launchVideoGame is GameEntry launched) _picker?.RecordPlayed(launched);
        _overlayHidden = true;
        _gameplayUnpauseTicks = 0;
        _menuChordTicks = 0;
        _prevPadBits = PadState.UiBits;
        _picker?.ReleaseHeavyAssets();
        try
        {
            ShowGameFullscreen();
            ShowUi(TvUiScreen.Hidden);
            _glVideoPromoted = true;
            FastForwardStore.ForceRealtime();
            _compositor?.NudgeRender();
            ApplyHudMetricsPreference();
            ApplyHudMetricsPreference();
            SetUiPollInterval(16);
            if (_compositor is { HasDrawn: true, ResourceReady: true })
            {
                _awaitingGameplayUnpause = false;
                _session?.UnpauseGameplay();
                HostDiag.Note("jogo fullscreen NUI");
            }
            else
            {
                _awaitingGameplayUnpause = true;
                HostDiag.NoteOnce("jogo-video-wait", "fullscreen aguarda 1º frame NUI");
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("enter-gameplay", ex);
            _overlayHidden = false;
            _loadingGame = false;
            _awaitingGameplayUnpause = false;
            if (_session?.Phase == CorePhase.Running)
                _session.RequestReturnToLibrary();
            RestorePinkShell();
            ShowGamePicker();
            _picker?.Notify(UiLocale.Pick("Video: falhou ao abrir (perfil Leve?).", "Video failed to start. Try the Light preset.", "No se pudo iniciar el video. Prueba el perfil Ligero."));
        }
    }

    private void TryUnpauseAfterFirstFrame()
    {
        if (!_awaitingGameplayUnpause || _session?.Phase != CorePhase.Running)
            return;
        _gameplayUnpauseTicks++;
        var haveFrame = _compositor is { HasDrawn: true, ResourceReady: true };
        if (haveFrame)
        {
            _awaitingGameplayUnpause = false;
            _session.SetEmulationPaused(false);
            HostDiag.Note("jogo play (com video)");
            return;
        }
        if (_gameplayUnpauseTicks < 120)
            return;
        HostDiag.Note("sem frame video — cancelar sessão");
        _awaitingGameplayUnpause = false;
        _overlayHidden = false;
        _loadingGame = false;
        _compositor?.ExitFullscreen();
        _session.SetEmulationPaused(true);
        RestorePinkShell();
        if (_session.RequestReturnToLibrary())
        {
            _returningToMenu = true;
            _picker?.Notify(UiLocale.Pick("Sem video — a voltar. VIDEO: perfil Leve.", "No video. Returning to the library. Try the Light preset.", "Sin video. Volviendo a la biblioteca. Prueba el perfil Ligero."));
            return;
        }
        OnGameLoadFailed();
    }

    private void HideDebugOverlay()
    {
        if (_overlayHidden)
            return;
        if (_session?.Video.HasPixelData != true)
            HostDiag.Note("video promote sem pixel ainda");
        EnterGameplay();
        HostDiag.Note("debug overlay oculto — video");
    }

    private void RefreshFromSession()
    {
        if (_session == null)
            return;

        var phase = _session.Phase;
        var body = $"fase: {_session.StatusLine()}\n\n";

        if (phase == CorePhase.WaitingForRom && _loadingGame)
        {
            body += "A carregar…\n\n" + _session.GameNote;
        }
        else if (phase == CorePhase.Ready || phase == CorePhase.Running)
        {
            var pix = _session.PixelFormat switch
            {
                0 => "1555",
                1 => "XRGB",
                2 => "565",
                _ => _session.PixelFormat >= 0 ? $"f{_session.PixelFormat}" : "?",
            };
            body += TruncateHud(
                $"{_session.StatusLine()} | fr:{_session.FrameCount} snd:{_session.AudioWrites} " +
                $"{_session.AudioNote} {EvdevPad.Status} pad:{PadState.Bits} {pix} key:{PadState.LastKey}");
            body += _glVideoPromoted ? " | vid ON" : " | boot";
            if (phase == CorePhase.Running)
            {
                body += " | a abrir o jogo…";
                _lastBody = body;
                SetBody(body, includeLog: false);
                return;
            }
            body += "\nINIT OK";
        }
        else if (phase == CorePhase.Failed)
            body += _session.LastError;
        else if (phase == CorePhase.Initializing)
            body += "retro_init pesado no ARM.\nSe trava aqui >2min, avisa.";

        _lastBody = body;
        SetBody(body);
    }

    private static string BuildStaticIntro() =>
        HostEdition.ProductName + "\n\nA preparar emulador…\n\n(BIOS HLE)";

    private static string TruncateHud(string line, int max = 110)
    {
        if (line.Length <= max)
            return line;
        return line[..(max - 1)] + "…";
    }

    private void SetBody(string body, bool includeLog = true)
    {
        if (_status == null || _overlayHidden)
            return;
        var text = includeLog
            ? HostEdition.ProductName + " | " + body + "\nlog: " + TruncateHud(HostDiag.RecentForUi().Replace('\n', ' '), 80)
            : HostEdition.ProductName + " | " + body;
        _status.Text = text;
    }

    private void OnWindowKey(object? sender, Window.KeyEventArgs e)
    {
        TraceKey("window", e.Key.KeyPressedName, e.Key.KeyCode, e.Key.State, TraceGameKeyEvents);
        RouteKey(e.Key.KeyPressedName, e.Key.KeyCode, e.Key.State);
    }

    private bool TraceGameKeyEvents =>
        _session?.Phase == CorePhase.Running && _session.HasLoadedGame;

    private static void TraceKey(string source, string? name, int code, Key.StateType state,
        bool includeUnmappedGameKeys = false)
    {
        if (!PadInputTrace.Enabled) return;
        // During gameplay the full native key stream is diagnostic only. It
        // lets us compare press/release events with GamePad.GetState without
        // adding another input source or changing the physical button map.
        var knownNavigationKey = name is "Up" or "Down" or "Left" or "Right"
            or "Return" or "Select" or "Escape"
            || name?.StartsWith("Button", StringComparison.Ordinal) == true;
        if (!includeUnmappedGameKeys && !knownNavigationKey) return;
        PadInputTrace.Write("key", $"source={source} name={name ?? "?"} code={code} state={state}");
    }

    private bool _yellowHeld, _greenHeld;

    private void RouteKey(string? name, int keyCode, Key.StateType state)
    {
        if (state is not (Key.StateType.Down or Key.StateType.Up))
            return;

        var down = state == Key.StateType.Down;
        bool green = TvRemoteNav.IsGreen(name, keyCode);
        if (green || TvRemoteNav.IsYellow(name, keyCode))
        {
            ref bool held = ref (green ? ref _greenHeld : ref _yellowHeld);
            if (!down) held = false;
            else if (_pickerVisible && _picker?.Page == 0)
            {
                if (!held && !_networkPreparing)
                {
                    if (_picker.Searching) _picker.PressSearchKey(green ? 37 : 36);
                    else if (green) _picker.OpenShelfGameSettings();
                    else _picker.ToggleShelfFavorite();
                }
                held = true;
                return;
            }
            else if (held) return;
        }
        // Some remotes route Home directly to Smart Hub. Never infer exit from OnPause.
        if (TvRemoteNav.IsHome(name))
        {
            if (!down || _appExiting || _loadingGame || _returningToMenu || _pendingResumeOffer)
                return;
            if (_pickerVisible)
                _picker?.RequestExitConfirmation();
            else if (_overlayHidden && !_awaitingGameplayUnpause && _pauseMenu?.IsConfirmPane != true)
                OpenLeaveConfirm(InGameMenuView.LeaveTarget.ExitApp);
            return;
        }
        if (!down)
        {
            PadState.ApplyKey(name, keyCode, false);
            return;
        }

        LogRemoteKeyIfNeeded(name, keyCode);
        if (_pauseMenu?.IsOpen == true && HandleMenuRemote(name, keyCode))
            return;
        if (_pickerVisible && HandlePickerRemote(name, keyCode))
            return;

        if (_overlayHidden && _session?.Phase == CorePhase.Running && _pauseMenu?.IsOpen != true
            && TvRemoteNav.MapPicker(name, keyCode) == TvRemoteNav.PickerAction.Menu)
        {
            OpenPauseMenu();
            return;
        }

        if (_overlayHidden && _session?.Phase == CorePhase.Running && _pauseMenu?.IsOpen != true
            && TvRemoteNav.IsInfo(name, keyCode))
        {
            ToggleHudMetrics();
            return;
        }

        PadState.ApplyKey(name, keyCode, true);

        if (TryBackKey(name, keyCode))
            return;
    }

    private bool TryBackKey(string? name, int keyCode)
    {
        if (_loadingGame && _networkPreparing && TvRemoteNav.MapLibrary(name, keyCode) == TvRemoteNav.PickerAction.Back)
        {
            if (!TvNavThrottle.Duplicate(TvRemoteNav.PickerAction.Back, false)) BeginReturnToLibrary();
            return true;
        }
        if (TvRemoteNav.MapPicker(name, keyCode) != TvRemoteNav.PickerAction.Back)
            return false;

        // Splash / retro_init: sem biblioteca visível — Voltar não deve fechar a app (Return fantasma na TV).
        if (!_pickerVisible)
        {
            var phase = _session?.Phase;
            if (_uiScreen == TvUiScreen.Boot
                || _loadingGame
                || phase is CorePhase.Dlopen or CorePhase.Wiring or CorePhase.Initializing or CorePhase.Ready
                || phase == CorePhase.WaitingForRom)
            {
                HostDiag.NoteOnce("boot-back", "Voltar ignorado durante arranque");
                return true;
            }
        }

        // Em jogo estas teclas também são botões PS (PadState); não voltar à biblioteca.
        if (_overlayHidden && name is "Escape" or "XF86Red" or "ButtonB" or "x")
            return false;
        if (_pauseMenu?.IsOpen == true)
        {
            DispatchMenuAction(_pauseMenu.Back());
            return true;
        }

        if (_overlayHidden && _session?.Phase == CorePhase.Running && _pauseMenu?.IsOpen != true)
        {
            OpenLeaveConfirm(InGameMenuView.LeaveTarget.Library);
            return true;
        }

        if (InPlaySession())
        {
            BeginReturnToLibrary();
            return true;
        }

        if (_pickerVisible)
        {
            _picker?.RequestExitConfirmation();
            return true;
        }

        HostDiag.NoteOnce("back-noop", "Voltar ignorado (sem UI activa)");
        return true;
    }

    private bool InPlaySession() =>
        _loadingGame
        || _session?.Phase == CorePhase.Running
        || _overlayHidden;

    private void BeginReturnToLibrary()
    {
        if (_session == null)
            return;
        _padDiagHudUntilMs = 0;
        ApplyHudMetricsPreference();
        if (_session.Phase == CorePhase.Running)
        {
            PadState.ClearTransientInput();
            _returningToMenu = true;
            if (!_session.RequestReturnToLibrary())
                _returningToMenu = false;
            return;
        }

        if (_loadingGame)
        {
            _romTransfer?.Cancel();
            _romTransfer = null;
            _romTransferGen++; // A late completion must not reopen the picker over a new game.
            _networkPreparing = false;
            RomNetDownloadProgress.Reset();
            _loadingGame = false;
            ShowGamePicker();
            _picker?.Notify(UiLocale.Pick(
                "Transferência cancelada (Voltar).",
                "Transfer canceled (Back).",
                "Transferencia cancelada (Volver)."));
        }
    }

    private void FinishReturnToLibrary()
    {
        GameVideoProfileStore.Deactivate();
        _launchVideoGame = null;
        _session?.ApplyRenderProfile(RenderProfileStore.Current);
        ApplyPresentSettings();
        _returningToMenu = false;
        _loadingGame = false;
        _awaitingGameplayUnpause = false;
        _overlayHidden = false;
        _glVideoPromoted = false;
        _pauseMenu?.Close();
        _compositor?.SetContinuous(false);
        _compositor?.ExitFullscreen();
        SetUiPollInterval(16);
        PadState.ClearTransientInput();
        _prevPadBits = PadState.UiBits;
        RestorePinkShell();
        ShowGamePicker();
    }

    private void SetUiPollInterval(uint ms)
    {
        if (_uiTimer == null || _uiInterval == ms)
            return;
        _uiInterval = ms;
        var run = _uiTimer.IsRunning();
        _uiTimer.Tick -= OnUiTimer;
        _uiTimer.Stop();
        _uiTimer = new Timer(ms);
        _uiTimer.Tick += OnUiTimer;
        if (run)
            _uiTimer.Start();
    }

    private void PollInGameOverlayInput()
    {
        if (_session?.Phase != CorePhase.Running || !_session.HasLoadedGame)
            return;
        if (_pauseMenu?.IsOpen == true)
            return;

        var port0 = PadState.BitsForPort(0);
        var port1 = PadState.BitsForPort(1);
        var edge0 = port0 & ~_prevInGamePad0;
        var edge1 = port1 & ~_prevInGamePad1;
        _prevInGamePad0 = port0;
        _prevInGamePad1 = port1;
        var bits = port0 | port1;
        var edge = bits & ~_prevPadBits;
        _prevPadBits = bits;

        const int selectBit = 1 << PadState.Select;
        const int lBit = 1 << PadState.L;
        var lEdge = (edge & lBit) != 0;
        // Atalho global: alguns controles aparecem em índices diferentes nas duas APIs.
        var chordEdge = PauseMenuChord.IsEdgeAcrossPorts(port0, port1, edge0, edge1);
        var chordHeld = PauseMenuChord.IsHeldAcrossPorts(port0, port1);
        if (chordHeld)
            _menuChordTicks++;
        else
            _menuChordTicks = 0;

        var chordTriggered = chordEdge || _menuChordTicks >= 3;
        if (chordTriggered)
        {
            _menuChordTicks = 0;
            _prevPadBits = PadState.UiBits;
            OpenPauseMenu(waitForChordRelease: chordTriggered);
            return;
        }

        var hud = (edge & (1 << PadState.X)) != 0 && (bits & selectBit) != 0;
        if (hud)
            ToggleHudMetrics();
        if ((bits & selectBit) != 0 && lEdge)
            CycleSampling();
    }

    private void PollPauseMenuInput()
    {
        var port0 = PadState.BitsForPort(0);
        var port1 = PadState.BitsForPort(1);
        var bits = port0 | port1;
        if (_pauseChordGate.ShouldBlockMenuInput(port0, port1))
        {
            _prevPadBits = bits;
            return;
        }

        var edge = bits & ~_prevPadBits;
        _prevPadBits = bits;
        if (_pauseMenu == null || !_pauseMenu.IsOpen)
            return;

        int page = TvNavigation.PadPageDirection(bits, edge);
        if (page != 0 && _pauseMenu.IsVideoPane)
        {
            _pauseMenu.StepPage(page);
            return;
        }
        if (TvUiNav.TickFromInput(ref _pauseNavHold, ref _pauseNavLast, out var dir) && !TvNavThrottle.DuplicateDirection(dir))
        {
            var menuStep = dir switch
            {
                UiNavDir.Up or UiNavDir.Left => -1,
                UiNavDir.Down or UiNavDir.Right => 1,
                _ => 0,
            };
            if (dir is UiNavDir.Left or UiNavDir.Right)
                _pauseMenu.StepPage(menuStep);
            else if (menuStep != 0)
                _pauseMenu.Move(menuStep);
        }
        var menuButton = PadMenuButtons.FromEdge(edge);
        if (menuButton == PadMenuAction.Back && !TvNavThrottle.Duplicate(TvRemoteNav.PickerAction.Back, true))
        {
            DispatchMenuAction(_pauseMenu.Back());
            return;
        }

        if (menuButton == PadMenuAction.Confirm && !TvNavThrottle.Duplicate(TvRemoteNav.PickerAction.Confirm, true))
            DispatchMenuAction(_pauseMenu.Activate());
    }

    private bool HandleMenuRemote(string? name, int keyCode)
    {
        if (_pauseMenu?.IsOpen != true)
            return false;

        var action = TvRemoteNav.MapLibrary(name, keyCode);
        switch (action)
        {
            case TvRemoteNav.PickerAction.Up:
            case TvRemoteNav.PickerAction.Left:
                if (TvNavThrottle.ShouldSkipNavStep() || TvNavThrottle.Duplicate(action, false))
                    return true;
                if (action == TvRemoteNav.PickerAction.Left) _pauseMenu.StepPage(-1);
                else _pauseMenu.Move(-1);
                return true;
            case TvRemoteNav.PickerAction.Down:
            case TvRemoteNav.PickerAction.Right:
                if (TvNavThrottle.ShouldSkipNavStep() || TvNavThrottle.Duplicate(action, false))
                    return true;
                if (action == TvRemoteNav.PickerAction.Right) _pauseMenu.StepPage(1);
                else _pauseMenu.Move(1);
                return true;
            case TvRemoteNav.PickerAction.Confirm:
                if (TvNavThrottle.ShouldSkipConfirm() || TvNavThrottle.Duplicate(action, false))
                    return true;
                DispatchMenuAction(_pauseMenu.Activate());
                return true;
            case TvRemoteNav.PickerAction.Back:
                if (TvNavThrottle.Duplicate(action, false)) return true;
                DispatchMenuAction(_pauseMenu.Back());
                return true;
            default:
                return false;
        }
    }

    private void CloseOverlayMenu()
    {
        _pauseMenu?.Close();
        PadState.ClearTransientInput();
        _prevPadBits = PadState.UiBits;
        if (_pickerVisible)
        {
            RequestLibraryScan(true);
            RefreshLibraryFooter();
        }
    }

    private void OpenLibrarySettings()
    {
        if (_pauseMenu == null || !_pickerVisible)
            return;
        PadState.ClearTransientInput();
        _prevPadBits = PadState.UiBits;
        _pauseMenu.OpenLibrarySettings();
        try
        {
            Window.Instance.Show();
            Window.Instance.Raise();
            _pauseMenu.Root.Raise();
            SyncShellInput();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("library-settings", ex);
        }
    }

    private void OpenPauseMenu(bool waitForChordRelease = false)
    {
        if (_pauseMenu == null || _session == null || _session.Phase != CorePhase.Running)
            return;
        var path = _session.LoadedGamePath;
        if (string.IsNullOrEmpty(path))
            return;
        if (waitForChordRelease)
            _pauseChordGate.Arm();
        else
            _pauseChordGate.Reset();
        TvGamePad.DiscardPendingUiDirection();
        PadState.ClearTransientInput();
        _prevPadBits = PadState.UiBits;
        _menuChordTicks = 0;
        _pauseNavHold = 0;
        _pauseNavLast = UiNavDir.None;
        _session.SetEmulationPaused(true);
        _compositor?.OnPauseMenu();
        RefreshPauseMenuSaveContext();
        if (_overlayHidden)
            SetUiPollInterval(50);
        _pauseMenu.Open();
        try
        {
            Window.Instance.Show();
            Window.Instance.Raise();
            _pauseMenu.Root.Raise();
            _pauseMenu.Root.RaiseToTop();
            _keyFocus?.Show();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("pause-menu", ex);
        }
    }

    private void ClosePauseMenu(bool resume)
    {
        _pauseMenu?.Close();
        _pauseChordGate.Reset();
        TvGamePad.DiscardPendingUiDirection();
        if (resume)
            _session?.SetEmulationPaused(false);
        else
            _session?.UnpauseGameplay();
        PadState.ClearTransientInput();
        _prevPadBits = PadState.UiBits;
        _compositor?.OnPauseMenuClosed(resume && _overlayHidden);
        if (resume)
        {
            if (_overlayHidden)
            {
                SetUiPollInterval(16);
                try
                {
                    ShowGameFullscreen();
                }
                catch (Exception ex)
                {
                    HostDiag.Fail("pause-menu-close", ex);
                }
            }
            else
                SyncShellInput();
        }
    }

    private void DispatchMenuAction(MenuAction action)
    {
        switch (action)
        {
            case MenuAction.Resume:
                ClosePauseMenu(resume: true);
                break;
            case MenuAction.CycleFastForward:
                FastForwardStore.Cycle();
                PersistVideoSettings();
                _pauseMenu?.RefreshFastForwardRow();
                _pauseMenu?.RefreshVideoPane();
                break;
            case MenuAction.CycleRenderProfile:
                CycleRenderProfile();
                break;
            case MenuAction.ToggleHudMetrics:
                ToggleHudMetrics();
                _pauseMenu?.RefreshVideoPane();
                break;
            case MenuAction.CycleVideoOption:
                if (_pauseMenu != null)
                {
                    if (_pauseMenu.PendingVideoOption == VideoOptionId.Recover)
                    {
                        PictureStore.Set(VideoOptionId.Gpu, 0, false);
                        ApplyPresentSettings();
                        _compositor?.RecoverVideo();
                        _pauseMenu.RefreshVideoPane();
                        _pauseMenu.NoteHint("Vídeo reinicializado · GPU experimental desligada");
                        break;
                    }
                    VideoOptionCatalog.Cycle(_pauseMenu.PendingVideoOption);
                    ApplyPresentSettings();
                    PersistVideoSettings();
                    _pauseMenu.RefreshVideoPane();
                }
                break;
            case MenuAction.CycleSampling:
                CycleSampling();
                _pauseMenu?.RefreshVideoPane();
                break;
            case MenuAction.CycleAspect:
                AspectModeStore.Cycle();
                ApplyPresentSettings();
                PersistVideoSettings();
                _pauseMenu?.RefreshVideoPane();
                break;
            case MenuAction.CycleScanlines:
                RenderProfileStore.CycleScanlines();
                ApplyPresentSettings();
                PersistVideoSettings();
                _pauseMenu?.RefreshVideoPane();
                break;
            case MenuAction.CycleScanlineStrength:
                RenderProfileStore.CycleScanlineStrength();
                ApplyPresentSettings();
                PersistVideoSettings();
                _pauseMenu?.RefreshVideoPane();
                break;
            case MenuAction.CycleScanlineThickness:
                RenderProfileStore.CycleScanlineThickness();
                ApplyPresentSettings();
                PersistVideoSettings();
                _pauseMenu?.RefreshVideoPane();
                break;
            case MenuAction.CycleVideoOutputFps:
                VideoOutputFpsStore.Cycle();
                ApplyPresentSettings();
                PersistVideoSettings();
                _pauseMenu?.RefreshVideoPane();
                break;
            case MenuAction.SaveProfile:
                UserConfigStore.SaveAll();
                _pauseMenu?.RefreshVideoPane();
                _pauseMenu?.NoteHint(UiLocale.Pick("Alteracoes gravadas.", "Settings saved.", "Ajustes guardados."));
                break;
            case MenuAction.SaveStateToSlot:
                HandleSaveStateToSlot();
                break;
            case MenuAction.LoadStateFromSlot:
                if (TryLoadStateSlot(_pauseMenu?.PendingSlot ?? -1, out var loadNote))
                {
                    _pendingResumeOffer = false;
                    _pauseMenu?.NoteHint($"Slot {(_pauseMenu?.PendingSlot ?? 0) + 1} carregado.");
                    ClosePauseMenu(resume: true);
                    if (!_overlayHidden)
                        EnterGameplay();
                }
                else
                    _pauseMenu?.NoteHint(loadNote ?? "Falhou ao carregar.");
                break;
            case MenuAction.DeleteStateSlot:
                if (TryDeleteStateSlot(_pauseMenu?.PendingSlot ?? -1, out var delNote))
                {
                    RefreshPauseMenuSaveContext();
                    _pauseMenu?.ReturnToMain();
                    _pauseMenu?.NoteHint(delNote ?? "Slot apagado.");
                }
                else
                    _pauseMenu?.NoteHint(delNote ?? "Falhou ao apagar.");
                break;
            case MenuAction.LeaveWithoutSaveState:
                CompleteLeaveAfterMenu(_pauseMenu?.PendingLeaveTarget ?? InGameMenuView.LeaveTarget.Library);
                break;
            case MenuAction.ResumeFromState:
                _pendingResumeOffer = false;
                var resumeSlot = GameSaveStateStore.GetResumeSlot(_session?.LoadedGamePath);
                string? resumeFail = null;
                if (resumeSlot < 0 || !TryLoadStateSlot(resumeSlot, out resumeFail))
                {
                    _pauseMenu?.NoteHint(resumeFail ?? "Save invalido.");
                    ClosePauseMenu(resume: true);
                    EnterGameplay();
                    break;
                }

                ClosePauseMenu(resume: true);
                EnterGameplay();
                break;
            case MenuAction.StartWithoutState:
                _pendingResumeOffer = false;
                ClosePauseMenu(resume: true);
                EnterGameplay();
                break;
            case MenuAction.CycleRomSource:
                CycleRomSource();
                _pauseMenu?.RefreshLibraryPane();
                break;
            case MenuAction.CloseOverlay:
                CloseOverlayMenu();
                break;
        }
    }

    private void ShowGamePicker()
    {
        try
        {
            if (_session == null || _picker == null)
                return;
            EnsureGamepadPoll();
            if (_session.Phase == CorePhase.Running && !_returningToMenu)
            {
                BeginReturnToLibrary();
                if (_overlayHidden)
                    return;
            }

            _pickerVisible = true;
            _loadingGame = false;
            _awaitingGameplayUnpause = false;
            TvGamePad.DiscardPendingUiDirection();
            _prevPadBits = PadState.UiBits;
            _pickerNavHold = 0;
            _pickerNavLast = UiNavDir.None;
            SetUiPollInterval(50);
            _lastLibraryScanMs = Environment.TickCount64;
            RequestLibraryScan(true);
            RefreshLibraryFooter();
            ShowUi(TvUiScreen.Library);
            _compositor?.SetContinuous(false);
            var win = Window.Instance;
            win.Show();
            win.Raise();
            _picker.Root.Raise();
            SyncShellInput();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("picker-show", ex);
            _pickerVisible = false;
            ShowUi(TvUiScreen.Boot);
            _bootSplash?.Show();
            _bootSplash?.SetPhase(
                UiLocale.Pick("Erro na biblioteca", "Library error", "Error en biblioteca"),
                ex.Message);
        }
    }

    private static bool AnyGameNeedsBoxCover(IReadOnlyList<GameEntry> games)
    {
        foreach (var g in games)
        {
            if (NetCoverCache.NeedsBoxDownload(g))
                return true;
        }

        return false;
    }

    private void PruneIncompleteCacheWithConfirm()
    {
        if (_networkPreparing)
        {
            _picker?.Notify(UiLocale.Pick("Aguarde o fim da transferência.",
                "Wait for the transfer to finish.", "Espere al transfer."));
            return;
        }

        var now = Environment.TickCount64;
        if (_clearPartialConfirmUntil == 0 || now > _clearPartialConfirmUntil)
        {
            _clearPartialConfirmUntil = now + 5000;
            _picker?.Notify(UiLocale.Pick(
                "OK outra vez em 5 s apaga TODOS os incompletos (.part). Perde retomadas.",
                "OK again within 5 s deletes ALL incomplete (.part). You lose resume data.",
                "OK otra vez en 5 s borra incompletos (.part). Pierde reanudación."));
            return;
        }

        _clearPartialConfirmUntil = 0;
        var n = RomSmartCache.PruneAllIncomplete(RomNetworkSettings.CacheRoot);
        _picker?.Notify(n > 0
            ? UiLocale.Pick($"Apagados {n} incompleto(s).", $"Deleted {n} incomplete.", $"Borrados {n} incompleto(s).")
            : UiLocale.Pick("Nenhum incompleto.", "No incomplete entries.", "Sin incompletos."));
    }

    private void ClearCoverCache()
    {
        if (CoverPipeline.Busy)
        {
            _picker?.Notify(UiLocale.Pick("Cancele ou conclua o download antes de limpar o cache.", "Cancel or finish the download before clearing the cache.", "Cancela o completa la descarga antes de borrar la caché."));
            return;
        }
        var now = Environment.TickCount64;
        if (_clearCoverConfirmUntil == 0 || now > _clearCoverConfirmUntil)
        {
            _clearCoverConfirmUntil = now + 5000;
            _picker?.Notify(UiLocale.Pick("Pressione OK novamente em até 5 segundos para confirmar. Apenas capas em cache serão apagadas.", "Press OK again within 5 seconds to clear cached covers only.", "Pulsa OK de nuevo en 5 segundos para borrar solo las carátulas en caché."));
            return;
        }
        _clearCoverConfirmUntil = 0;
        if (CoverPipeline.TryClear(ok =>
        {
            if (_appExiting) return;
            _picker?.Notify(ok ? UiStrings.CoverCacheCleared : "Não foi possível limpar o cache.");
            _picker?.RepaintCovers();
        })) _picker?.Notify(UiLocale.Pick("Limpando cache...", "Clearing cache…", "Borrando caché…"));
    }

    private void StartCoverDownload(bool onlySelected)
    {
        if (!LibraryUiStore.CoverArtEnabled)
        {
            _picker?.Notify(UiLocale.Pick("Capas desligadas (CAPAS > Capas).", "Cover art is off. Enable it in Covers.", "Las carátulas están desactivadas. Actívalas en Carátulas."));
            return;
        }

        if (_picker == null || _session == null)
            return;
        var games = new List<GameEntry>();
        if (onlySelected)
        {
            var one = _picker.SelectedGame;
            if (one == null)
            {
                _picker.Notify(UiLocale.Pick("Escolhe um jogo em JOGOS.", "Select a game in the library.", "Elige un juego en la biblioteca."));
                return;
            }

            games.Add(one.Value);
        }
        else
        {
            games.AddRange(_picker.Games);
        }

        if (CoverPipeline.Busy)
        {
            _picker.Notify(UiLocale.Pick("Ainda a baixar capas...", "Still downloading covers…", "Descargando carátulas…"));
            return;
        }

        _picker.Notify(onlySelected ? "A baixar capa..." : "A procurar capas em falta...");
        if (!CoverPipeline.TryStart(games, msg =>
            {
                if (_appExiting) return;
                _picker?.Notify(msg);
                _picker?.RepaintCovers();
            }, onProgress: () => { if (!_appExiting) _picker?.RepaintCoverProgress(); }))
            _picker.Notify(UiLocale.Pick("Nao foi possivel iniciar o download.", "Could not start the download.", "No se pudo iniciar la descarga."));
    }

    private void ShowUi(TvUiScreen screen)
    {
        _uiScreen = screen;
        _bootSplash?.Hide();
        _picker?.Hide();
        _status?.Hide();
        if (screen != TvUiScreen.Loading)
            _loadingOverlay?.Hide();
        switch (screen)
        {
            case TvUiScreen.Boot:
                _bootSplash?.Show();
                break;
            case TvUiScreen.Library:
                _picker?.Show();
                break;
            case TvUiScreen.Loading:
                break;
            case TvUiScreen.Hidden:
                break;
        }

        LayoutVisibleUi(Window.Instance.WindowSize);
        SyncShellInput();
    }

    /// <summary>ImageView de vídeo escondido fora de jogo; shell NUI mantém teclas.</summary>
    private void SyncShellInput()
    {
        if (_keyFocus == null)
            return;

        var gameFullscreen = _overlayHidden && _pauseMenu?.IsOpen != true;
        var warmupVideo = _loadingGame && _session?.Phase == CorePhase.Running;
        if (gameFullscreen)
        {
            ShowGameFullscreen();
            return;
        }

        if (warmupVideo)
        {
            try
            {
                _compositor?.EnsureWarmupVisible();
                Window.Instance.Show();
                Window.Instance.Raise();
                _compositor?.RaisePresentation();
                _keyFocus?.Show();
                _loadingOverlay?.Root.Raise();
            }
            catch (Exception ex)
            {
                HostDiag.Fail("shell-warmup-video", ex);
            }

            return;
        }

        try
        {
            _compositor?.HideForShell();
            Window.Instance.Show();
            Window.Instance.Raise();
            _keyFocus.Show();
            if (_pauseMenu?.IsOpen == true)
                _pauseMenu.Root.Raise();
            else if (_pickerVisible)
                _picker?.Root.Raise();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("shell-input", ex);
        }
    }

    private void LogRemoteKeyIfNeeded(string? name, int keyCode)
    {
        if (_remoteKeyLogBudget <= 0)
            return;
        var n = string.IsNullOrEmpty(name) ? "?" : name;
        HostDiag.Note($"remote {n}#{keyCode}");
        _remoteKeyLogBudget--;
    }

    private void LayoutVisibleUi(Size2D size)
    {
        if (_overlayHidden)
            _compositor?.Layout(size);
        _keyFocus?.Layout(size);
        switch (_uiScreen)
        {
            case TvUiScreen.Boot:
                _bootSplash?.Layout(size);
                break;
            case TvUiScreen.Library:
                _picker?.Layout(size);
                break;
            case TvUiScreen.Loading:
                _loadingOverlay?.Layout(size);
                break;
        }

        if (_pauseMenu?.IsOpen == true)
            _pauseMenu.Layout(size);
    }

    private void OnUiLocaleChanged()
    {
        _picker?.RefreshLocalizedChrome();
        _pauseMenu?.RefreshLocalized();
        RefreshLibraryFooter();
    }

    private float ComputeGameLoadProgress()
    {
        if (_session == null)
            return Math.Clamp(_loadingStuckTicks / 160f, 0.05f, 0.4f);
        if (_session.Phase == CorePhase.Running && _session.HasLoadedGame)
        {
            var frames = Math.Clamp(_session.FrameCount, 0, 90);
            return 0.55f + frames / 200f;
        }

        if (_session.LoadPending)
            return 0.28f;
        return _session.Phase switch
        {
            CorePhase.WaitingForRom => _session.HasLoadedGame ? 0.5f : 0.22f,
            CorePhase.Initializing or CorePhase.Wiring => 0.15f,
            _ => Math.Clamp(_loadingStuckTicks / 200f, 0.08f, 0.35f),
        };
    }

    private void UpdateBootSplash()
    {
        if (_session == null || _bootSplash == null)
            return;
        var phase = _session.Phase;
        var title = phase switch
        {
            CorePhase.Dlopen => UiLocale.Pick("A carregar PCSX TV", "Loading PCSX TV", "Cargando PCSX TV"),
            CorePhase.Wiring => UiLocale.Pick("A ligar video e som", "Wiring video and audio", "Conectando video y audio"),
            CorePhase.Initializing => UiLocale.Pick("A iniciar emulador", "Starting emulator", "Iniciando emulador"),
            CorePhase.Failed => UiLocale.Pick("Nao foi possivel iniciar", "Could not start", "No se pudo iniciar"),
            CorePhase.WaitingForRom => UiLocale.Pick("Biblioteca pronta", "Library ready", "Biblioteca lista"),
            _ => UiStrings.BootPreparing,
        };
        var detail = phase == CorePhase.Failed
            ? string.IsNullOrEmpty(_session.LastError)
                ? "Reabra a aplicacao ou reinstale o pacote"
                : _session.LastError
            : TvUiCopy.BootDetail(phase);
        if (phase == CorePhase.Initializing && _coreStartMs > 0)
        {
            var sec = Math.Max(0, (Environment.TickCount64 - _coreStartMs) / 1000);
            detail = $"{detail}\n{sec} s · {UiLocale.Pick("aguarde até ~60 s", "wait up to ~60 s", "espere hasta ~60 s")}";
        }

        if (phase is CorePhase.Dlopen or CorePhase.Wiring)
            detail += "\n" + _session.StatusLine();

        _bootSplash.SetPhase(title, detail);
        _bootSplash.SetProgress(TvUiCopy.BootProgress(phase, _bootPhase));
        if (phase == CorePhase.WaitingForRom && !_pickerVisible && !_loadingGame)
            ShowGamePicker();
        if (phase == CorePhase.Failed)
            _status?.Show();
    }

    private void MaybeAbortCoreLoadFailure()
    {
        if (!_loadingGame || _networkPreparing || _session == null || string.IsNullOrEmpty(_activeLoadPath))
            return;
        if (_session.Phase != CorePhase.WaitingForRom || _session.HasLoadedGame || _session.LoadPending)
            return;

        var note = _session.GameNote ?? "";
        if (note is "escolha um jogo")
            return;
        if (note.StartsWith("load falhou", StringComparison.OrdinalIgnoreCase)
            || note.StartsWith("sem retro", StringComparison.OrdinalIgnoreCase))
            OnGameLoadFailed(note);
    }

    private void OnGameLoadFailed(string? pickerMessage = null)
    {
        GameVideoProfileStore.Deactivate();
        _launchVideoGame = null;
        _session?.ApplyRenderProfile(RenderProfileStore.Current);
        ApplyPresentSettings();
        _coreLoadGraceUntilMs = 0;
        _loadVideoWarmup = false;
        _loadingGame = false;
        _activeLoadPath = null;
        _loadingOverlay?.Hide();
        HostDiag.NoteOnce("load-fail-ui",
            "load falhou stuck=" + _loadingStuckTicks + " " + (_session?.GameNote ?? ""));
        ShowGamePicker();
        var msg = pickerMessage ?? _session?.GameNote;
        if (!string.IsNullOrWhiteSpace(msg))
            _picker?.Notify(msg);
    }

    private void PollPickerInput()
    {
        var bits = PadState.UiBits;
        var edge = bits & ~_prevPadBits;
        _prevPadBits = bits;
        if (_picker == null || !_pickerVisible)
            return;

        var button = PadMenuButtons.FromEdge(edge);
        if (button == PadMenuAction.Back)
        {
            if (!TvNavThrottle.Duplicate(TvRemoteNav.PickerAction.Back, true))
            {
                if (_picker.IsEditing) _picker.CancelEdit();
                else _picker.LeavePage();
            }
            return;
        }
        _picker.ShowModifierGuide((bits & (1 << PadState.Select)) != 0);
        if (_picker.IsEditing)
        {
            int jump = TvNavigation.EditJump(_picker.OptionRow == 2, bits, edge);
            if (jump != 0) _picker.AdjustEdit(jump, 0);
            else if (TvUiNav.TickFromInput(ref _pickerNavHold, ref _pickerNavLast, out var edir) && !TvNavThrottle.DuplicateDirection(edir))
            {
                switch (edir)
                {
                    case UiNavDir.Up:
                        _picker.AdjustEdit(1, 0);
                        break;
                    case UiNavDir.Down:
                        _picker.AdjustEdit(-1, 0);
                        break;
                    case UiNavDir.Left:
                        _picker.AdjustEdit(0, -1);
                        break;
                    case UiNavDir.Right:
                        _picker.AdjustEdit(0, 1);
                        break;
                }
            }

            if (button == PadMenuAction.Confirm && !TvNavThrottle.Duplicate(TvRemoteNav.PickerAction.Confirm, true))
                ActivateLibraryRow();
            return;
        }

        if (_picker.Searching)
        {
            int key = TvNavigation.SearchShortcut(bits, edge);
            if (key >= 0) { _picker.PressSearchKey(key); return; }
        }
        if (TvNavigation.GameSettingsPressed(bits, edge) && _picker.CanPageGames)
        {
            if (!_networkPreparing) _picker.OpenShelfGameSettings();
            return;
        }

        if (TvNavigation.FavoritePressed(bits, edge) && _picker.Page == 0)
        {
            if (!_networkPreparing) _picker.ToggleShelfFavorite();
            return;
        }

        int letterDirection = TvNavigation.PadLetterDirection(bits, edge);
        if (letterDirection != 0 && _picker.CanPageGames)
        {
            if (!_networkPreparing) _picker.StepGameLetter(letterDirection);
            return;
        }

        int pageDirection = TvNavigation.PadPageDirection(bits, edge);
        if (pageDirection != 0 && _picker.Page != 0)
        {
            _picker.MovePage(pageDirection);
            return;
        }
        if (pageDirection != 0 && _picker.CanPageGames)
        {
            if (!_networkPreparing) _picker.StepGamePage(pageDirection);
            return;
        }

        if (TvUiNav.TickFromInput(ref _pickerNavHold, ref _pickerNavLast, out var dir) && !TvNavThrottle.DuplicateDirection(dir))
        {
            if (_networkPreparing) { _picker.Notify(UiLocale.Pick("Finalizando a transferência anterior.", "Finishing the previous transfer.", "Finalizando la transferencia anterior.")); return; }
            _picker.CompleteAnimationIfAny();
            switch (dir)
            {
                case UiNavDir.Up:
                    _picker.MoveRow(-1);
                    break;
                case UiNavDir.Down:
                    _picker.MoveRow(1);
                    break;
                case UiNavDir.Left:
                    _picker.MovePage(-1);
                    break;
                case UiNavDir.Right:
                    _picker.MovePage(1);
                    break;
            }
        }

        if (button == PadMenuAction.Confirm && !TvNavThrottle.Duplicate(TvRemoteNav.PickerAction.Confirm, true))
        {
            ActivateLibraryRow();
            return;
        }
        if (!_picker.CanPageGames) return;
        if ((bits & (1 << PadState.Select)) != 0 && (edge & (1 << PadState.Y)) != 0)
            CycleRenderProfile();
        if ((bits & (1 << PadState.Select)) != 0 && (edge & (1 << PadState.L)) != 0)
            CycleSampling();
        if ((bits & (1 << PadState.Select)) != 0 && (edge & (1 << PadState.R)) != 0)
            CycleRomSource();
    }

    private void CycleRenderProfile()
    {
        RenderProfileStore.CycleNext();
        _session?.ApplyRenderProfile(RenderProfileDefs.TvCoreProfile(RenderProfileStore.Current));
        ApplyPresentSettings();
        PersistVideoSettings();
        RefreshLibraryFooter();
        _pauseMenu?.RefreshVideoPane();
        HostDiag.Note("perfil render " + RenderProfileStore.Label);
    }

    private void CycleSampling()
    {
        VideoUpscaleStore.Cycle();
        ApplyPresentSettings();
        PersistVideoSettings();
        RefreshLibraryFooter();
    }

    private void CycleRomSource()
    {
        RomNetworkSettings.CycleMode();
        _picker?.SetGames(Array.Empty<GameEntry>());
        RequestLibraryScan(true);
        HostDiag.Note("rom fonte " + RomNetworkSettings.ModeLabel);
        RefreshLibraryFooter();
    }

    private void RefreshLibraryFooter()
    {
        _picker?.SetRenderFooter(
            RenderProfileStore.Label,
            RomNetworkSettings.ModeLabel);
        _picker?.SetControllerStatus(
            $"{UiLocale.Pick("Controle", "Controller", "Mando")} {TvGamePad.Status} js{EvdevPad.Devices} · {PadState.InputCompactLine}");
    }

    private void ApplyPresentSettings()
    {
        _compositor?.ApplySettings(RenderProfileStore.PresentSettings);
        ApplyHudMetricsPreference();
        if (_overlayHidden)
            _compositor?.Layout(Window.Instance.WindowSize);
    }

    private void PersistVideoSettings()
    {
        UserConfigStore.SaveVideoAndLibraryUi();
    }

    private void ApplyHudMetricsPreference() =>
        _compositor?.SetMetricsHud(LibraryUiStore.HudMetricsEnabled);

    private void ToggleHudMetrics()
    {
        LibraryUiStore.CycleHudMetrics();
        ApplyHudMetricsPreference();
        PersistVideoSettings();
    }

    private void RefreshPauseMenuSaveContext()
    {
        if (_session == null || _pauseMenu == null)
            return;
        var path = _session.LoadedGamePath;
        _pauseMenu.SetSaveStateContext(_session.SupportsSaveState, path);
    }

    private void HandleSaveStateToSlot()
    {
        if (_pauseMenu == null)
            return;
        var slot = _pauseMenu.PendingSlot;
        if (slot < 0)
        {
            _pauseMenu.NoteHint("Slot invalido.");
            return;
        }

        var leaving = _pauseMenu.ActiveSlotPick == InGameMenuView.SlotPickMode.Leave;
        if (TrySaveStateSlot(slot, out var saveNote))
        {
            if (leaving)
                CompleteLeaveAfterMenu(_pauseMenu.PendingLeaveTarget);
            else
            {
                RefreshPauseMenuSaveContext();
                _pauseMenu.ReturnToMain();
                _pauseMenu.NoteHint($"Slot {slot + 1} gravado.");
            }
        }
        else
            _pauseMenu.NoteHint(saveNote ?? "Falhou ao gravar.");
    }

    private bool TrySaveStateSlot(int slot, out string? note)
    {
        note = null;
        if (_session is not { Phase: CorePhase.Running })
        {
            note = "Fora do jogo.";
            return false;
        }

        if (slot is < 0 or >= GameSaveStateStore.SlotCount)
        {
            note = "Slot invalido.";
            return false;
        }

        var game = _session.LoadedGamePath;
        var file = GameSaveStateStore.StateFilePath(game, slot);
        if (string.IsNullOrEmpty(file))
        {
            note = "Sem pasta Data.";
            return false;
        }

        if (!_session.TrySaveStateFile(file, TimeSpan.FromSeconds(20)))
        {
            note = "Core nao gravou.";
            return false;
        }

        GameSaveStateStore.RecordLastSlot(game, slot);
        return true;
    }

    private bool TryLoadStateSlot(int slot, out string? note)
    {
        note = null;
        if (_session is not { Phase: CorePhase.Running })
        {
            note = "Fora do jogo.";
            return false;
        }

        if (slot is < 0 or >= GameSaveStateStore.SlotCount)
        {
            note = "Slot invalido.";
            return false;
        }

        var game = _session.LoadedGamePath;
        var file = GameSaveStateStore.StateFilePath(game, slot);
        if (!GameSaveStateStore.SlotExists(game, slot))
        {
            note = "Slot vazio.";
            return false;
        }

        if (!_session.TryLoadStateFile(file, TimeSpan.FromSeconds(20), out note))
            return false;

        GameSaveStateStore.RecordLastSlot(game, slot);
        return true;
    }

    private bool TryDeleteStateSlot(int slot, out string? note)
    {
        note = null;
        if (slot is < 0 or >= GameSaveStateStore.SlotCount)
        {
            note = "Slot invalido.";
            return false;
        }

        var game = _session?.LoadedGamePath;
        if (!GameSaveStateStore.TryDeleteSlot(game, slot))
        {
            note = "Nao apagou.";
            return false;
        }

        note = $"Slot {slot + 1} apagado.";
        return true;
    }

    private void CompleteLeaveAfterMenu(InGameMenuView.LeaveTarget target)
    {
        ClosePauseMenu(resume: false);
        if (target == InGameMenuView.LeaveTarget.ExitApp)
            ExitApp();
        else
            BeginReturnToLibrary();
    }

    private void OfferResumeFromSaveState()
    {
        if (_session == null || _pauseMenu == null)
        {
            EnterGameplay();
            return;
        }

        _pendingResumeOffer = true;
        _overlayHidden = false;
        PadState.ClearTransientInput();
        _prevPadBits = PadState.UiBits;
        _session.SetEmulationPaused(true);
        _compositor?.OnPauseMenu();
        RefreshPauseMenuSaveContext();
        _pauseMenu.OpenResumeOffer(_session.LoadedGamePath);
        try
        {
            Window.Instance.Show();
            Window.Instance.Raise();
            _pauseMenu.Root.RaiseToTop();
            _keyFocus?.Show();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("resume-offer", ex);
            _pendingResumeOffer = false;
            EnterGameplay();
        }
    }

    private void OpenLeaveConfirm(InGameMenuView.LeaveTarget target)
    {
        if (_pauseMenu == null || _session == null || _session.Phase != CorePhase.Running)
            return;
        PadState.ClearTransientInput();
        _prevPadBits = PadState.UiBits;
        _session.SetEmulationPaused(true);
        _compositor?.OnPauseMenu();
        RefreshPauseMenuSaveContext();
        _pauseMenu.OpenLeaveConfirm(target);
        try
        {
            Window.Instance.Show();
            Window.Instance.Raise();
            _pauseMenu.Root.RaiseToTop();
            _keyFocus?.Show();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("leave-confirm", ex);
        }
    }

    private bool HandlePickerRemote(string? name, int keyCode)
    {
        if (!_pickerVisible)
            return false;

        if (TvRemoteNav.IsBlue(name, keyCode) && _picker?.Page == 0)
        {
            if (!_networkPreparing && _picker.CanPageGames) _picker.FocusAlphabet();
            return true;
        }

        int pageDirection = TvRemoteNav.LibraryPageDirection(name, keyCode);
        if (pageDirection != 0 && _picker?.CanPageGames == true)
        {
            if (!_networkPreparing && !TvNavThrottle.ShouldSkipNavStep())
                _picker.StepGamePage(pageDirection);
            return true;
        }

        var action = TvRemoteNav.MapLibrary(name, keyCode);
        if (action == TvRemoteNav.PickerAction.None)
            return false;

        _picker?.CompleteAnimationIfAny();
        switch (action)
        {
            case TvRemoteNav.PickerAction.Up:
                if (_picker?.IsEditing == true)
                {
                    if (TvNavThrottle.ShouldSkipEditStep() || TvNavThrottle.Duplicate(action, false))
                        return true;
                    _picker.AdjustEdit(1, 0);
                    return true;
                }

                if (TvNavThrottle.ShouldSkipNavStep() || TvNavThrottle.Duplicate(action, false))
                    return true;
                _picker?.MoveRow(-1);
                return true;
            case TvRemoteNav.PickerAction.Down:
                if (_picker?.IsEditing == true)
                {
                    if (TvNavThrottle.ShouldSkipEditStep() || TvNavThrottle.Duplicate(action, false))
                        return true;
                    _picker.AdjustEdit(-1, 0);
                    return true;
                }

                if (TvNavThrottle.ShouldSkipNavStep() || TvNavThrottle.Duplicate(action, false))
                    return true;
                _picker?.MoveRow(1);
                return true;
            case TvRemoteNav.PickerAction.Left:
                if (_picker?.IsEditing == true)
                {
                    if (TvNavThrottle.ShouldSkipEditStep() || TvNavThrottle.Duplicate(action, false))
                        return true;
                    _picker.AdjustEdit(0, -1);
                    return true;
                }

                if (TvNavThrottle.ShouldSkipNavStep() || TvNavThrottle.Duplicate(action, false))
                    return true;
                _picker?.MovePage(-1);
                return true;
            case TvRemoteNav.PickerAction.Right:
                if (_picker?.IsEditing == true)
                {
                    if (TvNavThrottle.ShouldSkipEditStep() || TvNavThrottle.Duplicate(action, false))
                        return true;
                    _picker.AdjustEdit(0, 1);
                    return true;
                }

                if (TvNavThrottle.ShouldSkipNavStep() || TvNavThrottle.Duplicate(action, false))
                    return true;
                _picker?.MovePage(1);
                return true;
            case TvRemoteNav.PickerAction.Confirm:
                if (TvNavThrottle.ShouldSkipConfirm() || TvNavThrottle.Duplicate(action, false))
                    return true;
                ActivateLibraryRow();
                return true;
            case TvRemoteNav.PickerAction.Back:
                if (TvNavThrottle.Duplicate(action, false)) return true;
                if (_picker?.IsEditing == true)
                {
                    _picker.CancelEdit();
                    return true;
                }

                return _picker?.LeavePage() == true;
            case TvRemoteNav.PickerAction.Menu:
                _picker?.ShowPage(5);
                return true;
            default:
                return false;
        }
    }

    private void ActivateLibraryRow()
    {
        if (_picker == null) return;
        if (_picker.IsAboutOpen || _picker.BackFocused)
        {
            _picker.LeavePage();
            return;
        }
        if (_picker.Page != 3 || _picker.OptionRow != 5) _clearCoverConfirmUntil = 0;
        if (_picker.Page != 4 || _picker.OptionRow != 6) _clearPartialConfirmUntil = 0;
        switch (_picker.Page)
        {
            case 0:
                switch (_picker.ConfirmLibrary())
                {
                    case LibraryCommand.Play: LaunchSelectedGame(); break;
                    case LibraryCommand.Refresh:
                        // Coalesce repeated OK while a background scan is running.
                        _picker.SetRefreshing(true);
                        RequestLibraryScan(true);
                        break;
                    case LibraryCommand.Exit: ExitApp(); break;
                }
                break;
            case 1:
                if (_picker.OptionRow == 0)
                {
                    CycleRomSource();
                    RefreshLibraryFooter();
                }
                else if (_picker.OptionRow == 3)
                {
                    ReloadAfterNetEdit();
                    _picker.RefreshNetPage();
                    _picker.Notify(UiLocale.Pick("Atualizando biblioteca...", "Refreshing library…", "Actualizando la biblioteca…"));
                }
                else if (_picker.OptionRow == 4)
                {
                    RequestLibraryScan(true);
                    _picker.Notify(UiLocale.Pick("Testando servidor...", "Testing server…", "Probando el servidor…"));
                }
                else if (_picker.ToggleNetEdit())
                    ReloadAfterNetEdit();
                break;
            case 2:
                var option = _picker.ActivateVideoSelection();
                if (option.HasValue)
                {
                    if (!_picker.AppliedChoice) VideoOptionCatalog.Cycle(option.Value);
                    if (VideoOptionCatalog.Get(option.Value).Policy != VideoOptionPolicy.Immediate)
                        _session?.ApplyRenderProfile(RenderProfileStore.Current);
                    ApplyPresentSettings();
                    PersistVideoSettings();
                    RefreshLibraryFooter();
                }
                _picker.RefreshVideoPage();
                break;
            case 3:
                switch (_picker.OptionRow)
                {
                    case 0:
                        LibraryUiStore.CycleCoverArt();
                        if (!LibraryUiStore.CoverArtEnabled) CoverPipeline.Cancel();
                        break;
                    case 1: LibraryUiStore.CycleCoverLayout(); break;
                    case 2: StartCoverDownload(onlySelected: true); break;
                    case 3: StartCoverDownload(onlySelected: false); break;
                    case 4: CoverPipeline.Cancel(); _picker.Notify(UiLocale.Pick("Cancelamento solicitado.", "Cancellation requested.", "Cancelación solicitada.")); break;
                    case 5: ClearCoverCache(); break;
                }
                _picker.RefreshMenuPage();
                break;
            case 4:
                switch (_picker.OptionRow)
                {
                    case 0: RomCacheSettings.CycleLimit(); break;
                    case 1: RomCacheSettings.CycleDestination(); break;
                    case 2: RomCacheSettings.ToggleLru(); break;
                    case 3: RomCacheSettings.ToggleResume(); break;
                    case 4:
                        RomSmartCache.EvictToHalf(RomNetworkSettings.CacheRoot);
                        _picker.Notify(UiLocale.Pick("Cache reduzido.", "Cache trimmed.", "Cache reducido."));
                        break;
                    case 5:
                    {
                        var n = RomSmartCache.PruneStalePartials(RomNetworkSettings.CacheRoot, TimeSpan.FromDays(7));
                        _picker.Notify(n > 0
                            ? UiLocale.Pick($"Removidos {n} parcial(is) com mais de 7 dias.",
                                $"Removed {n} partial(s) older than 7 days.",
                                $"Eliminados {n} parcial(es) de más de 7 días.")
                            : UiLocale.Pick("Nenhum parcial antigo.", "No old partials.", "Sin parciales antiguos."));
                        break;
                    }
                    case 6:
                        PruneIncompleteCacheWithConfirm();
                        break;
                }

                UserConfigStore.SaveAll();
                _picker.RefreshStoragePage();
                break;
            case 5:
                switch (_picker.OptionRow)
                {
                    case 0: LibraryUiStore.CycleAutoRefresh(); break;
                    case 1:
                        _picker.ConfirmLanguage();
                        break;
                    case 2: UserConfigStore.SaveAll(); _picker.Notify(UiStrings.SettingsSaved); break;
                    case 3: _picker.ShowAbout(); break;
                    case 4: case 5: ControllerModes.Cycle(_picker.OptionRow - 4); break;
                }
                _picker.RefreshMenuPage();
                break;
        }
    }

    // All filesystem and HTTP catalog work is serialized off the NUI main loop.
    private void RequestLibraryScan(bool force)
    {
        if (_session == null || _appExiting) return;
        if (force) _scanVersion++;
        if (_scanBusy)
        {
            if (force) _scanPending = true;
            return;
        }
        _scanBusy = true;
        _lastLibraryScanMs = Environment.TickCount64;
        var version = _scanVersion;
        var session = _session;
        new System.Threading.Thread(() =>
        {
            IReadOnlyList<GameEntry>? games = null;
            try
            {
                if (force) RomHttpCatalog.RequestRefresh();
                games = session.ListGames();
            }
            catch (Exception ex) { HostDiag.Fail("library-scan", ex); }
            ElmSharp.EcoreMainloop.PostAndWakeUp(() =>
            {
                try
                {
                    _scanBusy = false;
                    if (!_scanPending) _picker?.SetRefreshing(false);
                    if (_appExiting) return;
                    if (version == _scanVersion && _pickerVisible && _picker != null)
                    {
                        if (games != null) _picker.SetGames(games, force);
                        var error = RomHttpCatalog.LastError;
                        _picker.Notify(games == null ? "Falha ao atualizar biblioteca." :
                            RomNetworkSettings.NetworkEnabled && !string.IsNullOrEmpty(error)
                                ? "Falha na rede · " + error : $"Biblioteca atualizada · {games.Count} jogo(s).");
                    }
                }
                catch (Exception ex)
                {
                    HostDiag.FailOnce("library-scan-ui", ex);
                }
                if (_scanPending)
                {
                    _scanPending = false;
                    RequestLibraryScan(true);
                }
            });
        }) { IsBackground = true, Name = "library-scan" }.Start();
    }

    private void ReloadAfterNetEdit()
    {
        RequestLibraryScan(true);
        RefreshLibraryFooter();
    }

    private void LaunchSelectedGame()
    {
        if (_session == null || _picker == null || !_picker.HasGames)
            return;
        if (_loadingGame)
        {
            _picker.Notify(UiLocale.Pick("Já a carregar — aguarde ou Volta para cancelar.", "Already loading. Wait or press Back to cancel.", "Cargando. Espera o pulsa Volver para cancelar."));
            return;
        }

        if (_networkPreparing) { _picker.Notify(UiLocale.Pick("Finalizando a transferência anterior.", "Finishing the previous transfer.", "Finalizando la transferencia anterior.")); return; }
        _picker.CompleteAnimationIfAny();
        var game = _picker.SelectedGame;
        if (game == null)
            return;

        PadState.ClearTransientInput();
        _scanVersion++;
        _returningToMenu = false;
        _activeLoadPath = null;
        _loadingGame = true;
        _pickerVisible = false;
        _loadVideoWarmup = false;
        _loadingStuckTicks = 0;
        _coreLoadGraceUntilMs = Environment.TickCount64 + 90 * 60 * 1000;
        _session.SetEmulationPaused(true, freezeRun: false);
        _picker.ReleaseHeavyAssets();
        _launchVideoGame = game.Value;
        ShowUi(TvUiScreen.Loading);
        _loadingOverlay?.Show(game.Value.DisplayName);
        var path = game.Value.Path;
        if (RomNetMaterializer.IsNetworkPath(path))
        {
            if (string.IsNullOrEmpty(game.Value.DataBinUrl) && RomHttpCatalog.KnowsNoDataBin(path))
            {
                _loadingGame = false;
                ShowUi(TvUiScreen.Library);
                _pickerVisible = true;
                _picker?.Show();
                _picker?.Notify(UiStrings.MissingBinOnServer(RomHttpCatalog.ServerRoot));
                return;
            }

            try { _romTransfer?.Cancel(); } catch { /* ok */ }
            _networkPreparing = true;
            _networkTransferStartMs = Environment.TickCount64;
            RomNetDownloadProgress.Reset();
            var transferGen = ++_romTransferGen;
            var transfer = new System.Threading.CancellationTokenSource();
            _romTransfer = transfer;
            var entry = game.Value;
            _loadingOverlay?.SetTransferMode(true);
            UpdateNetworkTransferOverlay();
            new System.Threading.Thread(() =>
            {
                var ok = false;
                var note = "";
                var localPath = "";
                try
                {
                    ok = RomNetMaterializer.TryPrepare(entry.Path, out var local, out note, transfer.Token, entry.DataBinUrl);
                    localPath = local;
                }
                catch (Exception ex)
                {
                    HostDiag.Fail("rom-transfer", ex);
                    note = ex.Message;
                }
                finally
                {
                    RomNetDownloadProgress.Reset();
                }

                var gen = transferGen;
                ElmSharp.EcoreMainloop.PostAndWakeUp(() => FinishNetworkTransfer(gen, ok, note, transfer, localPath));
            }) { IsBackground = true, Name = "rom-transfer" }.Start();
            return;
        }
        _coreLoadGraceUntilMs = Environment.TickCount64 + 45_000;
        StartPreparedGame(path);
    }

    private bool InCoreLoadGracePeriod() =>
        _loadingGame && Environment.TickCount64 < _coreLoadGraceUntilMs;

    private void MaybeForceVideoVisibleWhileLoading()
    {
        if (_session == null || _compositor == null)
            return;
        if (!_session.Video.HasPixelData || _session.FrameCount < 12)
            return;
        if (_compositor is { HasDrawn: true, ResourceReady: true })
            return;

        if (_compositor.UrlBound && _compositor.TexUpdates >= 2)
        {
            _compositor.ForceDeemVisibleForTv();
            return;
        }

        if (_loadingStuckTicks < 220)
            return;

        HostDiag.NoteOnce("video-force-visible", "loading timeout — forçar NUI");
        _compositor.ForceDeemVisibleForTv();
    }

    private void UpdateNetworkTransferOverlay()
    {
        var bytes = RomNetDownloadProgress.Bytes;
        var total = RomNetDownloadProgress.TotalBytes;
        var label = RomNetDownloadProgress.Label;
        var mb = bytes / (1024.0 * 1024.0);
        var line = UiLocale.Pick("Transferindo", "Downloading", "Descargando") + " " + label + "…";
        if (bytes > 0)
        {
            line += total is > 0
                ? $"  {mb:0.0} / {total.Value / (1024.0 * 1024.0):0.0} MB"
                : $"  {mb:0.0} MB";
        }

        _loadingOverlay?.SetStatus(line);
        if (total is > 0)
            _loadingOverlay?.SetProgress((float)bytes / total.Value);
    }

    private void FinishNetworkTransfer(int transferGen, bool ok, string note, System.Threading.CancellationTokenSource transfer, string localPath)
    {
        if (transferGen != _romTransferGen)
        {
            transfer.Dispose();
            HostDiag.NoteOnce("net-transfer-stale", "callback rede ignorado gen=" + transferGen);
            return;
        }

        _loadingOverlay?.SetTransferMode(false);
        var cancelled = transfer.IsCancellationRequested;
        _networkPreparing = false;
        if (ReferenceEquals(_romTransfer, transfer))
            _romTransfer = null;
        try { transfer.Dispose(); } catch { /* ok */ }

        if (_appExiting)
            return;

        HostDiag.Note("net-transfer fim ok=" + ok + " cancel=" + cancelled + " note=" + note);

        if (cancelled)
        {
            _loadingGame = false;
            ShowGamePicker();
            _picker?.Notify(UiLocale.Pick("Transferência cancelada.", "Transfer cancelled.", "Transferencia cancelada."));
            return;
        }

        if (!_loadingGame)
            return;

        if (!ok || string.IsNullOrWhiteSpace(localPath))
        {
            var msg = string.IsNullOrWhiteSpace(note)
                ? UiLocale.Pick("Falha na transferência (rede ou Smart Cache).", "Transfer failed (network or cache).", "Fallo en transferencia.")
                : note;
            if (msg.Contains("Não foi possível baixar", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("Faixa ausente", StringComparison.OrdinalIgnoreCase)
                || msg.Equals("Cancelado", StringComparison.OrdinalIgnoreCase))
            {
                msg += "\n" + UiLocale.Pick(
                    "Se parou perto do fim: era tempo limite de 8 min (corrigido). Tente outra vez — retoma do .part.",
                    "If it stopped near the end: 8 min timeout (fixed). Try again — resumes from .part.",
                    "Si paró al final: límite 8 min (corregido). Reintente — reanuda desde .part.");
            }

            FailNetworkTransfer(msg);
            return;
        }

        _loadingStuckTicks = 0;
        _coreLoadGraceUntilMs = Environment.TickCount64 + 45_000;
        _loadingOverlay?.SetStatus(UiLocale.Pick(
            "ROM na TV — a carregar no emulador…",
            "ROM on device — loading emulator…",
            "ROM en la TV — cargando emulador…"));
        _loadingOverlay?.SetProgress(0.15f);
        StartPreparedGame(localPath);
    }

    private void FailNetworkTransfer(string message)
    {
        _coreLoadGraceUntilMs = 0;
        _loadVideoWarmup = false;
        _loadingGame = false;
        _activeLoadPath = null;
        _networkPreparing = false;
        var root = RomNetworkSettings.CacheRoot;
        var free = RomStorageSpace.GetAvailableBytes(root);
        if (free is > 0 and < 80 * 1024 * 1024)
        {
            message += "\n" + UiLocale.Pick(
                $"Pouco espaço no disco da TV ({RomStorageSpace.FormatMegabytes(free)}). ARMAZ. → limpar parciais.",
                $"Low TV disk space ({RomStorageSpace.FormatMegabytes(free)}). STORAGE → clear partials.",
                $"Poco espacio en disco ({RomStorageSpace.FormatMegabytes(free)}). ARMAZ. → limpiar.");
        }

        if (message.Contains("Faixa ausente", StringComparison.OrdinalIgnoreCase)
            || message.Contains("404", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Não foi possível baixar", StringComparison.OrdinalIgnoreCase))
            message = UiStrings.MissingBinOnServer(RomHttpCatalog.ServerRoot) + "\n\n" + message;
        _loadingOverlay?.SetStatus(UiLocale.Pick("Rede / cache", "Network / cache", "Red / caché"));
        _loadingOverlay?.SetDetail(message);
        ShowGamePicker();
        _picker?.Notify(message);
    }

    private void StartPreparedGame(string path)
    {
        if (_session == null) return;
        if (string.IsNullOrWhiteSpace(path))
        {
            OnGameLoadFailed("ROM inválida.");
            return;
        }

        if (!RomNetMaterializer.IsNetworkPath(path) && !File.Exists(path))
        {
            OnGameLoadFailed("Ficheiro não encontrado na TV:\n" + path);
            return;
        }

        var phase = _session.Phase;
        if (phase is not (CorePhase.WaitingForRom or CorePhase.Ready or CorePhase.Running))
        {
            OnGameLoadFailed($"Emulador ocupado ({phase}). Aguarde e tente outra vez.");
            HostDiag.Note("RequestLoadGame bloqueado fase=" + phase);
            return;
        }

        if (_launchVideoGame is GameEntry game)
            GameVideoProfileStore.Activate(game);
        _session.ApplyRenderProfile(RenderProfileStore.Current);
        ApplyPresentSettings();
        _activeLoadPath = path;
        if (!_session.RequestLoadGame(path))
        {
            _activeLoadPath = null;
            OnGameLoadFailed($"Não foi possível pedir o load (fase {_session.Phase}).");
            HostDiag.Note("RequestLoadGame falhou fase=" + _session.Phase);
            return;
        }

        _loadingStuckTicks = 0;
        if (_session.Phase == CorePhase.Running)
        {
            _overlayHidden = false;
            _compositor?.ExitFullscreen();
            _compositor?.SetContinuous(false);
            _returningToMenu = false;
        }
    }

    private void ExitApp()
    {
        _appExiting = true;
        HostDiag.Note("sair");
        try
        {
            ShutdownAll();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("ExitApp", ex);
        }

        Application.Current.Exit();
    }

    private void ToggleDebugOverlay()
    {
        if (_status == null)
            return;
        if (_overlayHidden)
        {
            RestorePinkShell();
            RefreshFromSession();
        }
        else
        {
            HideDebugOverlay();
        }
    }
}
