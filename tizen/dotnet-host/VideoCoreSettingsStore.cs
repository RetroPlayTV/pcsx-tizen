using System;
using System.Collections.Generic;
using System.IO;

namespace PcsxTizenTv;

internal enum VideoCoreSetting
{
    EnhancedResolution,
    HiResDownscaling,
    TextureFixup,
    Dithering,
    ThreadedRendering,
    InterlacedVideo,
    Rgb32Output,
    HorizontalOverscan,
    ScreenCentering,
    CenteringX,
    CenteringY,
    CenteringHeight,
}

/// <summary>Saved video overrides for the options implemented by this PCSX ReARMed build.</summary>
internal static class VideoCoreSettingsStore
{
    private static readonly int[] HeightAdjustments = { -64, -48, -40, -32, -24, -16, -8, -7, -6, -5, -4, -3, -2, -1, 0 };
    private static string? _dataDir;
    private static int _enhancedResolution;
    private static int _hiResDownscaling;
    private static int _textureFixup;
    private static int _dithering;
    private static int _threadedRendering;
    private static int _interlacedVideo;
    private static int _rgb32Output;
    private static int _horizontalOverscan;
    private static int _screenCentering;
    private static int _centeringX;
    private static int _centeringY;
    private static int _centeringHeightIndex = HeightAdjustments.Length - 1;
    private static volatile int _frameSkip; // 0 = Automático (default), 1 = Desligado

    internal static string FrameSkipChoiceLabel(int choice) => choice == 1
        ? UiLocale.Pick("Desligado", "Off", "Apagado")
        : UiLocale.Pick("Automático", "Automatic", "Automático");
    internal static string FrameSkipLabel => FrameSkipChoiceLabel(_frameSkip);
    internal static bool FrameSkipGlobalAuto => _frameSkip == 0;
    /// <summary>Global setting with the per-game override (core thread reads this every frame).</summary>
    internal static bool FrameSkipEffective =>
        GameVideoProfileStore.Effective(VideoOptionId.FrameSkip, _frameSkip) == 0;
    internal static void CycleFrameSkip()
    {
        _frameSkip = _frameSkip == 0 ? 1 : 0;
        Persist("video-core-frameskip.txt", Token(_frameSkip, "auto", "disabled"));
    }

    internal static string EnhancedResolutionLabel(RenderProfile profile) => _enhancedResolution switch
    {
        1 => "1×",
        2 => "2×",
        _ => TriStateLabel(0) + (EnhancedEnabled(profile) ? " (2×)" : " (1×)"),
    };
    internal static string HiResDownscalingLabel => TriStateLabel(_hiResDownscaling);
    internal static string TextureFixupLabel => TriStateLabel(_textureFixup);
    internal static string DitheringLabel => _dithering switch
    {
        1 => UiLocale.Pick("Desligado", "Off", "Apagado"),
        2 => UiLocale.Pick("Ligado", "On", "Activo"),
        3 => UiLocale.Pick("Forçar", "Force", "Forzar"),
        _ => UiLocale.Pick("Auto (perfil)", "Auto (profile)", "Auto (perfil)"),
    };
    internal static string ThreadedRenderingLabel => _threadedRendering switch
    {
        1 => UiLocale.Pick("Auto (CPU)", "Auto (CPU)", "Auto (CPU)"),
        2 => UiLocale.Pick("Desligado", "Off", "Apagado"),
        3 => UiLocale.Pick("Ligado", "On", "Activo"),
        _ => UiLocale.Pick("Auto (perfil)", "Auto (profile)", "Auto (perfil)"),
    };
    internal static string InterlacedVideoLabel => _interlacedVideo switch
    {
        1 => UiLocale.Pick("Desligado", "Off", "Apagado"),
        2 => UiLocale.Pick("Ligado", "On", "Activo"),
        _ => "Auto",
    };
    internal static string Rgb32OutputLabel => _rgb32Output == 0
        ? UiLocale.Pick("Desligado (próximo jogo)", "Off (next game)", "Apagado (próximo juego)")
        : UiLocale.Pick("Ligado (próximo jogo)", "On (next game)", "Activo (próximo juego)");
    internal static string HorizontalOverscanLabel => _horizontalOverscan switch
    {
        1 => "Auto",
        2 => "Hack",
        _ => UiLocale.Pick("Desligado", "Off", "Apagado"),
    };
    internal static string ScreenCenteringLabel => _screenCentering switch
    {
        1 => UiLocale.Pick("Controlado pelo jogo", "Game-controlled", "Controlado por el juego"),
        2 => "Borderless",
        3 => UiLocale.Pick("Manual", "Manual", "Manual"),
        _ => "Auto",
    };
    internal static string CenteringXLabel => _centeringX.ToString("+0;-0;0");
    internal static string CenteringYLabel => _centeringY.ToString("+0;-0;0");
    internal static string CenteringHeightLabel => HeightAdjustments[_centeringHeightIndex].ToString("+0;-0;0");

