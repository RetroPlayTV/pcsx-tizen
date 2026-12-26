using System;

namespace PcsxTizenTv;

/// <summary>Applies alternating scanlines to the reusable NUI RGBA upload buffer.</summary>
internal static class NuiScanlineFilter
{
    private static readonly object Gate = new();
    private static int _lastStrength = -1;
    private static byte[] _table = new byte[256];

    private static byte[] Table(float strength)
    {
        var percent = Math.Clamp((int)Math.Round(strength * 100), 0, 100);
        lock (Gate)
        {
            if (_lastStrength == percent) return _table;
            var table = new byte[256];
            for (var i = 0; i < table.Length; i++)
                table[i] = (byte)Math.Round(i * (1 - percent / 100.0));
            _table = table;
            _lastStrength = percent;
            return table;
        }
    }

    internal static void ApplyInPlace(byte[] rgba, int width, int height, float strength, int thickness = 1, bool beam = false)
    {
        if (width <= 0 || height <= 1 || strength <= 0f)
            return;

        var requiredLength = (long)width * height * 4;
        if (rgba.Length < requiredLength)
            return;

        var table = Table(strength);
        // Enhanced and interlaced frames can contain two rows per PS1 line.
        var rowScale = height > 300 ? 2 : 1;
        var rowBytes = width * 4;
        var lineThickness = Math.Clamp(thickness, 1, 4);
        var period = lineThickness * 2;
        for (var y = 0; y < height; y++)
        {
            if ((y / rowScale) % period < lineThickness)
                continue;

            var rowStart = y * rowBytes;
            var rowEnd = rowStart + rowBytes;
            for (var i = rowStart; i < rowEnd; i += 4)
            {
                if (beam)
                {
                    var luma = (rgba[i] + 2 * rgba[i+1] + rgba[i+2]) >> 2;
                    for (int c = 0; c < 3; c++)
                    {
                        var v = rgba[i+c];
                        rgba[i+c] = (byte)(table[v] + ((v - table[v]) * luma >> 9));
                    }
                    continue;
                }
                rgba[i] = table[rgba[i]];
                rgba[i + 1] = table[rgba[i + 1]];
                rgba[i + 2] = table[rgba[i + 2]];
            }
        }
    }
}
