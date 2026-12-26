using System;
using System.IO;

namespace PcsxTizenTv;

/// <summary>Caps image presentation only; libretro timing and audio keep the game's content cadence.</summary>
internal static class VideoOutputFpsStore
{
    private static readonly int[] TargetOptions = { 0, 20, 25, 30, 40, 50, 60 };
    private static int _targetFps;
    private static string? _dataDir;

    internal static int TargetFps => _targetFps;
    internal static int EffectiveMaxFps => _targetFps == 0 ? 60 : Math.Min(_targetFps, 60);
    internal static string Label => _targetFps == 0
        ? UiLocale.Pick("Máximo 60 (padrão)", "Maximum 60 (default)", "Máximo 60 (predeterminado)")
        : $"{_targetFps} FPS";

    internal static void Load(string? dataDir)
    {
        _dataDir = dataDir;
        _targetFps = 0;
        if (string.IsNullOrEmpty(dataDir))
            return;

        try
        {
            var path = Path.Combine(dataDir, "video-output-fps.txt");
            if (!File.Exists(path) || !int.TryParse(File.ReadAllText(path).Trim(), out var value))
                return;
            foreach (var option in TargetOptions)
            {
                if (option == value)
                {
                    _targetFps = value;
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("video-output-fps-load", ex);
        }
    }

    internal static void Reset() { _targetFps = 0; Save(); }

    internal static void Cycle()
    {
        var index = Array.IndexOf(TargetOptions, _targetFps);
        _targetFps = TargetOptions[(index + 1) % TargetOptions.Length];
    }

    internal static void Save()
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            SettingsFile.Write(Path.Combine(_dataDir, "video-output-fps.txt"), _targetFps.ToString());
        }
        catch (Exception ex)
        {
            HostDiag.Fail("video-output-fps-save", ex);
        }
    }
}
