using System;
using OpenTK.Graphics.ES20;
using Tizen.NUI;
namespace PcsxTizenTv;

/// <summary>Draws libretro RGBA frames inside GLWindow (GLES2) with TV render presets.</summary>
internal sealed class GlVideoPresenter
{
    private readonly GLWindow _gl;
    private readonly VideoFrameBuffer _buffer;
    private int _tex;
    private int _program;
    private int _vbo;
    private int _uTex;
    private int _uScan;
    private int _uScanThickness;
    private int _uFrameHeight;
    private int _viewW = 1920;
    private int _viewH = 1080;
    private long _lastVersion = -1;
    private long _uploadedVersion = -1;
    private byte[]? _rgba;
    private int _fw;
    private int _fh;
    private int _texW;
    private int _texH;
    private int _ssFbo;
    private int _ssTex;
    private int _ssBufW;
    private int _ssBufH;
    private VideoPresentSettings _present = RenderProfileDefs.Present(RenderProfile.Balanced);
    private byte[]? _hudFrame;
    private int _fpsFrames;
    private long _fpsWindowMs = Environment.TickCount64;
    private int _fpsShown;
    private bool _hudMetrics;

    internal volatile int DrawnFrames;
    internal volatile int GlRenderCalls;
    internal volatile int GlInitOk;
    internal volatile int TexUpdates;
    private volatile bool _stopped;

    internal GlVideoPresenter(GLWindow gl, VideoFrameBuffer buffer)
    {
        _gl = gl;
        _buffer = buffer;
        var sz = gl.WindowSize;
        if (sz.Width > 0 && sz.Height > 0)
        {
            _viewW = (int)sz.Width;
            _viewH = (int)sz.Height;
        }

        _gl.RenderingMode = GLRenderingMode.OnDemand;
        _gl.RegisterGlCallback(GlInit, GlRender, GlTerminate);
        _gl.Resized += OnGlResized;
    }

    internal bool HasDrawn => DrawnFrames > 0;

    internal void ApplySettings(VideoPresentSettings settings)
    {
        if (settings.Supersample != _present.Supersample)
            ReleaseSupersampleTarget();
        _present = settings;
        _hudMetrics = settings.HudMetrics;
        UpdateTextureFilter();
        NudgeRender();
    }

    internal void ToggleMetricsHud()
    {
        SetMetricsHud(!_hudMetrics);
        HostDiag.Note(_hudMetrics ? "hud metricas on" : "hud metricas off");
    }

    internal void SetMetricsHud(bool on) => _hudMetrics = on;

    private void OnGlResized(object? sender, GLWindow.ResizedEventArgs e)
    {
        _viewW = (int)e.WindowSize.Width;
        _viewH = (int)e.WindowSize.Height;
    }

    private void GlInit()
    {
        const string vs = @"
attribute vec2 aPos;
attribute vec2 aUv;
varying vec2 vUv;
void main() {
  vUv = aUv;
  gl_Position = vec4(aPos, 0.0, 1.0);
}";
        const string fs = @"
precision mediump float;
varying vec2 vUv;
uniform sampler2D uTex;
uniform float uScan;
uniform float uScanThickness;
uniform float uFrameHeight;
void main() {
  vec4 col = texture2D(uTex, vUv);
  if (uScan > 0.01) {
    float row = floor(vUv.y * uFrameHeight);
    float line = mod(row, uScanThickness * 2.0);
    float dim = 1.0 - uScan * step(uScanThickness, line);
    col.rgb *= dim;
  }
  gl_FragColor = col;
}";
        var vsh = CompileShader(ShaderType.VertexShader, vs);
        var fsh = CompileShader(ShaderType.FragmentShader, fs);
        _program = GL.CreateProgram();
        GL.AttachShader(_program, vsh);
        GL.AttachShader(_program, fsh);
        GL.LinkProgram(_program);
        GL.DeleteShader(vsh);
        GL.DeleteShader(fsh);

        _uTex = GL.GetUniformLocation(_program, "uTex");
        _uScan = GL.GetUniformLocation(_program, "uScan");
        _uScanThickness = GL.GetUniformLocation(_program, "uScanThickness");
        _uFrameHeight = GL.GetUniformLocation(_program, "uFrameHeight");

        _tex = GL.GenTexture();
        _vbo = GL.GenBuffer();

        var quad = new float[]
        {
            -1f, -1f, 0f, 1f,
            1f, -1f, 1f, 1f,
            -1f, 1f, 0f, 0f,
            1f, 1f, 1f, 0f,
        };
        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        GL.BufferData(BufferTarget.ArrayBuffer, (IntPtr)(quad.Length * sizeof(float)), quad, BufferUsageHint.StaticDraw);
        GL.ClearColor(0f, 0f, 0f, 1f);
        GlInitOk = 1;
        HostDiag.Note("GL init ok");
    }

