using System;

namespace PcsxTizenTv;

internal readonly struct VideoViewportRect
{
    internal VideoViewportRect(int x, int y, int width, int height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    internal int X { get; }
    internal int Y { get; }
    internal int Width { get; }
    internal int Height { get; }

    public override bool Equals(object? obj) =>
        obj is VideoViewportRect other
        && X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = X;
            hash = (hash * 397) ^ Y;
            hash = (hash * 397) ^ Width;
            return (hash * 397) ^ Height;
        }
    }
}

/// <summary>Shared aspect and integer-scaling geometry for the NUI and GL presenters.</summary>
internal static class VideoViewport
{
    internal static VideoViewportRect Output(int width, int height, int frameWidth, int frameHeight,
        double aspect, VideoViewportRect crop, VideoPresentSettings settings)
    {
        // Underscan scales the destination, never throws away source pixels.
        var zoom = settings.Geometry.Zoom;
        if (zoom is >= 80 and < 100)
        {
            var w = Math.Max(1, width * zoom / 100);
            var h = Math.Max(1, height * zoom / 100);
            var rect = OutputAtSize(w, h, frameWidth, frameHeight, aspect, crop, settings);
            return new VideoViewportRect((width - rect.Width) / 2, (height - rect.Height) / 2, rect.Width, rect.Height);
        }
        return OutputAtSize(width, height, frameWidth, frameHeight, aspect, crop, settings);
    }

    private static VideoViewportRect OutputAtSize(int width, int height, int frameWidth, int frameHeight,
        double aspect, VideoViewportRect crop, VideoPresentSettings settings)
    {
        if (settings.Aspect is not (AspectMode.Classic43 or AspectMode.Integer43))
            return new VideoViewportRect(0, 0, width, height);
        if (frameWidth > 0 && frameHeight > 0 && crop.Width > 0 && crop.Height > 0)
            aspect *= (crop.Width / (double)frameWidth) / (crop.Height / (double)frameHeight);
        return Fit(width, height, crop.Height > 0 ? crop.Height : frameHeight, aspect, settings.IntegerScale);
    }

    internal static VideoViewportRect Fit(int viewWidth, int viewHeight, int frameHeight,
        double aspect, bool integerScale)
    {
        viewWidth = Math.Max(1, viewWidth);
        viewHeight = Math.Max(1, viewHeight);
        if (double.IsNaN(aspect) || double.IsInfinity(aspect) || aspect < 0.5 || aspect > 4)
            aspect = 4.0 / 3.0;
        var height = Math.Min(viewHeight, Math.Max(1, (int)Math.Round(viewWidth / aspect)));
        var width = Math.Min(viewWidth, Math.Max(1, (int)Math.Round(height * aspect)));
        if (integerScale && frameHeight > 0)
        {
            var scale = Math.Min(height / frameHeight, (int)Math.Floor(viewWidth / (frameHeight * aspect)));
            if (scale >= 1)
            {
                height = frameHeight * scale;
                width = Math.Min(viewWidth, Math.Max(1, (int)Math.Round(height * aspect)));
            }
        }
        return new VideoViewportRect((viewWidth - width) / 2, (viewHeight - height) / 2, width, height);
    }

    internal static VideoViewportRect SourceCrop(int width, int height, double contentAspect,
        int viewWidth, int viewHeight, AspectMode mode, VideoGeometrySettings settings)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        var l = width * settings.Left / 100;
        var r = width * settings.Right / 100;
        var t = height * settings.Top / 100;
        var b = height * settings.Bottom / 100;
        var cw = Math.Max(1, width - l - r);
        var ch = Math.Max(1, height - t - b);
        if (mode == AspectMode.Zoom)
        {
            var sourceAspect = contentAspect * (cw / (double)width) / (ch / (double)height);
            var targetAspect = Math.Max(1, viewWidth) / (double)Math.Max(1, viewHeight);
            if (sourceAspect > targetAspect)
            {
                var next = Math.Max(1, (int)Math.Round(cw * targetAspect / sourceAspect));
                l += (cw - next) / 2;
                cw = next;
            }
            else
            {
                var next = Math.Max(1, (int)Math.Round(ch * sourceAspect / targetAspect));
                t += (ch - next) / 2;
                ch = next;
            }
        }
        var zw = Math.Max(1, cw * 100 / Math.Max(100, settings.Zoom));
        var zh = Math.Max(1, ch * 100 / Math.Max(100, settings.Zoom));
        l += (cw - zw) / 2;
        t += (ch - zh) / 2;
        l = Math.Clamp(l + width * settings.X / 100, 0, width - zw);
        t = Math.Clamp(t + height * settings.Y / 100, 0, height - zh);
        return new VideoViewportRect(l, t, zw, zh);
    }

    internal static void CopyCrop(byte[] source, int sourceWidth, VideoViewportRect crop, byte[] destination)
    {
        for (var y = 0; y < crop.Height; y++)
            Buffer.BlockCopy(source, ((crop.Y + y) * sourceWidth + crop.X) * 4,
                destination, y * crop.Width * 4, crop.Width * 4);
    }

    internal static VideoViewportRect Compute(
        int viewWidth,
        int viewHeight,
        int frameWidth,
        int frameHeight,
        bool letterbox43,
        bool integerScale)
    {
        viewWidth = Math.Max(1, viewWidth);
        viewHeight = Math.Max(1, viewHeight);
        if (!letterbox43)
            return new VideoViewportRect(0, 0, viewWidth, viewHeight);

        // PS1 framebuffer widths vary by video mode (including 512x240), but those
        // modes are still displayed as 4:3 on a television. Correct the pixel
        // aspect ratio here instead of treating raw framebuffer pixels as square.
        const double contentAspect = 4.0 / 3.0;
        var viewAspect = viewWidth / (double)viewHeight;
        int drawWidth;
        int drawHeight;
        if (viewAspect > contentAspect)
        {
            drawHeight = viewHeight;
            drawWidth = (int)Math.Round(drawHeight * contentAspect);
        }
        else
        {
            drawWidth = viewWidth;
            drawHeight = (int)Math.Round(drawWidth / contentAspect);
        }

        if (integerScale && frameWidth > 0 && frameHeight > 0)
        {
            // Integer scaling follows source rows. Horizontal PS1 pixels are not
            // square, so deriving the scale from frameWidth distorts 368/512-wide
            // modes away from 4:3.
            var scaleX = (int)Math.Floor(drawWidth / (frameHeight * contentAspect));
            var scaleY = drawHeight / frameHeight;
            var scale = Math.Min(scaleX, scaleY);
            if (scale >= 1)
            {
                drawHeight = frameHeight * scale;
                drawWidth = (int)Math.Round(drawHeight * contentAspect);
            }
        }

        var width = Math.Min(viewWidth, Math.Max(1, drawWidth));
        var height = Math.Min(viewHeight, Math.Max(1, drawHeight));
        return new VideoViewportRect(
            (viewWidth - width) / 2,
            (viewHeight - height) / 2,
            width,
            height);
    }
}
