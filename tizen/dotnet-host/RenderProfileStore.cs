using System;
using System.IO;

namespace PcsxTizenTv;

internal static class RenderProfileStore
{
    private static RenderProfile _current = RenderProfile.Performance;
    private static int _ssUser;
    private static string? _dataDir;
    private static int _scanStrengthPercent = -1;
    private static int _scanThickness = -1;

    internal static RenderProfile Current => _current;
    internal static string Label => RenderProfileDefs.Label(_current) + (_current != RenderProfile.Custom && IsCustom
        ? UiLocale.Pick(" / Personalizado", " / Custom", " / Personalizado") : "");

    private static bool IsCustom
    {
        get
        {
            var preset = RenderProfileDefs.Present(_current);
            var g = VideoGeometryStore.Current;
            return PictureStore.Current != PictureStore.Default(_current) || VideoCoreSettingsStore.HasOverrides
                || AspectModeStore.Current != preset.Aspect
                || g.Zoom != 100 || g.Left != 0 || g.Right != 0 || g.Top != 0 || g.Bottom != 0 || g.X != 0 || g.Y != 0
                || VideoUpscaleStore.Sampling != TvUpscaleSampling.Auto || VideoOutputFpsStore.TargetFps != 0
                || (_filterUser >= 0 && _filterUser != (preset.Filter == TextureFilterMode.Linear ? 1 : 0))
                || (_scanUser >= 0 && _scanUser != (preset.Scanlines ? 1 : 0))
                || (_scanStrengthPercent >= 0 && _scanStrengthPercent != 35) || _scanThickness > 1;
        }
    }

    internal static VideoPresentSettings PresentSettings
    {
        get
        {
            var s = RenderProfileDefs.Present(_current);
            s.Effects = PictureStore.Current;
            s.Supersample = EffectiveSupersample;
            s.MaxPresentFps = VideoOutputFpsStore.EffectiveMaxFps;
            AspectModeStore.ApplyTo(s);
            s.Geometry = VideoGeometryStore.Current;
            s.Sampling = VideoUpscaleStore.Sampling;
            if (_filterUser == 0)
                s.Filter = TextureFilterMode.Nearest;
            else if (_filterUser == 1)
                s.Filter = TextureFilterMode.Linear;
            if (_scanUser == 0)
                s.Scanlines = false;
            else if (_scanUser == 1)
            {
                s.Scanlines = true;
                if (s.ScanlineStrength <= 0f)
                    s.ScanlineStrength = 0.35f;
            }

            if (_scanStrengthPercent >= 0)
                s.ScanlineStrength = _scanStrengthPercent / 100f;
            if (_scanThickness is >= 1 and <= 4)
                s.ScanlineThickness = _scanThickness;

            GameVideoProfileStore.ApplyTo(s);
            return s;
        }
    }

    internal static int EffectiveSupersample => _ssUser switch
    {
        1 => 1,
        2 or 4 => 2,
        _ => RenderProfileDefs.Present(_current).Supersample,
    };

    internal static string ScanlineLabel =>
        PresentSettings.Scanlines ? "on" : "off";

    internal static string ScanlineStrengthLabel =>
        $"{Math.Clamp((int)Math.Round(PresentSettings.ScanlineStrength * 100f), 0, 100)}%";

    internal static string ScanlineThicknessLabel => PresentSettings.ScanlineThickness switch
    {
        1 => UiLocale.Pick("1 linha", "1 line", "1 línea"),
        var n => UiLocale.Pick($"{n} linhas", $"{n} lines", $"{n} líneas"),
    };

    private static int _filterUser = -1;
    private static int _scanUser = -1;

    internal static void Load(string? dataDir)
    {
        _dataDir = dataDir;
        PictureStore.Load(null, RenderProfile.Performance);
        _current = RenderProfile.Performance;
        _ssUser = 0;
        _filterUser = _scanUser = _scanStrengthPercent = _scanThickness = -1;
        if (string.IsNullOrEmpty(dataDir))
            return;
        try
        {
            var path = Path.Combine(dataDir, "render-profile.txt");
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path).Trim().ToLowerInvariant();
                _current = text switch
                {
                    "performance" or "leve" or "perf" => RenderProfile.Performance,
                    "quality" or "qualidade" or "high" => RenderProfile.Quality,
                    "original" => RenderProfile.Original,
                    "pixel" => RenderProfile.Pixel,
                    "tv4k" => RenderProfile.Tv4K,
                    "custom" => RenderProfile.Custom,
                    "retro" or "crt" => RenderProfile.Retro,
                    _ => RenderProfile.Balanced,
                };
            }

