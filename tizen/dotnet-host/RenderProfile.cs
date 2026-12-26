using System.Collections.Generic;

namespace PcsxTizenTv;

/// <summary>TV performance tier: host GL + pcsx_rearmed core options.</summary>
internal enum RenderProfile
{
    Performance,
    Balanced,
    Quality,
    Retro, Original, Pixel, Tv4K, Custom,
}

internal sealed class VideoPresentSettings
{
    internal PictureEffects Effects;
    internal TextureFilterMode Filter = TextureFilterMode.Nearest;
    internal TvUpscaleSampling Sampling = TvUpscaleSampling.Auto;
    /// <summary>Sampling quality (1/2): GL uses 2x SSAA; NUI selects BoxThenLinear sampling.</summary>
    internal int Supersample = 1;
    /// <summary>EGL multisample (0/2/4). Só aplicado na criação do GLWindow.</summary>
    internal int MsaaSamples;
    internal AspectMode Aspect = AspectMode.Classic43;
    internal VideoGeometrySettings Geometry = VideoGeometrySettings.Default;
    internal bool IntegerScale;
    internal bool Letterbox43 = true;
    internal bool Scanlines;
    internal float ScanlineStrength = 0.35f;
    internal int ScanlineThickness = 1;
    /// <summary>Maximum NUI image updates per second; core timing remains tied to content FPS.</summary>
    internal int MaxPresentFps = 60;
    internal bool HudFps;
    internal bool HudMetrics;

    internal bool Matches(VideoPresentSettings other)
    {
        var a = Geometry;
        var b = other.Geometry;
        return Effects == other.Effects && Filter == other.Filter && Sampling == other.Sampling && Supersample == other.Supersample
            && MsaaSamples == other.MsaaSamples && Aspect == other.Aspect && IntegerScale == other.IntegerScale
            && Letterbox43 == other.Letterbox43 && Scanlines == other.Scanlines
            && ScanlineStrength == other.ScanlineStrength && ScanlineThickness == other.ScanlineThickness
            && MaxPresentFps == other.MaxPresentFps && HudFps == other.HudFps && HudMetrics == other.HudMetrics
            && a.Zoom == b.Zoom && a.Left == b.Left && a.Right == b.Right && a.Top == b.Top
            && a.Bottom == b.Bottom && a.X == b.X && a.Y == b.Y;
    }
}

internal enum TvUpscaleSampling
{
    Auto,
    Nearest,
    Smooth,
    Linear,
    SharpLinear,
}

internal enum TextureFilterMode
{
    Nearest,
    Linear,
}

internal static class RenderProfileDefs
{
    internal static RenderProfile TvCoreProfile(RenderProfile profile) => profile;

    internal static string Label(RenderProfile p) => p switch
    {
        RenderProfile.Performance => UiLocale.Pick("Desempenho", "Performance", "Rendimiento"),
        RenderProfile.Balanced => UiLocale.Pick("Equilibrado", "Balanced", "Equilibrado"),
        RenderProfile.Quality => "HD 3D",
        RenderProfile.Retro => UiLocale.Pick("CRT Clássico","Classic CRT","CRT clásico"),
        RenderProfile.Original => "Original PS1",
        RenderProfile.Pixel => "Pixel Perfect",
        RenderProfile.Tv4K => "TV 4K",
        RenderProfile.Custom => UiLocale.Pick("Personalizado","Custom","Personalizado"),
        _ => "Equilibrado",
    };

    internal static VideoPresentSettings Present(RenderProfile p) => p switch
    {
        RenderProfile.Performance => new VideoPresentSettings
        {
            Filter = TextureFilterMode.Nearest,
            Supersample = 1,
            MsaaSamples = 0,
            IntegerScale = false,
            Letterbox43 = true,
            Scanlines = false,
            HudFps = false,
            HudMetrics = false,
        },
        RenderProfile.Original => new VideoPresentSettings(),
        RenderProfile.Pixel => new VideoPresentSettings { IntegerScale = true, Aspect = AspectMode.Integer43 },
        RenderProfile.Tv4K => new VideoPresentSettings { Filter = TextureFilterMode.Linear, Effects = PictureStore.Default(p) },
        RenderProfile.Balanced => new VideoPresentSettings
        {
            Filter = TextureFilterMode.Linear,
            Supersample = 1,
            MsaaSamples = 0,
            IntegerScale = false,
            Letterbox43 = true,
            Scanlines = false,
            HudFps = false,
            HudMetrics = false,
        },
        RenderProfile.Retro => new VideoPresentSettings
        {
            Filter = TextureFilterMode.Nearest,
            Scanlines = true,
            ScanlineStrength = 0.35f,
        },
        RenderProfile.Quality => new VideoPresentSettings
        {
            Filter = TextureFilterMode.Linear,
            Supersample = 1,
            MsaaSamples = 0,
            IntegerScale = false,
            Letterbox43 = true,
            Scanlines = false,
            ScanlineStrength = 0.35f,
            HudFps = false,
            HudMetrics = false,
        },
        _ => Present(RenderProfile.Balanced),
    };

    /// <summary>Keys the core reads via RETRO_ENVIRONMENT_GET_VARIABLE.</summary>
    internal static IReadOnlyList<KeyValuePair<string, string>> CoreOptions(RenderProfile p)
    {
        // Only video options belong to a graphics preset.
        var enhanced = Enhanced(p);
        return new List<KeyValuePair<string, string>>
        {
            new("pcsx_rearmed_frameskip_type", "disabled"),
            new("pcsx_rearmed_neon_enhancement_enable", enhanced ? "enabled" : "disabled"),
            new("pcsx_rearmed_neon_enhancement_tex_adj_v2", enhanced ? "enabled" : "disabled"),
            new("pcsx_rearmed_dithering", p == RenderProfile.Performance ? "disabled" : "enabled"),
            new("pcsx_rearmed_scale_hires", "disabled"),
            new("pcsx_rearmed_gpu_thread_rendering", "enabled"),
        };
    }

    internal static bool Enhanced(RenderProfile p) => p is RenderProfile.Quality or RenderProfile.Tv4K;
    internal static RenderProfile Next(RenderProfile p) => p switch
    {
        RenderProfile.Performance => RenderProfile.Balanced,
        RenderProfile.Balanced => RenderProfile.Quality,
        RenderProfile.Quality => RenderProfile.Retro,
        RenderProfile.Retro => RenderProfile.Original,
        RenderProfile.Original => RenderProfile.Pixel,
        RenderProfile.Pixel => RenderProfile.Tv4K,
        RenderProfile.Tv4K => RenderProfile.Custom,
        _ => RenderProfile.Performance,
    };
}
