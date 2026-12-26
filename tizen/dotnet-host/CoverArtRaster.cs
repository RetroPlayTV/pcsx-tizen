using System;
using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace PcsxTizenTv;

/// <summary>Reduz PNG de capa ao tamanho usado na UI (menos RAM / decode).</summary>
internal static class CoverArtRaster
{
    internal const int Thumb = 128;
    internal const int PreviewW = 400;
    internal const int PreviewH = 520;
    /// <summary>Diâmetro do disco na biblioteca (px).</summary>
    internal const int DiscD = 440;
    internal const int JewelSpine = 14;
    internal static int JewelW => PreviewW * 2 + JewelSpine;
    private static readonly Rgba32 PreviewBg = new(0x13, 0x1C, 0x2B, 255);

    internal static bool CanDecode(byte[] imageBytes)
    {
        if (imageBytes == null || imageBytes.Length < 64)
            return false;
        // A TV não usa ImageSharp para decodificar (a UI usa StbImageSharp em CoverArtPixmap); no ARM da QN90B
        // a validação por ImageSharp falhava e nenhuma capa do servidor chegava a ser gravada no cache.
        // PNG/JPEG são validados pelo cabeçalho; a decodificação real acontece no Stb ao exibir.
        if (TryReadHeaderSize(imageBytes, out var hw, out var hh))
            return hw >= 8 && hh >= 8 && hw <= 8192 && hh <= 8192 && (long)hw * hh <= 16_000_000;
        try
        {
            using var image = LoadBounded(imageBytes);
            return image.Width >= 8 && image.Height >= 8;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Dimensões de PNG (IHDR) ou JPEG (SOFn) sem decodificar os pixels.</summary>
    internal static bool TryReadHeaderSize(byte[] b, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (b.Length >= 33 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 &&
            b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A &&
            b[12] == (byte)'I' && b[13] == (byte)'H' && b[14] == (byte)'D' && b[15] == (byte)'R')
        {
            width = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
            height = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
            return width > 0 && height > 0;
        }

        if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < b.Length)
            {
                if (b[i] != 0xFF) { i++; continue; }
                var marker = b[i + 1];
                if (marker == 0xFF) { i++; continue; }
                if (marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7) || marker == 0x01) { i += 2; continue; }
                var len = (b[i + 2] << 8) | b[i + 3];
                if (len < 2) return false;
                if (marker is >= 0xC0 and <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    height = (b[i + 5] << 8) | b[i + 6];
                    width = (b[i + 7] << 8) | b[i + 8];
                    return width > 0 && height > 0;
                }
                i += 2 + len;
            }
        }

