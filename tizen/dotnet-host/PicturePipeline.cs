using System;
using System.Runtime.InteropServices;

namespace PcsxTizenTv;

// One pipeline for the calibration grid and the retained game frame. Buffers
// belong to the presenter so steady-state filtering performs no allocations.
internal sealed class PicturePipeline
{
    private byte[] _scratch = Array.Empty<byte>(), _scaled = Array.Empty<byte>();
    private readonly byte[] _lut = new byte[256];
    private PictureEffects? _last;

    internal byte[] Process(byte[] src, ref int w, ref int h, VideoPresentSettings settings)
    {
        int width = w, height = h;
        var fx = settings.Effects;
        int sharp = fx.Sharp;
        if (settings.Sampling == TvUpscaleSampling.SharpLinear && sharp == 0) sharp = 50;
        var pixels = src;
        bool color = fx.Gamma != 0 || fx.Contrast != 0 || fx.Brightness != 0 || fx.Saturation != 0;
        if (color || sharp != 0 || fx.Dither != 0 || settings.Scanlines)
        {
            if (_scratch.Length != src.Length) _scratch = new byte[src.Length];
            pixels = _scratch;
            if (color || sharp != 0 || fx.Dither != 0)
                Filter(src, pixels, w, h, fx, sharp);
            else Buffer.BlockCopy(src, 0, pixels, 0, src.Length);
        }
        if (fx.Scale != 0 && w <= 512 && h <= 288)
        {
            if (_scaled.Length != src.Length * 4) _scaled = new byte[src.Length * 4];
            Double(pixels, _scaled, width, height, fx.Scale);
            pixels = _scaled;
            w *= 2;
            h *= 2;
        }
        if (settings.Scanlines)
            NuiScanlineFilter.ApplyInPlace(pixels, w, h, settings.ScanlineStrength, settings.ScanlineThickness, fx.Beam != 0);
        if (fx.Compare && pixels != src)
        {
            var scale = w / width;
            for (var y = 0; y < h; y++)
            {
                int row = y / scale * width;
                if (scale == 1) Buffer.BlockCopy(src, row * 4, pixels, row * 4, w / 2 * 4);
                else for (int x = 0; x < w / 2; x++)
                    for (int c = 0; c < 4; c++) pixels[(y*w+x)*4+c] = src[(row+x/2)*4+c];
            }
        }
        return pixels;
    }

    private void Filter(byte[] a, byte[] b, int w, int h, PictureEffects fx, int sharp)
    {
        if (_last != fx)
        {
            for (int i = 0; i < 256; i++)
            {
                var level = ((i - 127.5) * (1 + fx.Contrast / 100.0) + 127.5) / 255 + fx.Brightness / 100.0;
                _lut[i] = (byte)Math.Round(255 * Math.Pow(Math.Clamp(level, 0, 1), 100.0 / (100 + fx.Gamma)));
            }
            _last = fx;
        }
        int stride = w * 4;
        static int L(byte[] data, int p) => (data[p] + 2 * data[p+1] + data[p+2]) >> 2;
        for (int y = 0; y < h; y++)
        for (int x = 0, p = y*stride; x < w; x++, p+=4)
        {
            int l = L(a,p), delta = 0;
            if ((sharp | fx.Dither) != 0 && x > 0 && x+1 < w && y > 0 && y+1 < h)
            {
                int left = L(a,p-4), right = L(a,p+4), top = L(a,p-stride), bottom = L(a,p+stride);
                int d = 4*l-left-right-top-bottom;
                int min = Math.Min(Math.Min(top,bottom),Math.Min(left,right));
                int max = Math.Max(Math.Max(top,bottom),Math.Max(left,right));
                if (fx.Dither > 0 && max-min <= 10 && Math.Abs(d) <= 88 && (l < min || l > max))
                    delta = -d * fx.Dither / 800;
                else
                {
                    int limit = Math.Min(18, (max-min)/4);
                    delta = Math.Clamp(d * sharp / 800, -limit, limit);
                }
            }
            for (int c = 0; c < 3; c++)
                b[p+c] = _lut[Math.Clamp(a[p+c] + delta + (a[p+c]-l)*fx.Saturation/100, 0, 255)];
            b[p+3] = a[p+3];
        }
    }

    private static void Double(byte[] input, byte[] output, int w, int h, int mode)
    {
        var a = MemoryMarshal.Cast<byte,uint>(input.AsSpan());
        var b = MemoryMarshal.Cast<byte,uint>(output.AsSpan());
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = y*w+x, j = y*4*w+2*x;
            int u = y == 0 ? 0 : -w, d = y+1 == h ? 0 : w;
            int l = x == 0 ? 0 : -1, r = x+1 == w ? 0 : 1;
            uint e = a[i], top = a[i+u], bottom = a[i+d], left = a[i+l], right = a[i+r];
            if (mode == 1)
            {
                bool edge = top != bottom && left != right;
                b[j] = edge && left == top ? left : e;
                b[j+1] = edge && right == top ? right : e;
                b[j+2*w] = edge && left == bottom ? left : e;
                b[j+2*w+1] = edge && right == bottom ? right : e;
            }
            else
            {
                // Centers at ±1/4 texel; interpolate in both axes, then blend with nearest.
                for (int c = 0; c < 4; c++)
                {
                    int p = i*4+c;
                    for (int q = 0; q < 4; q++)
                    {
                        int dx = (q%2 == 0 ? l : r)*4, dy = (q < 2 ? u : d)*4;
                        int sum = 9*input[p]+3*(input[p+dx]+input[p+dy])+input[p+dx+dy];
                        output[(j+q%2+q/2*2*w)*4+c] = (byte)((input[p]*(5-mode)*16+sum*(mode-1)+32)/64);
                    }
                }
            }
        }
    }
}