    internal static void Load(string? dataDir)
    {
        _dataDir = dataDir;
        _enhancedResolution = ReadChoice("video-core-enhanced-resolution.txt", "auto", "disabled", "enabled");
        _hiResDownscaling = ReadChoice("video-core-hires-downscaling.txt", "auto", "disabled", "enabled");
        _textureFixup = ReadChoice("video-core-texture-fixup.txt", "auto", "disabled", "enabled");
        _dithering = ReadChoice("video-core-dithering.txt", "auto", "disabled", "enabled", "force");
        _threadedRendering = ReadChoice("video-core-threaded-rendering.txt", "profile", "auto", "disabled", "enabled");
        _interlacedVideo = ReadChoice("video-core-interlaced-video.txt", "auto", "disabled", "enabled");
        _rgb32Output = ReadChoice("video-core-rgb32-output.txt", "disabled", "enabled");
        _horizontalOverscan = ReadChoice("video-core-horizontal-overscan.txt", "disabled", "auto", "hack");
        _screenCentering = ReadChoice("video-core-screen-centering.txt", "auto", "game", "borderless", "manual");
        _centeringX = ReadInteger("video-core-centering-x.txt", -16, 16, 2, 0);
        _centeringY = ReadInteger("video-core-centering-y.txt", -16, 16, 1, 0);
        _frameSkip = ReadChoice("video-core-frameskip.txt", "auto", "disabled");
        var height = ReadHeightAdjustment("video-core-centering-height.txt");
        _centeringHeightIndex = Array.IndexOf(HeightAdjustments, height);
        if (_centeringHeightIndex < 0)
            _centeringHeightIndex = HeightAdjustments.Length - 1;
    }

    internal static bool EnhancedEnabled(RenderProfile profile) =>
        _enhancedResolution == 2 || (_enhancedResolution == 0 && RenderProfileDefs.Enhanced(profile));

    internal static bool HasOverrides => _enhancedResolution != 0 || _hiResDownscaling != 0
        || _textureFixup != 0 || _dithering != 0 || _threadedRendering != 0 || _interlacedVideo != 0
        || _rgb32Output != 0 || _horizontalOverscan != 0 || _screenCentering != 0
        || _centeringX != 0 || _centeringY != 0 || _centeringHeightIndex != HeightAdjustments.Length - 1
        || _frameSkip != 0;

    internal static void Reset()
    {
        _enhancedResolution = _hiResDownscaling = _textureFixup = _dithering = _threadedRendering = 0;
        _interlacedVideo = _rgb32Output = _horizontalOverscan = _screenCentering = _centeringX = _centeringY = 0;
        _centeringHeightIndex = HeightAdjustments.Length - 1;
        _frameSkip = 0;
        Save();
    }

    internal static void Save()
    {
        Persist("video-core-enhanced-resolution.txt", Token(_enhancedResolution, "auto", "disabled", "enabled"));
        Persist("video-core-hires-downscaling.txt", Token(_hiResDownscaling, "auto", "disabled", "enabled"));
        Persist("video-core-texture-fixup.txt", Token(_textureFixup, "auto", "disabled", "enabled"));
        Persist("video-core-dithering.txt", Token(_dithering, "auto", "disabled", "enabled", "force"));
        Persist("video-core-threaded-rendering.txt", Token(_threadedRendering, "profile", "auto", "disabled", "enabled"));
        Persist("video-core-interlaced-video.txt", Token(_interlacedVideo, "auto", "disabled", "enabled"));
        Persist("video-core-rgb32-output.txt", Token(_rgb32Output, "disabled", "enabled"));
        Persist("video-core-horizontal-overscan.txt", Token(_horizontalOverscan, "disabled", "auto", "hack"));
        Persist("video-core-screen-centering.txt", Token(_screenCentering, "auto", "game", "borderless", "manual"));
        Persist("video-core-centering-x.txt", _centeringX.ToString());
        Persist("video-core-centering-y.txt", _centeringY.ToString());
        Persist("video-core-centering-height.txt", HeightAdjustments[_centeringHeightIndex].ToString());
        Persist("video-core-frameskip.txt", Token(_frameSkip, "auto", "disabled"));
    }

