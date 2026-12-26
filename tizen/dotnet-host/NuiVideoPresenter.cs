using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>Libretro frames on the main NUI window (no GLWindow — avoids Samsung TV backgrounding the shell).</summary>
internal sealed class NuiVideoPresenter
{
    private readonly ImageView _view;
    private readonly VideoFrameBuffer _buffer;
    private PixelBuffer? _pixel;
    private Texture? _texture;
    private NuiTextureUrlLease? _urlLease;
    private PixelData? _boundPixelFrame;
    private byte[]? _rgba;
    private readonly PicturePipeline _effects = new();
    private byte[]? _raw;
    private byte[]? _cropped;
    private readonly VideoPresentationState _state = new();
    private long _minimumSession;
    private float _aspect = 4f / 3f;
    private VideoViewportRect _crop;
    private int _fw;
    private int _fh;
    private int _layoutW;
    private int _layoutH;
    private VideoPresentSettings _present = RenderProfileDefs.Present(RenderProfile.Balanced);
    private byte[]? _hudFrame;
    private bool _hudMetrics;
    private readonly VideoPerformanceMetrics _metrics = new();
    private double _coreFps = 60;
    internal void SetCoreFps(double fps) => _coreFps = fps;
    private volatile bool _continuous;
    private volatile bool _stopped;
    private bool _urlLive;
    private string _liveUrl = "";
    private string _samplingUrl = "";
    private int _samplingMode = -1;
    private int _shaderKey = -1;
    private double _nextPresentTimeMs;
    private int _fpsFrames;
    private long _fpsWindowMs = Environment.TickCount64;
    private int _fpsShown;
    private int _resourceNudge;
    private int _presentationFailures;
    private bool _deemedVisible;

    private const int TvVisibleTexUpdates = 3;

    internal volatile int DrawnFrames;
    internal volatile int GlInitOk;
    internal volatile int TexUpdates;

    internal NuiVideoPresenter(VideoFrameBuffer buffer)
    {
        _buffer = buffer;
        _view = new ImageView
        {
            BackgroundColor = Color.Black,
            FittingMode = FittingModeType.Fill,
            SynchronousLoading = true,
            Focusable = false,
            PivotPoint = PivotPoint.TopLeft,
            ParentOrigin = ParentOrigin.TopLeft,
            PositionUsesPivotPoint = true,
        };
        GlInitOk = 1;
        HostDiag.Note("video NUI ok");
    }

    internal View Root => _view;
    internal bool HasDrawn => _urlLive && TexUpdates > 0 && DrawnFrames > 0;
    internal int PresentFps => _fpsShown;
    internal bool ResourceReady => _deemedVisible;

    internal bool UrlBound => _urlLive;

    internal void ApplySettings(VideoPresentSettings settings)
    {
        if (_present.Matches(settings))
            return;
        if (_present.MaxPresentFps != settings.MaxPresentFps)
            _nextPresentTimeMs = 0;
        _present = settings;
        // Re-render the retained raw frame so filters take effect while the core is paused.
        _state.InvalidateSettings();
        _nextPresentTimeMs = 0;
        ApplyFittingMode();
        ApplyDaliSampling();
        ApplyPresentGeometry();
        NudgeRender();
    }

    private void ApplyFittingMode()
    {
        // The viewport already applies the selected aspect ratio. Fill it so
        // PS1 non-square pixels (for example 512x240) display as the selected 4:3.
        _view.FittingMode = FittingModeType.Fill;
    }

    private static SamplingModeType ResolveSamplingMode(VideoPresentSettings present)
    {
        var mode = present.Sampling;
        if (mode == TvUpscaleSampling.Auto)
        {
            return present.Filter == TextureFilterMode.Nearest
                ? SamplingModeType.Nearest
                : SamplingModeType.Linear;
        }

        return mode switch
        {
            TvUpscaleSampling.Nearest => SamplingModeType.Nearest,
            TvUpscaleSampling.Linear or TvUpscaleSampling.SharpLinear => SamplingModeType.Linear,
            _ => SamplingModeType.BoxThenLinear,
        };
    }

