using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace PcsxTizenTv;

/// <summary>Último framebuffer libretro (cópia bruta no core; RGBA só na UI).</summary>
internal sealed class VideoFrameBuffer
{
    private readonly object _lock = new();
    private byte[]? _front;
    private byte[]? _write;
    private int _width;
    private int _height;
    private int _stride;
    private int _pixelFormat = 2;
    private long _version;
    private long _session;
    private float _aspect = 4f / 3f;
    internal float Aspect { get { lock (_lock) return _aspect; } }
    internal void SetAspect(float aspect) { lock (_lock) _aspect = aspect; }
    private bool _hasPixelData;
    internal bool HasPixelData { get { lock (_lock) return _hasPixelData; } }
    internal long Session { get { lock (_lock) return _session; } }
    internal int CenterLuma { get; private set; }

    internal long Version => Interlocked.Read(ref _version);
    internal int Width { get { lock (_lock) return _width; } }
    internal int Height { get { lock (_lock) return _height; } }

    internal void Clear()
    {
        lock (_lock)
        {
            _hasPixelData = false;
            _session++;
            _width = 0;
            _height = 0;
            _stride = 0;
            _front = null;
            _write = null;
            Interlocked.Increment(ref _version);
        }
    }

    internal void Push(IntPtr data, uint width, uint height, ulong pitch, int pixelFormat)
    {
        if (width == 0 || height == 0 || data == IntPtr.Zero)
            return;

        var bpp = BytesPerPixel(pixelFormat);
        if (width > 8192 || height > 8192 || pitch > int.MaxValue)
            return;
        var w = (int)width;
        var h = (int)height;
        var stride = pitch > 0 ? (int)pitch : w * bpp;
        if (stride < w * bpp || (long)stride * h > 128 * 1024 * 1024)
            return;
        var need = stride * h;

        var buf = _write;
        if (buf == null || buf.Length < need)
            buf = new byte[need];

        if (stride == w * bpp)
            Marshal.Copy(data, buf, 0, need);
        else for (var y = 0; y < h; y++)
        {
            var srcRow = IntPtr.Add(data, y * stride);
            var rowBytes = Math.Min(stride, w * bpp);
            Marshal.Copy(srcRow, buf, y * stride, rowBytes);
        }

        var luma = 0;
        if (pixelFormat == 2 && w > 0 && h > 0)
        {
            var mid = (h / 2) * stride + (w / 2) * 2;
            if (mid + 1 < buf.Length)
            {
                var px = (ushort)(buf[mid] | (buf[mid + 1] << 8));
                var r = (px >> 11) & 0x1F;
                var g = (px >> 5) & 0x3F;
                var b = px & 0x1F;
                luma = ((r << 3) + (g << 2) + (b << 3)) / 3;
            }
        }

        lock (_lock)
        {
            _write = _front;
            _front = buf;
            _width = w;
            _height = h;
            _stride = stride;
            _pixelFormat = pixelFormat;
            CenterLuma = luma;
            _hasPixelData = true;
            Interlocked.Increment(ref _version);
        }
    }

    /// <summary>Snapshot do framebuffer cru (lock curto).</summary>
    internal bool TryTakeRaw(ref byte[]? dst, out int w, out int h, out int stride, out int pixelFormat) =>
        TryTakeRaw(ref dst, out w, out h, out stride, out pixelFormat, out _, out _);

    internal bool TryTakeRaw(ref byte[]? dst, out int w, out int h, out int stride,
        out int pixelFormat, out long version, out long session)
    {
        lock (_lock)
        {
            if (_front == null || _width <= 0 || _height <= 0)
            {
                w = h = stride = pixelFormat = 0;
                version = _version;
                session = _session;
                return false;
            }

            var need = _stride * _height;
            if (dst == null || dst.Length < need)
                dst = new byte[need];
            Buffer.BlockCopy(_front, 0, dst, 0, need);
            w = _width;
            h = _height;
            stride = _stride;
            pixelFormat = _pixelFormat;
            version = _version;
            session = _session;
            return true;
        }
    }

