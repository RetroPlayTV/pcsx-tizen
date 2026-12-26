using System;

namespace PcsxTizenTv;

/// <summary>
/// Fixed-size FIFO of interleaved S16 stereo bytes (4 bytes per frame) between the
/// core thread and the AudioPlayback writer thread. Not thread-safe: the owner locks.
/// </summary>
internal sealed class AudioCushion
{
    internal const int BytesPerFrame = 4;
    private readonly byte[] _buf;
    private int _read;
    private int _count;

    internal AudioCushion(int capacityBytes)
    {
        _buf = new byte[Math.Max(BytesPerFrame, capacityBytes - capacityBytes % BytesPerFrame)];
    }

    internal int Capacity => _buf.Length;
    internal int Count => _count;
    internal int Free => _buf.Length - _count;

    internal static int BytesForMs(int sampleRate, int ms) =>
        Math.Max(1, (int)((long)sampleRate * ms / 1000)) * BytesPerFrame;

    internal static double MsForBytes(int sampleRate, int bytes) =>
        sampleRate <= 0 ? 0 : bytes / (double)BytesPerFrame * 1000.0 / sampleRate;

    /// <summary>Appends up to Free bytes (whole frames); returns bytes accepted.</summary>
    internal int Write(ReadOnlySpan<byte> src)
    {
        var n = Math.Min(src.Length, Free);
        n -= n % BytesPerFrame;
        if (n <= 0) return 0;
        var w = (_read + _count) % _buf.Length;
        var first = Math.Min(n, _buf.Length - w);
        src.Slice(0, first).CopyTo(_buf.AsSpan(w, first));
        if (n > first) src.Slice(first, n - first).CopyTo(_buf.AsSpan(0, n - first));
        _count += n;
        return n;
    }

    /// <summary>Removes up to dst.Length bytes (whole frames); returns bytes read.</summary>
    internal int Read(Span<byte> dst)
    {
        var n = Math.Min(dst.Length, _count);
        n -= n % BytesPerFrame;
        if (n <= 0) return 0;
        var first = Math.Min(n, _buf.Length - _read);
        _buf.AsSpan(_read, first).CopyTo(dst);
        if (n > first) _buf.AsSpan(0, n - first).CopyTo(dst.Slice(first));
        _read = (_read + n) % _buf.Length;
        _count -= n;
        return n;
    }

    /// <summary>Discards the oldest bytes (whole frames) to make room; returns bytes dropped.</summary>
    internal int DropOldest(int bytes)
    {
        var n = Math.Min(bytes + (BytesPerFrame - bytes % BytesPerFrame) % BytesPerFrame, _count);
        _read = (_read + n) % _buf.Length;
        _count -= n;
        return n;
    }

    internal void Clear()
    {
        _read = 0;
        _count = 0;
    }
}