    internal static void SetSampling(ImageView image, string url, VideoPresentSettings settings, int w = 0, int h = 0)
    {
        var mode = (int)ResolveSamplingMode(settings);
        var fit = (int)VisualFittingModeType.Fill;
        var map = new PropertyMap();
        map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
        map.Add(ImageVisualProperty.URL, new PropertyValue(url));
        map.Add(ImageVisualProperty.SamplingMode, new PropertyValue(mode));
        map.Add(ImageVisualProperty.FittingMode, new PropertyValue(fit));
        if (settings.Effects.Gpu != 0 && w > 0 && h > 0)
        {
            var shader = new PropertyMap();
            shader.Add(Visual.ShaderProperty.FragmentShader, new PropertyValue(TvFragment.Source(settings.Effects.Gpu, w, h, settings.Effects.Compare)));
            map.Add(Visual.Property.Shader, new PropertyValue(shader));
        }
        image.Image = map;
    }

    private void ApplyDaliSampling()
    {
        if (string.IsNullOrEmpty(_liveUrl))
            return;
        try
        {
            var mode = (int)ResolveSamplingMode(_present);
            var shaderKey = _present.Effects.Gpu * 2 + (_present.Effects.Compare ? 1 : 0);
            if (_samplingUrl == _liveUrl && _samplingMode == mode && _shaderKey == shaderKey)
                return;
            SetSampling(_view, _liveUrl, _present, _crop.Width, _crop.Height);
            _shaderKey = shaderKey;
            _samplingUrl = _liveUrl;
            _samplingMode = mode;
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("nui-sampling", ex);
            if (_present.Effects.Gpu != 0)
            {
                PictureStore.Set(VideoOptionId.Gpu, 0, false);
                _present.Effects = _present.Effects with { Gpu = 0 };
                SetSampling(_view, _liveUrl, _present);
                _shaderKey = -1;
            }
        }
    }

    internal void ToggleMetricsHud()
    {
        SetMetricsHud(!_hudMetrics);
        HostDiag.Note(_hudMetrics ? "hud metricas on (ui fps)" : "hud metricas off");
    }

    internal void SetMetricsHud(bool on)
    {
        if (_hudMetrics != on)
        {
            _hudMetrics = on;
            _state.InvalidateSettings();
        }
    }

    internal void SetContinuous(bool on) => _continuous = on;

    internal void RequestStop() => _stopped = true;

    internal void Layout(Size2D size)
    {
        var width = Math.Max(1, (int)size.Width);
        var height = Math.Max(1, (int)size.Height);
        if (_layoutW != width || _layoutH != height)
            _state.InvalidateSettings();
        _layoutW = width;
        _layoutH = height;
        ApplyPresentGeometry();
    }

    internal void Show()
    {
        _stopped = false;
        ApplyFittingMode();
        _view.Opacity = 1f;
        _view.Show();
        try
        {
            _view.RaiseToTop();
        }
        catch
        {
            _view.Raise();
        }

        NudgeRender();
    }

    internal void Hide() => _view.Hide();

    internal void ResetSession()
    {
        // The core may already have cleared the buffer for the next game.
        _minimumSession = Math.Max(_minimumSession, _state.Session + 1);
        _presentationFailures = 0;
        ResetResources();
        _raw = _rgba = _cropped = _hudFrame = null;
        _state.BeginSession(-1);
    }

    internal void RecoverVideo()
    {
        ResetResources();
        NudgeRender();
    }

    private void ResetResources()
    {
        ReleaseUrlBinding();
        _pixel?.Dispose();
        _texture?.Dispose();
        _pixel = null;
        _texture = null;
        _state.InvalidateFrame();
        _fw = _fh = 0;
        _resourceNudge = 0;
        _nextPresentTimeMs = 0;
        DrawnFrames = TexUpdates = 0;
        _metrics.Reset();
        _fpsFrames = _fpsShown = 0;
        _fpsWindowMs = Environment.TickCount64;
    }