            var aaPath = Path.Combine(dataDir, "render-aa.txt");
            if (File.Exists(aaPath) &&
                int.TryParse(File.ReadAllText(aaPath).Trim(), out var ss) &&
                ss is 1 or 2 or 4)
                _ssUser = ss == 1 ? 1 : 2;
            _filterUser = ReadTri(Path.Combine(dataDir, "render-filter.txt"));
            _scanUser = ReadTri(Path.Combine(dataDir, "render-scan.txt"));
            _scanStrengthPercent = ReadStrength(Path.Combine(dataDir, "render-scan-strength.txt"));
            _scanThickness = ReadAllowedInt(Path.Combine(dataDir, "render-scan-thickness.txt"), 1, 2, 3, 4);
            // Missing or invalid values fall back independently to the preset.
        }
        catch (Exception ex)
        {
            HostDiag.Fail("render-profile-load", ex);
        }
        PictureStore.Load(dataDir, _current);
    }

    internal static void CycleScanlines()
    {
        _scanUser = PresentSettings.Scanlines ? 0 : 1;
        PersistTri("render-scan.txt", _scanUser);
    }

    internal static void CycleScanlineStrength()
    {
        var current = (int)Math.Round(PresentSettings.ScanlineStrength * 100f);
        _scanStrengthPercent = current >= 100 ? 10 : Math.Min(100, Math.Max(10, current + 5));
        PersistValue("render-scan-strength.txt", _scanStrengthPercent);
    }

    internal static void CycleScanlineThickness()
    {
        _scanThickness = PresentSettings.ScanlineThickness % 4 + 1;
        PersistValue("render-scan-thickness.txt", _scanThickness);
    }

    internal static void CycleNext() => ResetTo(RenderProfileDefs.Next(_current), preserveGeometry: true);

    private static void ApplyPresetValues()
    {
        var preset = RenderProfileDefs.Present(_current);
        _filterUser = preset.Filter == TextureFilterMode.Linear ? 1 : 0;
        _scanUser = preset.Scanlines ? 1 : 0;
        _ssUser = preset.Supersample > 1 ? 2 : 1;
    }

    internal static void ResetTo(RenderProfile profile, bool resetOutputLimit = false, bool preserveGeometry = false)
    {
        SettingsFile.Batch(_dataDir, () =>
        {
            if (profile == RenderProfile.Custom)
            {
                // Freeze inherited values before leaving the base preset.
                var previous = PresentSettings;
                if (VideoCoreSettingsStore.RequestedResolution == 0)
                    VideoCoreSettingsStore.SelectResolution(RenderProfileDefs.Enhanced(_current) ? 2 : 1);
                _filterUser = previous.Filter == TextureFilterMode.Linear ? 1 : 0;
                _scanUser = previous.Scanlines ? 1 : 0;
                _current = profile;
                Save();
                return;
            }
            _current = profile;
            PictureStore.Reset(profile);
            ApplyPresetValues();
            _scanStrengthPercent = _scanThickness = -1;
            VideoCoreSettingsStore.Reset();
            if (!preserveGeometry)
            {
                AspectModeStore.Set(AspectMode.Classic43);
                VideoGeometryStore.Cycle(VideoGeometryOption.Reset);
            }
            if (profile == RenderProfile.Pixel) AspectModeStore.Set(AspectMode.Integer43);
            VideoUpscaleStore.UseProfile();
            if (resetOutputLimit) VideoOutputFpsStore.Reset();
            Save();
        });
    }

    internal static void Set(RenderProfile profile)
    {
        _current = profile;
        Persist();
    }

    internal static void Save()
    {
        Persist();
        PersistAa();
        PersistTri("render-filter.txt", _filterUser);
        PersistTri("render-scan.txt", _scanUser);
        PersistValue("render-scan-strength.txt", _scanStrengthPercent);
        PersistValue("render-scan-thickness.txt", _scanThickness);
    }

    private static int ReadTri(string path)
    {
        try
        {
            if (!File.Exists(path))
                return -1;
            var t = File.ReadAllText(path).Trim().ToLowerInvariant();
            return t switch
            {
                "0" or "off" or "nearest" or "nitido" => 0,
                "1" or "on" or "linear" or "suave" => 1,
                _ => -1,
            };
        }
        catch
        {
            return -1;
        }
    }

    private static int ReadStrength(string path)
    {
        try
        {
            if (File.Exists(path) && int.TryParse(File.ReadAllText(path).Trim(), out var value)
                && value >= 10 && value <= 100)
                return value;
        }
        catch { }
        return -1;
    }

    private static int ReadAllowedInt(string path, params int[] allowed)
    {
        try
        {
            if (!File.Exists(path) || !int.TryParse(File.ReadAllText(path).Trim(), out var value))
                return -1;
            foreach (var option in allowed)
            {
                if (value == option)
                    return value;
            }
        }
        catch
        {
            // Keep the profile default for missing or malformed settings.
        }
        return -1;
    }

    private static void PersistValue(string file, int value)
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            SettingsFile.Write(Path.Combine(_dataDir, file), value < 0 ? "auto" : value.ToString());
        }
        catch (Exception ex)
        {
            HostDiag.Fail("render-extra-save", ex);
        }
    }

    private static void PersistTri(string file, int value)
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            var token = value switch
            {
                0 => "0",
                1 => "1",
                _ => "auto",
            };
            SettingsFile.Write(Path.Combine(_dataDir, file), token);
        }
        catch (Exception ex)
        {
            HostDiag.Fail("render-extra-save", ex);
        }
    }

    private static void Persist()
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            var path = Path.Combine(_dataDir, "render-profile.txt");
            var token = _current switch
            {
                RenderProfile.Performance => "performance",
                RenderProfile.Quality => "quality",
                RenderProfile.Retro => "retro",
                RenderProfile.Original => "original",
                RenderProfile.Pixel => "pixel",
                RenderProfile.Tv4K => "tv4k",
                RenderProfile.Custom => "custom",
                _ => "balanced",
            };
            SettingsFile.Write(path, token);
        }
        catch (Exception ex)
        {
            HostDiag.Fail("render-profile-save", ex);
        }
    }

    private static void PersistAa()
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            SettingsFile.Write(Path.Combine(_dataDir, "render-aa.txt"), EffectiveSupersample.ToString());
        }
        catch (Exception ex)
        {
            HostDiag.Fail("render-aa-save", ex);
        }
    }
}