    internal void SetContinuous(bool on)
    {
        try
        {
            _gl.RenderingMode = on ? GLRenderingMode.Continuous : GLRenderingMode.OnDemand;
        }
        catch
        {
            // best-effort
        }
    }

    internal void RequestStop()
    {
        _stopped = true;
        try
        {
            _gl.RenderingMode = GLRenderingMode.OnDemand;
        }
        catch
        {
        }
    }

    private int GlRender()
    {
        if (_stopped)
            return 0;
        try
        {
            return GlRenderInner();
        }
        catch (Exception ex)
        {
            HostDiag.Fail("gl-render", ex);
            return 0;
        }
    }

    private int GlRenderInner()
    {
        GlRenderCalls++;
        PullFrameIfNew();

        if (_rgba == null || _fw <= 0 || _fh <= 0)
            return 0;

        ComputeViewport(out var vx, out var vy, out var vw, out var vh);
        UploadFrameTextureIfNeeded();

        var ss = Math.Clamp(_present.Supersample, 1, 2);
        if (ss > 1)
        {
            EnsureSupersampleTarget(vw, vh, ss);
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _ssFbo);
            GL.Viewport(0, 0, vw * ss, vh * ss);
            GL.ClearColor(0f, 0f, 0f, 1f);
            GL.Clear(ClearBufferMask.ColorBufferBit);
            DrawTexturedQuad(_tex, scanStrength: 0f);

            GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            GL.Viewport(0, 0, _viewW, _viewH);
            GL.ClearColor(0f, 0f, 0f, 1f);
            GL.Clear(ClearBufferMask.ColorBufferBit);
            GL.Viewport(vx, vy, vw, vh);
            var scan = _present.Scanlines ? _present.ScanlineStrength : 0f;
            DrawTexturedQuad(_ssTex, scan, linear: true);
        }
        else
        {
            GL.Viewport(0, 0, _viewW, _viewH);
            GL.ClearColor(0f, 0f, 0f, 1f);
            GL.Clear(ClearBufferMask.ColorBufferBit);
            GL.Viewport(vx, vy, vw, vh);
            var scan = _present.Scanlines ? _present.ScanlineStrength : 0f;
            DrawTexturedQuad(_tex, scan);
        }

