using System;
using System.IO;


namespace PcsxTizenTv;

/// <summary>Modo de amostragem DALi ao ajustar o framebuffer à área de vídeo.</summary>
internal static class VideoUpscaleStore
{
    private static TvUpscaleSampling _sampling = TvUpscaleSampling.Auto;
    private static string? _dataDir;

    internal static TvUpscaleSampling Sampling => _sampling;

    internal static string Label => _sampling switch
    {
        TvUpscaleSampling.Nearest => UiLocale.Pick("Pixels (Nearest)", "Pixels (Nearest)", "Píxeles (Nearest)"),
        TvUpscaleSampling.Linear => "Bilinear",
        TvUpscaleSampling.SharpLinear => UiLocale.Pick("Bilinear nítido", "Sharp bilinear", "Bilineal nítido"),
        TvUpscaleSampling.Smooth => UiLocale.Pick("Suave (Box)", "Smooth (Box)", "Suave (Box)"),
        _ => UiLocale.Pick("Auto (perfil)", "Auto (profile)", "Auto (perfil)"),
    };

    internal static void Load(string? dataDir)
    {
        _dataDir = dataDir;
        _sampling = TvUpscaleSampling.Auto;
        if (string.IsNullOrEmpty(dataDir))
            return;
        try
        {
            var path = System.IO.Path.Combine(dataDir, "render-upscale.txt");
            if (!File.Exists(path))
                return;
            var t = File.ReadAllText(path).Trim().ToLowerInvariant();
            _sampling = t switch
            {
                "nearest" or "pixel" or "nitido" => TvUpscaleSampling.Nearest,
                "linear" or "bilinear" => TvUpscaleSampling.Linear,
                "sharp-linear" => TvUpscaleSampling.SharpLinear,
                "smooth" or "suave" or "box" => TvUpscaleSampling.Smooth,
                _ => TvUpscaleSampling.Auto,
            };
        }
        catch
        {
            /* ok */
        }
    }

    internal static void Cycle()
    {
        _sampling = _sampling switch
        {
            TvUpscaleSampling.Auto => TvUpscaleSampling.Nearest,
            TvUpscaleSampling.Nearest => TvUpscaleSampling.Linear,
            TvUpscaleSampling.Linear => TvUpscaleSampling.SharpLinear,
            // BoxThenLinear remains readable for existing preferences until TV validation.
            _ => TvUpscaleSampling.Auto,
        };
        Persist();
    }

    internal static void Select(TvUpscaleSampling mode)
    {
        _sampling = mode;
        Persist();
    }

    internal static void UseProfile() { _sampling = TvUpscaleSampling.Auto; Persist(); }
    internal static void Save() => Persist();

    private static void Persist()
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            var token = _sampling switch
            {
                TvUpscaleSampling.Nearest => "nearest",
                TvUpscaleSampling.Linear => "linear",
                TvUpscaleSampling.SharpLinear => "sharp-linear",
                TvUpscaleSampling.Smooth => "smooth",
                _ => "auto",
            };
            SettingsFile.Write(System.IO.Path.Combine(_dataDir, "render-upscale.txt"), token);
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("render-upscale-save", ex);
        }
    }
}
