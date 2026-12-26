using System;

namespace PcsxTizenTv;

/// <summary>Small bounded luma correction at source resolution, before linear scaling.</summary>
internal static class VideoDetailFilter
{
    internal static void Apply(byte[] source, byte[] output, int width, int height)
    {
        var stride = checked(width * 4);
        var length = checked(stride * height);
        if (ReferenceEquals(source, output) || width < 1 || height < 1 ||
            source.Length < length || output.Length < length)
            throw new ArgumentException("Expected separate RGBA buffers.");

        Buffer.BlockCopy(source, 0, output, 0, length);
        for (var y = 1; y < height - 1; y++)
        {
            var end = (y + 1) * stride - 4;
            for (var p = y * stride + 4; p < end; p += 4)
            {
                // Green-weighted RGB approximates four times luminance. An equal
                // offset on RGB avoids amplifying chroma noise in PS1 dithering.
                int Luma(int i) => source[i] + 2 * source[i + 1] + source[i + 2];
                var delta = 4 * Luma(p) - Luma(p - 4) - Luma(p + 4) - Luma(p - stride) - Luma(p + stride);
                var bias = Math.Clamp(delta / 64, -9, 9);
                if (bias == 0) continue;
                output[p] = (byte)Math.Clamp(source[p] + bias, 0, 255);
                output[p + 1] = (byte)Math.Clamp(source[p + 1] + bias, 0, 255);
                output[p + 2] = (byte)Math.Clamp(source[p + 2] + bias, 0, 255);
            }
        }
    }
}