    internal void NudgeRender()
    {
        if (_stopped)
            return;
        var session = _buffer.Session;
        if (session < _minimumSession)
            return;
        if (session != _state.Session)
        {
            ResetResources();
            _state.BeginSession(session);
        }
        var aspect = _buffer.Aspect;
        if (aspect != _aspect)
        {
            _aspect = aspect;
            _state.InvalidateSettings();
        }
        try
        {
            PresentIfNew();
        }
        catch (Exception ex)
        {
            // A failed bind must be retried even if the core is paused.
            PresentationFailed();
            HostDiag.FailOnce("nui-video", ex);
        }
    }

    private void PresentIfNew()
    {
        if (_state.IsCurrent(_buffer.Version))
        {
            CheckVisibility();
            return;
        }

        var nowMs = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
        if (!FramePacing.TrySchedulePresentation(nowMs, ref _nextPresentTimeMs, _present.MaxPresentFps))
            return;

        if (!_buffer.TryTakeRaw(ref _raw, out var w, out var h, out var stride, out var fmt,
                out var version, out var session) || _raw == null || session != _state.Session)
            return;
        var diagPresentT0 = PadInputTrace.Enabled ? Stopwatch.GetTimestamp() : 0;

        var need = checked(w * h * 4);
        if (_rgba == null || _rgba.Length != need)
            _rgba = new byte[need];
        var conversionStart = Stopwatch.GetTimestamp();
        VideoFrameBuffer.ConvertToRgba(_raw, w, h, stride, fmt, _rgba);
        var filterStart = Stopwatch.GetTimestamp();
        var sourceWidth = w;
        var sourceHeight = h;
        var filtered = _effects.Process(_rgba, ref w, ref h, _present);

        var crop = VideoViewport.SourceCrop(w, h, _aspect, _layoutW, _layoutH, _present.Aspect, _present.Geometry);
        byte[] pixels = filtered;
        if (crop.X != 0 || crop.Y != 0 || crop.Width != w || crop.Height != h)
        {
            var croppedLength = checked(crop.Width * crop.Height * 4);
            if (_cropped == null || _cropped.Length != croppedLength)
                _cropped = new byte[croppedLength];
            VideoViewport.CopyCrop(filtered, w, crop, _cropped);
            pixels = _cropped;
        }

        var uploadStart = Stopwatch.GetTimestamp();
        _fw = w;
        _fh = h;
        _crop = crop;
        ApplyPresentGeometry();
        EnsureGpuTargets(crop.Width, crop.Height);
        if (_pixel == null || _texture == null)
            return;

        var upload = StampHud(pixels, crop.Width, crop.Height);
        var ptr = _pixel.GetBuffer();
        if (ptr == IntPtr.Zero)
        {
            PresentationFailed();
            return;
        }
        Marshal.Copy(upload, 0, ptr, upload.Length);
        if (_boundPixelFrame == null && !UploadFrameToTexture())
        {
            PresentationFailed();
            return;
        }

        if (!_urlLive)
        {
            if (!TryEstablishUrl())
            {
                PresentationFailed();
                return;
            }
        }
        else if (_boundPixelFrame != null && !RefreshPixelDataUrl())
        {
            PresentationFailed();
            return;
        }

        // Commit the snapshot only after upload and resource binding succeed.
        if (!_state.Commit(version, session))
            return;
        if (diagPresentT0 != 0)
            PerfDiag.Present(diagPresentT0, sourceWidth, sourceHeight, crop.Width, crop.Height);
        _presentationFailures = 0;
        TexUpdates++;
        if (_hudMetrics)
        {
            var end = Stopwatch.GetTimestamp();
            double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
            _metrics.Record(version, Ms(filterStart - conversionStart), Ms(uploadStart - filterStart),
                Ms(end - uploadStart), _coreFps, sourceWidth, sourceHeight, fmt);
        }
        CheckVisibility(newUpload: true);
    }

