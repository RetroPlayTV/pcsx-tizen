namespace PcsxTizenTv;

internal enum VideoCategory { Image, Graphics, Effects, Performance }
internal enum VideoOptionPolicy { Immediate, OnResume, Reload }
internal enum VideoOptionId
{
    Profile, Aspect, Zoom, Left, Right, Top, Bottom, X, Y, ResetGeometry,
    Resolution, TextureFixup, HiResDownscaling, Dithering, Interlace, Overscan, Centering,
    CenterX, CenterY, CenterHeight, Threaded, Rgb32,
    Sampling, Scanlines, Strength, Thickness, FpsLimit, Hud, Reset, Preview, Sharp, Gamma, Contrast, Saturation, Brightness, Dedither, Scale, Compare, Beam, Gpu, Recover, PadOne, PadTwo, FrameSkip
}