        return false;
    }

    /// <summary>JPG/PNG/WebP do servidor → PNG para WriteVariants.</summary>
    internal static byte[]? NormalizeToPngBytes(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 64)
            return null;
        var png = bytes[0] == 0x89 && bytes[1] == 0x50;
        var jpeg = bytes[0] == 0xFF && bytes[1] == 0xD8;
        var webp = bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P';
        if (!png && !jpeg && !webp) return null;
        try
        {
            using var image = LoadBounded(bytes);
            using var ms = new MemoryStream();
            image.SaveAsPng(ms);
            return ms.Length >= 256 ? ms.ToArray() : null;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-decode", ex);
            return null;
        }
    }

    // Older previews have 60 rows of matte above and below a square PS1 cover.
    // Only remove a complete pair of uniform bands in our cache format.
    internal static byte[] SquarePreview(byte[] pixels, int width, ref int height)
    {
        if (width != PreviewW || height != PreviewH) return pixels;
        var padding = (height - width) / 2 * width * 4;
        for (var i = 0; i < padding; i += 4)
        {
            if (!Matte(i) || !Matte(pixels.Length - padding + i)) return pixels;
        }
        var square = new byte[width * width * 4];
        Buffer.BlockCopy(pixels, padding, square, 0, square.Length);
        height = width;
        return square;

        bool Matte(int i) => pixels[i] == PreviewBg.R && pixels[i + 1] == PreviewBg.G &&
            pixels[i + 2] == PreviewBg.B && pixels[i + 3] == 255;
    }

    internal static void WriteVariants(string stemPath, byte[] png)
    {
        using var image = LoadBounded(png);
        SaveFit(image, stemPath + "-thumb.png", Thumb, Thumb);
        WriteDisc(stemPath + "-disc.png", image);
        SaveCover(image, stemPath + "-preview.png", PreviewW, PreviewH);
    }

    internal static void WriteDiscFromFile(string sourcePath, string outPath)
    {
        using var image = Image.Load(sourcePath);
        WriteDisc(outPath, image);
    }

    /// <summary>Anel prateado sem arte (Capas = off ou sem download).</summary>
    internal static void WritePlaceholderDisc(string outPath)
    {
        const int d = DiscD;
        var cx = d * 0.5f;
        var cy = d * 0.5f;
        var outer = d * 0.5f - 2f;
        const float ring = 16f;
        var labelR = outer - ring;
        var holeR = labelR * 0.14f;

        using var disc = new Image<Rgba32>(d, d, PreviewBg);
        PaintDiscShape(disc, cx, cy, outer, ring, labelR, holeR, null);

        SavePng(disc, outPath);
    }

    internal static void WriteDisc(string outPath, Image cover)
    {
        const int d = DiscD;
        var cx = d * 0.5f;
        var cy = d * 0.5f;
        var outer = d * 0.5f - 2f;
        const float ring = 16f;
        var labelR = outer - ring;
        var holeR = labelR * 0.14f;

        var side = Math.Min(cover.Width, cover.Height);
        var cropX = (cover.Width - side) / 2;
        var cropY = (cover.Height - side) / 2;
        using var square = cover.Clone(ctx => ctx.Crop(new Rectangle(cropX, cropY, side, side)));
        var labelPixels = (int)(labelR * 2f);
        using var label = square.Clone(ctx => ctx.Resize(new ResizeOptions
        {
            Size = new Size(labelPixels, labelPixels),
            Mode = ResizeMode.Crop,
            Position = AnchorPositionMode.Center,
            Sampler = KnownResamplers.Bicubic,
        }));
        using var labelRgba = label.CloneAs<Rgba32>();

        using var disc = new Image<Rgba32>(d, d, PreviewBg);
        PaintDiscShape(disc, cx, cy, outer, ring, labelR, holeR, labelRgba);

        SavePng(disc, outPath);
    }

    private static void PaintDiscShape(
        Image<Rgba32> disc,
        float cx,
        float cy,
        float outer,
        float ring,
        float labelR,
        float holeR,
        Image<Rgba32>? labelRgba)
    {
        disc.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < disc.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (var x = 0; x < disc.Width; x++)
                {
                    var dx = x - cx + 0.5f;
                    var dy = y - cy + 0.5f;
                    var dist = MathF.Sqrt(dx * dx + dy * dy);
                    if (dist > outer)
                        continue;

                    if (dist <= holeR)
                    {
                        row[x] = new Rgba32(12, 16, 22, 255);
                        continue;
                    }

                    if (dist > labelR)
                    {
                        var t = (dist - labelR) / ring;
                        if (t < 0f) t = 0f;
                        if (t > 1f) t = 1f;
                        row[x] = LerpRgb(0xA8, 0xB8, 0xC8, 0x3A, 0x44, 0x52, t);
                        if (labelRgba != null && dist > labelR + ring * 0.55f && dy < -labelR * 0.15f)
                            row[x] = LerpRgb(0xC8, 0xD8, 0xE8, row[x].R, row[x].G, row[x].B, 0.35f);
                        continue;
                    }

                    if (labelRgba == null)
                    {
                        row[x] = new Rgba32(26, 32, 44, 255);
                        continue;
                    }

                    var u = dx / labelR * 0.5f + 0.5f;
                    var v = dy / labelR * 0.5f + 0.5f;
                    var lx = (int)(u * (labelRgba.Width - 1));
                    var ly = (int)(v * (labelRgba.Height - 1));
                    row[x] = labelRgba[lx, ly];
                }
            }
        });
    }

    /// <summary>Frente + contracapa lado a lado (scan da caixa PS1).</summary>
    internal static void WriteJewelCase(string outPath, string frontPreviewPath, string? backPreviewPath)
    {
        using var front = Image.Load(frontPreviewPath);
        using var frontR = front.Clone(ctx => ctx.Resize(new ResizeOptions
        {
            Size = new Size(PreviewW, PreviewH),
            Mode = ResizeMode.Crop,
            Position = AnchorPositionMode.Center,
            Sampler = KnownResamplers.Bicubic,
        }));

        Image backR;
        var disposeBack = false;
        if (!string.IsNullOrEmpty(backPreviewPath) && File.Exists(backPreviewPath))
        {
            using var back = Image.Load(backPreviewPath);
            backR = back.Clone(ctx => ctx.Resize(new ResizeOptions
            {
                Size = new Size(PreviewW, PreviewH),
                Mode = ResizeMode.Crop,
                Position = AnchorPositionMode.Center,
                Sampler = KnownResamplers.Bicubic,
            }));
            disposeBack = true;
        }
        else
        {
            backR = new Image<Rgba32>(PreviewW, PreviewH, new Rgba32(38, 46, 58, 255));
            disposeBack = true;
        }

        using var jewel = new Image<Rgba32>(JewelW, PreviewH, new Rgba32(18, 22, 30, 255));
        jewel.Mutate(ctx =>
        {
            ctx.DrawImage(frontR, new Point(0, 0), 1f);
            ctx.DrawImage(backR, new Point(PreviewW + JewelSpine, 0), 1f);
        });

        if (disposeBack)
            backR.Dispose();

        SavePng(jewel, outPath);
    }

    private static Rgba32 LerpRgb(int r1, int g1, int b1, int r2, int g2, int b2, float t)
    {
        byte R = (byte)(r1 + (r2 - r1) * t);
        byte G = (byte)(g1 + (g2 - g1) * t);
        byte B = (byte)(b1 + (b2 - b1) * t);
        return new Rgba32(R, G, B, 255);
    }

    private static void SaveFit(Image image, string path, int maxW, int maxH)
    {
        using var copy = image.Clone(ctx => ctx.Resize(new ResizeOptions
        {
            Size = new Size(maxW, maxH),
            Mode = ResizeMode.Max,
            Sampler = KnownResamplers.Box,
        }));

        SavePng(copy, path);
    }

    private static void SaveCover(Image image, string path, int w, int h)
    {
        using var copy = image.Clone(ctx => ctx.Resize(new ResizeOptions
        {
            Size = new Size(w, h), Mode = ResizeMode.Max, Sampler = KnownResamplers.Bicubic,
        }));
        using var canvas = new Image<Rgba32>(w, h, PreviewBg);
        canvas.Mutate(ctx => ctx.DrawImage(copy, new Point((w - copy.Width) / 2, (h - copy.Height) / 2), 1f));
        SavePng(canvas, path);
    }

    internal static Image LoadBounded(byte[] bytes)
    {
        if (bytes.Length > 12 * 1024 * 1024) throw new InvalidDataException("Cover too large");
        var info = Image.Identify(bytes);
        if (info == null || info.Width < 8 || info.Height < 8 || (long)info.Width * info.Height > 16_000_000)
            throw new InvalidDataException("Invalid cover dimensions");
        return Image.Load(bytes);
    }

    internal static void WriteBack(string path, byte[] bytes)
    {
        using var image = LoadBounded(bytes);
        SaveCover(image, path, PreviewW, PreviewH);
    }

    internal static void SavePngBytes(string path, byte[] png)
    {
        using var image = LoadBounded(png);
        SavePng(image, path);
    }

    internal static void SaveCoverBytes(string path, byte[] png)
    {
        using var image = LoadBounded(png);
        SaveCover(image, path, PreviewW, PreviewH);
    }

    internal static void SaveThumbBytes(string path, byte[] png)
    {
        using var image = LoadBounded(png);
        SaveFit(image, path, Thumb, Thumb);
    }

    /// <summary>Grava PNG do servidor sem re-encode (TV: decode/fit pode falhar em ARM).</summary>
    internal static bool TryWritePngRaw(string path, byte[] png)
    {
        if (png == null || png.Length < 256 || png.Length > 12 * 1024 * 1024)
            return false;
        if (png[0] != 0x89 || png[1] != (byte)'P' || png[2] != (byte)'N' || png[3] != (byte)'G')
            return false;
        if (!ReadPngDimensions(png, out var w, out var h) || w < 2 || h < 2 || w > 2048 || h > 2048)
            return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, png);
                File.Move(temp, path, true);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }

            return true;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("cover-raw", ex);
            return false;
        }
    }

    internal static bool TryWriteThumbRaw(string path, byte[] png)
    {
        if (!TryWritePngRaw(path, png))
            return false;
        if (ReadPngDimensions(png, out var w, out var h) && w <= Thumb && h <= Thumb)
            return true;
        try
        {
            using var image = Image.Load(path);
            SaveFit(image, path, Thumb, Thumb);
            return true;
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("cover-thumb-raw", ex);
            try { File.Delete(path); } catch { /* ok */ }
            return false;
        }
    }

    private static bool ReadPngDimensions(byte[] png, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (png.Length < 24)
            return false;
        // IHDR width/height big-endian at bytes 16..23
        width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        return true;
    }

    internal static void WriteThumbFromPreviewFile(string previewPath, string thumbPath)
    {
        using var image = Image.Load(previewPath);
        SaveFit(image, thumbPath, Thumb, Thumb);
    }

    private static void SavePng(Image image, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            image.SaveAsPng(temp, new PngEncoder { CompressionLevel = PngCompressionLevel.BestSpeed });
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}