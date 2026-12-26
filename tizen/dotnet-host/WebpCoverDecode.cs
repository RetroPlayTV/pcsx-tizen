using System;
using System.IO;
using Imazen.WebP;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PcsxTizenTv;

/// <summary>WebP → PNG (ImageSharp no Tizen não lê WebP; usa Imazen).</summary>
internal static class WebpCoverDecode
{
    internal static byte[]? ToPng(byte[] webp)
    {
        if (webp == null || webp.Length < 32)
            return null;
        try
        {
            var rgba = WebPDecoder.Decode(webp, out var width, out var height, WebPPixelFormat.Rgba);
            if (rgba == null || width < 8 || height < 8)
                return null;
            if ((long)width * height > 16_000_000)
                return null;

            using var image = Image.LoadPixelData<Rgba32>(rgba, width, height);
            using var ms = new MemoryStream();
            image.SaveAsPng(ms);
            var png = ms.ToArray();
            return png.Length >= 256 ? png : null;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("webp-decode", ex);
            return null;
        }
    }
}