    internal bool TryCopyRgbaForUi(ref byte[]? dst, out int w, out int h)
    {
        if (!TryTakeRaw(ref _scratch!, out w, out h, out var stride, out var fmt))
        {
            dst = null;
            return false;
        }

        var need = w * h * 4;
        if (dst == null || dst.Length != need)
            dst = new byte[need];
        ConvertToRgba(_scratch!, w, h, stride, fmt, dst);
        return true;
    }

    internal bool TryCopyRgbaInto(ref byte[]? dst, out int w, out int h) =>
        TryCopyRgbaForUi(ref dst, out w, out h);

    internal bool TryCopyRgba(out byte[] rgba, out int w, out int h)
    {
        if (!TryCopyRgbaForUi(ref _scratch2!, out w, out h))
        {
            rgba = Array.Empty<byte>();
            return false;
        }

        rgba = new byte[_scratch2!.Length];
        Buffer.BlockCopy(_scratch2, 0, rgba, 0, rgba.Length);
        return true;
    }

    private byte[]? _scratch;
    private byte[]? _scratch2;

    internal static void ConvertToRgba(byte[] src, int w, int h, int stride, int pixelFormat, byte[] dst)
    {
        if (pixelFormat == 1)
            CopyXrgb8888(src, w, h, stride, dst);
        else if (pixelFormat == 0)
            CopyRgb1555(src, w, h, stride, dst);
        else
            CopyRgb565(src, w, h, stride, dst);
    }

    private static int BytesPerPixel(int pixelFormat) => pixelFormat == 1 ? 4 : 2;

    private static void CopyRgb565(byte[] src, int w, int h, int stride, byte[] dst)
    {
        for (var y = 0; y < h; y++)
        {
            var siBase = y * stride;
            var diBase = y * w * 4;
            for (var x = 0; x < w; x++)
            {
                var si = siBase + x * 2;
                var px = (ushort)(src[si] | (src[si + 1] << 8));
                var r = (px >> 11) & 0x1F;
                var g = (px >> 5) & 0x3F;
                var b = px & 0x1F;
                var o = diBase + x * 4;
                dst[o] = (byte)((r << 3) | (r >> 2));
                dst[o + 1] = (byte)((g << 2) | (g >> 4));
                dst[o + 2] = (byte)((b << 3) | (b >> 2));
                dst[o + 3] = 255;
            }
        }
    }

    private static void CopyRgb1555(byte[] src, int w, int h, int stride, byte[] dst)
    {
        for (var y = 0; y < h; y++)
        {
            var siBase = y * stride;
            var diBase = y * w * 4;
            for (var x = 0; x < w; x++)
            {
                var si = siBase + x * 2;
                var px = (ushort)(src[si] | (src[si + 1] << 8));
                var r = (px >> 10) & 0x1F;
                var g = (px >> 5) & 0x1F;
                var b = px & 0x1F;
                var o = diBase + x * 4;
                dst[o] = (byte)((r << 3) | (r >> 2));
                dst[o + 1] = (byte)((g << 3) | (g >> 2));
                dst[o + 2] = (byte)((b << 3) | (b >> 2));
                dst[o + 3] = 255;
            }
        }
    }

    private static void CopyXrgb8888(byte[] src, int w, int h, int stride, byte[] dst)
    {
        for (var y = 0; y < h; y++)
        {
            var siBase = y * stride;
            var diBase = y * w * 4;
            for (var x = 0; x < w; x++)
            {
                var si = siBase + x * 4;
                var o = diBase + x * 4;
                dst[o] = src[si + 2];
                dst[o + 1] = src[si + 1];
                dst[o + 2] = src[si];
                dst[o + 3] = 255;
            }
        }
    }
}