    private void PresentationFailed()
    {
        _state.InvalidateFrame();
        if (++_presentationFailures >= 3)
        {
            // Recreate the texture and binding on the next attempt, even while paused.
            ResetResources();
            _presentationFailures = 0;
        }
    }

    private void CheckVisibility(bool newUpload = false)
    {
        if (!_urlLive || TexUpdates == 0)
            return;
        var wasVisible = _deemedVisible;
        if (!_deemedVisible)
        {
            // Some QN90B firmware never reports IsResourceReady.
            _resourceNudge++;
            _deemedVisible = DaliResourceReady() || _resourceNudge >= TvVisibleTexUpdates;
        }
        if (_deemedVisible && (newUpload || !wasVisible))
        {
            DrawnFrames++;
            BumpPresentFps();
        }
    }

    private bool DaliResourceReady()
    {
        if (!_urlLive)
            return false;
        try
        {
            return _view.IsResourceReady();
        }
        catch
        {
            return false;
        }
    }

    private bool TryEstablishUrl()
    {
        _urlLease = NuiTextureUrl.TryCreate(_texture!);
        if (_urlLease != null && !string.IsNullOrEmpty(_urlLease.Url))
        {
            _liveUrl = _urlLease.Url;
            ApplyResourceUrl(_liveUrl);
            _urlLive = true;
            _resourceNudge = 0;
            HostDiag.ResetOnce("texture-url", "tex-upload", "video-tex-url");
            HostDiag.Note("video tex bind " + PathLeaf(_liveUrl));
            return true;
        }

        _urlLease?.Dispose();
        _urlLease = null;
        try
        {
            _boundPixelFrame?.Dispose();
            _boundPixelFrame = _pixel!.CreatePixelData();
            var url = _boundPixelFrame.GenerateUrl()?.ToString();
            if (string.IsNullOrEmpty(url))
                return false;

            _liveUrl = url;
            ApplyResourceUrl(url);
            _urlLive = true;
            _resourceNudge = 0;
            HostDiag.NoteOnce("video-pixdata-url", "bind PixelData.GenerateUrl");
            return true;
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("video-pixdata-url", ex);
            return false;
        }
    }

    private bool RefreshPixelDataUrl()
    {
        PixelData? next = null;
        try
        {
            next = _pixel!.CreatePixelData();
            var url = next.GenerateUrl()?.ToString();
            if (string.IsNullOrEmpty(url))
                return false;
            _liveUrl = url;
            ApplyResourceUrl(url);
            _boundPixelFrame?.Dispose();
            _boundPixelFrame = next;
            next = null;
            return true;
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("video-pixdata-refresh", ex);
            ReleaseUrlBinding();
            return false;
        }
        finally { next?.Dispose(); }
    }

    private void ApplyResourceUrl(string url)
    {
        ApplyFittingMode();
        ApplyPresentGeometry();
        _view.Opacity = 1f;
        _view.SynchronousLoading = true;
        _view.ResourceUrl = url;
        _view.SynchronousLoading = false;
        ApplyDaliSampling();
    }

    private static string PathLeaf(string url)
    {
        if (string.IsNullOrEmpty(url))
            return "?";
        var i = url.LastIndexOf('/');
        return i >= 0 && i < url.Length - 1 ? url[(i + 1)..] : url;
    }

    /// <summary>QN90B: alguns firmwares não reportam IsResourceReady; desbloquear loading após uploads.</summary>
    internal void ForceDeemVisible()
    {
        if (!_urlLive || TexUpdates < 1 || _state.Session != _buffer.Session)
            return;
        _deemedVisible = true;
        if (DrawnFrames < 1)
            DrawnFrames = 1;
    }

    private bool UploadFrameToTexture()
    {
        PixelData? frame = null;
        try
        {
            frame = _pixel!.CreatePixelData();
            return _texture!.Upload(frame);
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("tex-upload", ex);
            return false;
        }
        finally
        {
            frame?.Dispose();
        }
    }

