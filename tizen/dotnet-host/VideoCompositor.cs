using System;
using System.IO;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>
/// Vídeo na janela NUI (QN90B). <see cref="GLWindow"/> é outra superfície:
/// o core/som correm, mas o utilizador vê preto. GL fica para testes futuros (GLView).
/// </summary>
internal sealed class VideoCompositor
{
    private readonly VideoFrameBuffer _buffer;
    private NuiVideoPresenter? _nui;
    private GLWindow? _gl;
    private GlVideoPresenter? _glVideo;
    private ActiveBackend _active = ActiveBackend.None;
    private string _dataDir = "";

    /// <summary>GLWindow no tizen90 TV não compõe com NUI — imagem invisível.</summary>
    private const bool ForceNuiOnTv = true;

    private enum ActiveBackend
    {
        None,
        Gl,
        Nui,
    }

    internal VideoCompositor(VideoFrameBuffer buffer) => _buffer = buffer;

    internal bool HasDrawn =>
        _active == ActiveBackend.Nui
            ? _nui is { HasDrawn: true }
            : _glVideo is { HasDrawn: true } || _nui is { HasDrawn: true };

    internal bool ResourceReady => _nui is { ResourceReady: true };

    internal int PresentFps => _nui?.PresentFps ?? 0;

    internal int TexUpdates => _nui?.TexUpdates ?? 0;

    internal bool UrlBound => _nui is { UrlBound: true };

    internal void ForceDeemVisibleForTv() => _nui?.ForceDeemVisible();

    internal void LoadPreference(string dataDir)
    {
        _dataDir = dataDir ?? "";
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            var path = System.IO.Path.Combine(_dataDir, "tv-video-backend.txt");
            var wantGl = File.Exists(path) &&
                         File.ReadAllText(path).Trim().Equals("gl", StringComparison.OrdinalIgnoreCase);
            if (wantGl && ForceNuiOnTv)
                HostDiag.Note("tv pediu GL mas QN90B usa NUI (GL=fundo preto)");
            if (!File.Exists(path))
                PersistNui();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("tv-video-backend", ex);
        }
    }

    private void PersistNui()
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            var path = System.IO.Path.Combine(_dataDir, "tv-video-backend.txt");
            File.WriteAllText(path, "nui\n");
        }
        catch (Exception ex)
        {
            HostDiag.Fail("tv-video-backend-save", ex);
        }
    }

    internal void Attach(Window main)
    {
        _nui = new NuiVideoPresenter(_buffer);
        main.Add(_nui.Root);
        _nui.Root.Hide();
        HostDiag.Note("video NUI (TV)");
    }

    internal void ApplySettings(VideoPresentSettings settings)
    {
        _nui?.ApplySettings(settings);
        _glVideo?.ApplySettings(settings);
    }

    internal void RequestStop()
    {
        _nui?.RequestStop();
        _glVideo?.RequestStop();
    }

    internal void Layout(Size2D size) => _nui?.Layout(size);

    internal void EnterFullscreen()
    {
        var size = Window.Instance.WindowSize;
        TeardownGl();
        try
        {
            Window.Instance.BackgroundColor = Color.Black;
            Window.Instance.Show();
            Window.Instance.Raise();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("shell-raise", ex);
        }

        if (_nui == null)
            return;
        _nui.Layout(size);
        _nui.SetContinuous(true);
        _nui.Show();
        _nui.NudgeRender();
        try
        {
            _nui.Root.RaiseToTop();
        }
        catch
        {
            _nui.Root.Raise();
        }

        _active = ActiveBackend.Nui;
        HostDiag.Note("video modo NUI");
    }

    internal void ExitFullscreen()
    {
        _nui?.SetContinuous(false);
        _nui?.Hide();
        _nui?.ResetSession();
        _glVideo?.SetContinuous(false);
        _gl?.Hide();
        _active = ActiveBackend.None;
        try
        {
            Window.Instance.BackgroundColor = UiTheme.Bg;
        }
        catch
        {
            // best-effort
        }
    }

    internal void SetCoreFps(double fps) => _nui?.SetCoreFps(fps);

    internal void SetContinuous(bool on)
    {
        _nui?.SetContinuous(on);
        _glVideo?.SetContinuous(on);
    }

    internal void NudgeRender()
    {
        if (_active == ActiveBackend.Gl)
        {
            _glVideo?.NudgeRender();
            return;
        }

        // Durante loading a shell chama HideForShell (Active=None); o core já envia frames.
        _nui?.NudgeRender();
    }

    internal void RecoverVideo() => _nui?.RecoverVideo();

    internal void TickAutoProbe()
    {
    }

    internal void ToggleMetricsHud()
    {
        if (_active == ActiveBackend.Gl)
            _glVideo?.ToggleMetricsHud();
        else
            _nui?.ToggleMetricsHud();
    }

    internal void SetMetricsHud(bool on)
    {
        _nui?.SetMetricsHud(on);
        _glVideo?.SetMetricsHud(on);
    }

    internal void HideForShell()
    {
        _nui?.Hide();
        _gl?.Hide();
    }

    /// <summary>Pré-aquece o NUI atrás do overlay de loading (continua a receber frames do core).</summary>
    internal void EnsureWarmupVisible()
    {
        if (_nui == null)
            return;
        var size = Window.Instance.WindowSize;
        _nui.Layout(size);
        _nui.SetContinuous(true);
        _nui.Show();
        _nui.NudgeRender();
        _active = ActiveBackend.Nui;
    }

    internal void RaisePresentation()
    {
        if (_nui == null)
            return;
        try
        {
            _nui.Root.RaiseToTop();
        }
        catch
        {
            _nui.Root.Raise();
        }
    }

    internal void TeardownGl()
    {
        _glVideo?.RequestStop();
        _glVideo = null;
        if (_gl == null)
            return;
        try
        {
            _gl.SetOpaqueState(false);
            _gl.Hide();
            _gl.Destroy();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("gl-destroy", ex);
        }

        _gl = null;
    }

    internal void OnPauseMenu()
    {
        _nui?.SetContinuous(false);
        // Keep the frozen frame below the pause panel for live previews.
        _nui?.Show();
        _glVideo?.SetContinuous(false);
        try
        {
            _gl?.Lower();
            _gl?.Hide();
        }
        catch
        {
            // best-effort
        }
    }

    internal void OnPauseMenuClosed(bool resumeGameVideo)
    {
        if (!resumeGameVideo || _active != ActiveBackend.Nui)
            return;
        try
        {
            _nui?.Show();
            _nui?.SetContinuous(true);
            _nui?.Root.Raise();
            _nui?.NudgeRender();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("pause-video-resume", ex);
        }
    }
}