    internal static void Cycle(VideoCoreSetting setting)
    {
        switch (setting)
        {
            case VideoCoreSetting.EnhancedResolution: CycleEnhancedResolution(); break;
            case VideoCoreSetting.HiResDownscaling: CycleHiResDownscaling(); break;
            case VideoCoreSetting.TextureFixup: CycleTextureFixup(); break;
            case VideoCoreSetting.Dithering: CycleDithering(); break;
            case VideoCoreSetting.ThreadedRendering: CycleThreadedRendering(); break;
            case VideoCoreSetting.InterlacedVideo: CycleInterlacedVideo(); break;
            case VideoCoreSetting.Rgb32Output: CycleRgb32Output(); break;
            case VideoCoreSetting.HorizontalOverscan: CycleHorizontalOverscan(); break;
            case VideoCoreSetting.ScreenCentering: CycleScreenCentering(); break;
            case VideoCoreSetting.CenteringX: CycleCenteringX(); break;
            case VideoCoreSetting.CenteringY: CycleCenteringY(); break;
            case VideoCoreSetting.CenteringHeight: CycleCenteringHeight(); break;
        }
    }

    internal static IReadOnlyDictionary<string, string> CoreOptions(RenderProfile profile)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var option in RenderProfileDefs.CoreOptions(profile))
            options[option.Key] = option.Value;

        AddChoice(options, _enhancedResolution, "pcsx_rearmed_neon_enhancement_enable", "auto", "disabled", "enabled");
        AddChoice(options, _hiResDownscaling, "pcsx_rearmed_scale_hires", "auto", "disabled", "enabled");
        AddChoice(options, _textureFixup, "pcsx_rearmed_neon_enhancement_tex_adj_v2", "auto", "disabled", "enabled");
        AddChoice(options, _dithering, "pcsx_rearmed_dithering", "auto", "disabled", "enabled", "force");
        AddChoice(options, _threadedRendering, "pcsx_rearmed_gpu_thread_rendering", "profile", "auto", "disabled", "enabled");
        AddChoice(options, _interlacedVideo, "pcsx_rearmed_neon_interlace_enable_v2", "auto", "disabled", "enabled");
        options["pcsx_rearmed_neon_interlace_enable_v2"] = _interlacedVideo switch
        {
            1 => "disabled", 2 => "enabled", _ => "auto",
        };
        options["pcsx_rearmed_rgb32_output"] = _rgb32Output == 0 ? "disabled" : "enabled";
        options["pcsx_rearmed_show_overscan"] = _horizontalOverscan switch
        {
            1 => "auto",
            2 => "hack",
            _ => "disabled",
        };
        options["pcsx_rearmed_screen_centering"] = _screenCentering switch
            {
                1 => "game",
                2 => "borderless",
                3 => "manual",
                _ => "auto",
            };
        options["pcsx_rearmed_screen_centering_x"] = _centeringX.ToString(System.Globalization.CultureInfo.InvariantCulture);
        options["pcsx_rearmed_screen_centering_y"] = _centeringY.ToString(System.Globalization.CultureInfo.InvariantCulture);
        options["pcsx_rearmed_screen_centering_h_adj"] = HeightAdjustments[_centeringHeightIndex].ToString(System.Globalization.CultureInfo.InvariantCulture);
        GameVideoProfileStore.ApplyCore(options);
        return options;
    }

    internal static int RequestedResolution => _enhancedResolution;

    internal static void SelectResolution(int index)
    {
        if (index < 0 || index > 2) throw new ArgumentOutOfRangeException(nameof(index));
        _enhancedResolution = index;
        Persist("video-core-enhanced-resolution.txt", Token(index, "auto", "disabled", "enabled"));
    }

    internal static void CycleEnhancedResolution() => Cycle(ref _enhancedResolution, 3, "video-core-enhanced-resolution.txt", "auto", "disabled", "enabled");
    internal static void CycleHiResDownscaling() => Cycle(ref _hiResDownscaling, 3, "video-core-hires-downscaling.txt", "auto", "disabled", "enabled");
    internal static void CycleTextureFixup() => Cycle(ref _textureFixup, 3, "video-core-texture-fixup.txt", "auto", "disabled", "enabled");
    internal static void CycleDithering() => Cycle(ref _dithering, 4, "video-core-dithering.txt", "auto", "disabled", "enabled", "force");
    internal static void CycleThreadedRendering() => Cycle(ref _threadedRendering, 4, "video-core-threaded-rendering.txt", "profile", "auto", "disabled", "enabled");
    internal static void CycleInterlacedVideo() => Cycle(ref _interlacedVideo, 3, "video-core-interlaced-video.txt", "auto", "disabled", "enabled");
    internal static void CycleRgb32Output() => Cycle(ref _rgb32Output, 2, "video-core-rgb32-output.txt", "disabled", "enabled");
    internal static void CycleHorizontalOverscan() => Cycle(ref _horizontalOverscan, 3, "video-core-horizontal-overscan.txt", "disabled", "auto", "hack");
    internal static void CycleScreenCentering() => Cycle(ref _screenCentering, 4, "video-core-screen-centering.txt", "auto", "game", "borderless", "manual");

    internal static void CycleCenteringX()
    {
        _centeringX = _centeringX >= 16 ? -16 : _centeringX + 2;
        Persist("video-core-centering-x.txt", _centeringX.ToString());
    }

    internal static void CycleCenteringY()
    {
        _centeringY = _centeringY >= 16 ? -16 : _centeringY + 1;
        Persist("video-core-centering-y.txt", _centeringY.ToString());
    }

    internal static void CycleCenteringHeight()
    {
        _centeringHeightIndex = (_centeringHeightIndex + 1) % HeightAdjustments.Length;
        Persist("video-core-centering-height.txt", HeightAdjustments[_centeringHeightIndex].ToString());
    }

    private static string TriStateLabel(int value) => value switch
    {
        1 => UiLocale.Pick("Desligado", "Off", "Apagado"),
        2 => UiLocale.Pick("Ligado", "On", "Activo"),
        _ => UiLocale.Pick("Auto (perfil)", "Auto (profile)", "Auto (perfil)"),
    };

    private static void AddChoice(Dictionary<string, string> options, int choice, string key, params string[] values)
    {
        if (choice == 0)
            return;
        // Auto for boolean NEON and scaling options resolves to the preset's
        // explicit value. The core does not recognize "auto" for those keys.
        options[key] = values[choice];
    }

    private static void Cycle(ref int value, int count, string file, params string[] tokens)
    {
        value = (value + 1) % count;
        Persist(file, tokens[value]);
    }

    private static int ReadChoice(string file, params string[] tokens)
    {
        if (string.IsNullOrEmpty(_dataDir))
            return 0;
        try
        {
            var path = Path.Combine(_dataDir, file);
            if (!File.Exists(path))
                return 0;
            var value = File.ReadAllText(path).Trim();
            for (var i = 0; i < tokens.Length; i++)
                if (string.Equals(value, tokens[i], StringComparison.OrdinalIgnoreCase))
                    return i;
        }
        catch
        {
        }
        return 0;
    }

    private static int ReadInteger(string file, int min, int max, int step, int fallback)
    {
        if (string.IsNullOrEmpty(_dataDir))
            return fallback;
        try
        {
            var path = Path.Combine(_dataDir, file);
            if (!File.Exists(path) || !int.TryParse(File.ReadAllText(path).Trim(), out var value))
                return fallback;
            return value >= min && value <= max && (value - min) % step == 0 ? value : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static int ReadHeightAdjustment(string file)
    {
        if (string.IsNullOrEmpty(_dataDir))
            return 0;
        try
        {
            var path = Path.Combine(_dataDir, file);
            return File.Exists(path) && int.TryParse(File.ReadAllText(path).Trim(), out var value)
                ? value
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static string Token(int choice, params string[] tokens) =>
        tokens[Math.Clamp(choice, 0, tokens.Length - 1)];

    private static void Persist(string file, string value)
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            SettingsFile.Write(Path.Combine(_dataDir, file), value);
        }
        catch
        {
        }
    }
}