        if (_buffer.HasPixelData)
            DrawnFrames++;
        return 1;
    }

    private void UploadFrameTextureIfNeeded()
    {
        if (_lastVersion == _uploadedVersion)
            return;
        if (_rgba == null || _fw <= 0 || _fh <= 0)
            return;

        var upload = StampHud(_rgba, _fw, _fh);
        GL.BindTexture(TextureTarget.Texture2D, _tex);
        if (_texW == _fw && _texH == _fh)
        {
            GL.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, _fw, _fh,
                OpenTK.Graphics.ES20.PixelFormat.Rgba, PixelType.UnsignedByte, upload);
        }
        else
        {
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, _fw, _fh, 0,
                OpenTK.Graphics.ES20.PixelFormat.Rgba, PixelType.UnsignedByte, upload);
            _texW = _fw;
            _texH = _fh;
            UpdateTextureFilter();
        }

        _uploadedVersion = _lastVersion;
    }

    private void DrawTexturedQuad(int sourceTex, float scanStrength, bool linear = false)
    {
        GL.UseProgram(_program);
        GL.ActiveTexture(TextureUnit.Texture0);
        GL.BindTexture(TextureTarget.Texture2D, sourceTex);
        if (linear)
        {
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        }

        GL.Uniform1(_uTex, 0);
        GL.Uniform1(_uScan, scanStrength);
        GL.Uniform1(_uScanThickness, Math.Clamp(_present.ScanlineThickness, 1, 4));
        GL.Uniform1(_uFrameHeight, Math.Max(1, _fh));

        GL.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
        var posLoc = GL.GetAttribLocation(_program, "aPos");
        var uvLoc = GL.GetAttribLocation(_program, "aUv");
        GL.EnableVertexAttribArray(posLoc);
        GL.EnableVertexAttribArray(uvLoc);
        GL.VertexAttribPointer(posLoc, 2, VertexAttribPointerType.Float, false, 4 * sizeof(float), 0);
        GL.VertexAttribPointer(uvLoc, 2, VertexAttribPointerType.Float, false, 4 * sizeof(float), 2 * sizeof(float));
        GL.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
    }

    private void EnsureSupersampleTarget(int vw, int vh, int factor)
    {
        var w = Math.Max(1, vw * factor);
        var h = Math.Max(1, vh * factor);
        if (w == _ssBufW && h == _ssBufH)
            return;

        ReleaseSupersampleTarget();
        _ssTex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, _ssTex);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba, w, h, 0,
            OpenTK.Graphics.ES20.PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

        _ssFbo = GL.GenFramebuffer();
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, _ssFbo);
        GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferSlot.ColorAttachment0,
            TextureTarget.Texture2D, _ssTex, 0);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        _ssBufW = w;
        _ssBufH = h;
    }

    private void ReleaseSupersampleTarget()
    {
        if (_ssFbo != 0)
        {
            GL.DeleteFramebuffer(_ssFbo);
            _ssFbo = 0;
        }

        if (_ssTex != 0)
        {
            GL.DeleteTexture(_ssTex);
            _ssTex = 0;
        }

        _ssBufW = _ssBufH = 0;
    }

    private void ComputeViewport(out int vx, out int vy, out int vw, out int vh)
    {
        var viewport = VideoViewport.Compute(
            _viewW, _viewH, _fw, _fh, _present.Letterbox43, _present.IntegerScale);
        vx = viewport.X;
        vy = viewport.Y;
        vw = viewport.Width;
        vh = viewport.Height;
    }

    private void UpdateTextureFilter()
    {
        if (_tex == 0)
            return;
        var min = _present.Filter == TextureFilterMode.Linear
            ? TextureMinFilter.Linear
            : TextureMinFilter.Nearest;
        var mag = _present.Filter == TextureFilterMode.Linear
            ? TextureMagFilter.Linear
            : TextureMagFilter.Nearest;
        GL.BindTexture(TextureTarget.Texture2D, _tex);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)min);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)mag);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
    }

    private void GlTerminate()
    {
        ReleaseSupersampleTarget();
        if (_tex != 0)
        {
            GL.DeleteTexture(_tex);
            _tex = 0;
        }

        if (_vbo != 0)
        {
            GL.DeleteBuffer(_vbo);
            _vbo = 0;
        }

        if (_program != 0)
        {
            GL.DeleteProgram(_program);
            _program = 0;
        }
    }

    private byte[] StampHud(byte[] src, int w, int h)
    {
        if (!_present.HudFps && !_hudMetrics)
            return src;

        if (_hudFrame == null || _hudFrame.Length != src.Length)
            _hudFrame = new byte[src.Length];
        System.Buffer.BlockCopy(src, 0, _hudFrame, 0, src.Length);

        var tag = _present.Supersample > 1 ? $" ss{_present.Supersample}x" : "";
        var line = _present.HudFps ? $"{_fpsShown}fps{tag}" : "";
        if (_hudMetrics)
        {
            var metrics = TvHardwareMetrics.CompactLine(_fpsShown);
            line = string.IsNullOrEmpty(line) ? metrics : $"{line} {metrics}";
        }

        if (line.Length > 0)
            HudStamp.Draw(_hudFrame, w, h, line, 1);
        if (_hudMetrics)
        {
            var input = PadInputTelemetry.HudLines();
            HudStamp.Draw(_hudFrame, w, h, input.PollLine, 12);
            HudStamp.Draw(_hudFrame, w, h, input.InputLine, 23);
        }
        return _hudFrame;
    }

    private void BumpFps()
    {
        _fpsFrames++;
        var elapsed = Environment.TickCount64 - _fpsWindowMs;
        if (elapsed < 500)
            return;
        _fpsShown = (int)(_fpsFrames * 1000L / Math.Max(1, elapsed));
        _fpsFrames = 0;
        _fpsWindowMs = Environment.TickCount64;
    }

    private void PullFrameIfNew()
    {
        var ver = _buffer.Version;
        if (ver != _lastVersion || _rgba == null)
        {
            if (_buffer.TryCopyRgbaInto(ref _rgba, out var w, out var h))
            {
                _lastVersion = ver;
                _fw = w;
                _fh = h;
                TexUpdates++;
                BumpFps();
            }
        }
    }

    internal void SyncViewSize(int w, int h)
    {
        if (w > 0 && h > 0)
        {
            _viewW = w;
            _viewH = h;
        }
    }

    internal void NudgeRender()
    {
        try
        {
            _gl.RenderOnce();
        }
        catch
        {
            // best-effort
        }
    }

    private static int CompileShader(ShaderType type, string src)
    {
        var sh = GL.CreateShader(type);
        GL.ShaderSource(sh, src);
        GL.CompileShader(sh);
        return sh;
    }
}