    private void ApplyPresentGeometry()
    {
        if (_layoutW <= 0 || _layoutH <= 0)
            return;
        var viewport = VideoViewport.Output(_layoutW, _layoutH, _fw, _fh, _aspect, _crop, _present);
        _view.PositionX = viewport.X;
        _view.PositionY = viewport.Y;
        _view.WidthResizePolicy = ResizePolicyType.Fixed;
        _view.WidthSpecification = viewport.Width;
        _view.HeightResizePolicy = ResizePolicyType.Fixed;
        _view.HeightSpecification = viewport.Height;
    }

    private void BumpPresentFps()
    {
        _fpsFrames++;
        var elapsed = Environment.TickCount64 - _fpsWindowMs;
        if (elapsed < 500)
            return;
        _fpsShown = (int)(_fpsFrames * 1000L / Math.Max(1, elapsed));
        _fpsFrames = 0;
        _fpsWindowMs = Environment.TickCount64;
    }

    private void EnsureGpuTargets(int w, int h)
    {
        if (_pixel != null && _texture != null
            && (int)_pixel.GetWidth() == w && (int)_pixel.GetHeight() == h
            && (int)_texture.GetWidth() == (uint)w && (int)_texture.GetHeight() == (uint)h)
            return;

        var diagTexT0 = PadInputTrace.Enabled ? Stopwatch.GetTimestamp() : 0;
        var diagOldW = _pixel != null ? (int)_pixel.GetWidth() : 0;
        var diagOldH = _pixel != null ? (int)_pixel.GetHeight() : 0;
        ReleaseUrlBinding();
        _pixel?.Dispose();
        _texture?.Dispose();
        TexUpdates = DrawnFrames = 0;
        _resourceNudge = 0;
        HostDiag.Note($"NUI texture {w}x{h}, viewport {_layoutW}x{_layoutH}, zoom {_present.Geometry.Zoom}%");
        _pixel = new PixelBuffer((uint)w, (uint)h, PixelFormat.RGBA8888);
        _texture = new Texture(TextureType.TEXTURE_2D, PixelFormat.RGBA8888, (uint)w, (uint)h);
        if (diagTexT0 != 0)
            PerfDiag.TextureRecreate(diagOldW, diagOldH, w, h, diagTexT0);
        _nextPresentTimeMs = 0;
        GlInitOk = 1;
    }

    private void ReleaseUrlBinding()
    {
        _urlLive = false;
        _deemedVisible = false;
        _liveUrl = "";
        _samplingUrl = "";
        _samplingMode = -1;
        try
        {
            _view.SynchronousLoading = true;
            _view.ResourceUrl = "";
            _view.SynchronousLoading = false;
        }
        catch
        {
            /* ok */
        }

        _urlLease?.Dispose();
        _urlLease = null;
        try
        {
            _boundPixelFrame?.Dispose();
        }
        catch
        {
            /* ok */
        }

        _boundPixelFrame = null;
        HostDiag.ResetOnce("texture-url", "tex-upload", "video-tex-url");
    }

    private byte[] StampHud(byte[] src, int w, int h)
    {
        if (!_present.HudFps && !_hudMetrics)
            return src;

        if (_hudFrame == null || _hudFrame.Length != src.Length)
            _hudFrame = new byte[src.Length];
        Buffer.BlockCopy(src, 0, _hudFrame, 0, src.Length);

        if (_present.HudFps)
            HudStamp.Draw(_hudFrame, w, h, $"present est:{_fpsShown}", 1);
        if (_hudMetrics)
        {
            var y = _present.HudFps ? 12 : 1;
            HudStamp.Draw(_hudFrame, w, h, $"tex:{w}x{h} fx:{_present.Effects.Gpu} z:{_present.Geometry.Zoom}", y);
            y += 11;
            foreach (var line in _metrics.Lines.Split('\n'))
            {
                HudStamp.Draw(_hudFrame, w, h, line, y);
                y += 11;
            }
        }
        return _hudFrame;
    }
}
