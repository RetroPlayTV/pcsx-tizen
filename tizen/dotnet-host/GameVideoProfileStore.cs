using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PcsxTizenTv;

/// <summary>Per-disc video overrides. Missing values inherit the global settings.</summary>
internal static class GameVideoProfileStore
{
    private sealed class Profile
    {
        internal string Key = "";
        internal bool Enabled;
        internal readonly Dictionary<VideoOptionId, int> Values = new();
    }

    private static string? _directory;
    private static Profile? _editor;
    private static Profile? _active;
    internal static bool IsActive => _active is { Enabled: true };
    internal static bool EditorEnabled => _editor?.Enabled == true;

    internal static void Load(string dataDir)
    {
        _directory = Path.Combine(dataDir, "video-games");
        _editor = _active = null;
    }

    internal static string Identify(GameEntry game)
    {
        var serial = PsxDiscSerial.NormalizeSerialStem(game.Serial);
        if (serial == null && !RomNetMaterializer.IsNetworkPath(game.Path))
            serial = PsxDiscSerial.TryGetCoverSerial(game);
        if (serial != null) return "serial-" + serial;

        try
        {
            if (!RomNetMaterializer.IsNetworkPath(game.Path))
            {
                var path = game.Path;
                if (path.EndsWith(".cue", StringComparison.OrdinalIgnoreCase))
                {
                    var bin = RomCueSheet.FirstDataBinFile(File.ReadAllText(path));
                    if (!string.IsNullOrEmpty(bin))
                        path = Path.Combine(Path.GetDirectoryName(path) ?? "", bin);
                }
                using var file = File.OpenRead(path);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var length = Encoding.UTF8.GetBytes(file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
                hash.AppendData(length);
                var block = new byte[1024 * 1024];
                var n = file.Read(block, 0, block.Length);
                hash.AppendData(block, 0, n);
                if (file.Length > block.Length)
                {
                    file.Position = Math.Max(block.Length, file.Length - block.Length);
                    n = file.Read(block, 0, block.Length);
                    hash.AppendData(block, 0, n);
                }
                return "disc-" + Hex(hash.GetHashAndReset());
            }
        }
        catch (Exception ex) { HostDiag.Fail("video-game-id", ex); }

        // Catalogs without a disc serial retain a stable URL identity.
        using var sha = SHA256.Create();
        return "url-" + Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(game.Path)));
    }

    private static string Hex(byte[] bytes) =>
        BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();

    private static Profile Read(string key)
    {
        var profile = new Profile { Key = key };
        if (_directory == null) return profile;
        try
        {
            var path = Path.Combine(_directory, key + ".txt");
            if (!File.Exists(path)) return profile;
            foreach (var line in File.ReadLines(path))
            {
                var parts = line.Split('=');
                if (parts.Length != 2) continue;
                if (parts[0] == "enabled") { profile.Enabled = parts[1] == "1"; continue; }
                if (Enum.TryParse<VideoOptionId>(parts[0], out var id) && Supported(id)
                    && int.TryParse(parts[1], out var value) && Valid(id, value))
                    profile.Values[id] = value;
            }
        }
        catch (Exception ex) { HostDiag.Fail("video-game-load", ex); }
        return profile;
    }

    private static void Save(Profile profile)
    {
        if (_directory == null) return;
        try
        {
            var lines = new List<string> { "enabled=" + (profile.Enabled ? "1" : "0") };
            foreach (var pair in profile.Values) lines.Add(pair.Key + "=" + pair.Value);
            SettingsFile.Write(Path.Combine(_directory, profile.Key + ".txt"), string.Join("\n", lines));
        }
        catch (Exception ex) { HostDiag.Fail("video-game-save", ex); }
    }

    internal static void OpenEditor(GameEntry game) => _editor = Read(Identify(game));
    internal static void Activate(GameEntry game) => _active = Read(Identify(game));
    internal static void Deactivate() => _active = null;
    internal static void ToggleEditor()
    {
        if (_editor == null) return;
        _editor.Enabled = !_editor.Enabled;
        Save(_editor);
    }

    internal static void ResetEditor()
    {
        if (_editor == null) return;
        _editor.Enabled = false;
        _editor.Values.Clear();
        Save(_editor);
    }

    internal static bool Supported(VideoOptionId id) => id is VideoOptionId.Aspect or VideoOptionId.Zoom
        or VideoOptionId.Left or VideoOptionId.Right or VideoOptionId.Top or VideoOptionId.Bottom
        or VideoOptionId.X or VideoOptionId.Y or VideoOptionId.Sampling or VideoOptionId.Resolution
        or VideoOptionId.TextureFixup or VideoOptionId.PadOne or VideoOptionId.PadTwo
        or VideoOptionId.FrameSkip;

    internal static readonly VideoOptionId[] EditorOptions =
    {
        VideoOptionId.PadOne, VideoOptionId.PadTwo,
        VideoOptionId.Aspect, VideoOptionId.Zoom, VideoOptionId.Left, VideoOptionId.Right,
        VideoOptionId.Top, VideoOptionId.Bottom, VideoOptionId.X, VideoOptionId.Y,
        VideoOptionId.Sampling, VideoOptionId.Resolution, VideoOptionId.TextureFixup,
        VideoOptionId.FrameSkip,
    };

    private static int[] Values(VideoOptionId id) => id switch
    {
        VideoOptionId.PadOne or VideoOptionId.PadTwo => new[] { 0, 1, 2 },
        VideoOptionId.Aspect => new[] { 0, 2, 1, 3 },
        VideoOptionId.Sampling => new[] { 1, 3, 4 },
        VideoOptionId.Resolution or VideoOptionId.TextureFixup or VideoOptionId.FrameSkip => new[] { 0, 1 },
        VideoOptionId.Zoom => Range(80, 200),
        VideoOptionId.X or VideoOptionId.Y => Range(-20, 20),
        _ => Range(0, 20),
    };

    private static int[] Range(int min, int max)
    {
        var values = new int[(max - min) / 5 + 1];
        for (var i = 0; i < values.Length; i++) values[i] = min + i * 5;
        return values;
    }

    private static bool Valid(VideoOptionId id, int value) =>
        (id == VideoOptionId.Sampling && value == 2) || Array.IndexOf(Values(id), value) >= 0;

    private static void Cycle(Profile profile, VideoOptionId id)
    {
        if (!Supported(id)) return;
        var values = Values(id);
        var index = profile.Values.TryGetValue(id, out var current) ? Array.IndexOf(values, current) : -1;
        if (index + 1 >= values.Length) profile.Values.Remove(id);
        else profile.Values[id] = values[index + 1];
        profile.Enabled = true;
        Save(profile);
    }

    internal static bool EditorUsesEnhancedResolution =>
        _editor != null && _editor.Values.TryGetValue(VideoOptionId.Resolution, out var mode)
            ? mode == 1 : VideoCoreSettingsStore.EnhancedEnabled(RenderProfileStore.Current);

    internal static int EditorChoice(VideoOptionId id) =>
        _editor != null && _editor.Values.TryGetValue(id, out var value) ? value : -1;

    internal static void SelectEditor(VideoOptionId id, int value)
    {
        if (_editor == null || !Supported(id)) return;
        if (value == -1) _editor.Values.Remove(id);
        else if (Valid(id, value)) _editor.Values[id] = value;
        else return;
        _editor.Enabled = true;
        Save(_editor);
    }

    internal static void CycleEditor(VideoOptionId id) { if (_editor != null) Cycle(_editor, id); }
    internal static bool CycleActive(VideoOptionId id)
    {
        if (!IsActive) return false;
        if (id == VideoOptionId.ResetGeometry)
        {
            foreach (var option in new[] { VideoOptionId.Zoom, VideoOptionId.Left, VideoOptionId.Right,
                VideoOptionId.Top, VideoOptionId.Bottom, VideoOptionId.X, VideoOptionId.Y })
                _active!.Values[option] = option == VideoOptionId.Zoom ? 100 : 0;
            Save(_active!);
            return true;
        }
        if (!Supported(id)) return false;
        Cycle(_active!, id);
        return true;
    }

    private static string Format(VideoOptionId id, int value) => id switch
    {
        VideoOptionId.PadOne or VideoOptionId.PadTwo => ControllerModes.Label(value),
        VideoOptionId.Aspect => value switch { 0 => "4:3", 1 => "16:9 esticado", 2 => "4:3 inteiro", _ => "16:9 zoom" },
        VideoOptionId.Sampling => value switch { 1 => "Nearest", 3 => "Bilinear", 4 => "Bilinear nítido", _ => "BoxThenLinear" },
        VideoOptionId.Resolution => value == 1 ? "2×" : "1×",
        VideoOptionId.TextureFixup => value == 1 ? "Ligado" : "Desligado",
        VideoOptionId.FrameSkip => VideoCoreSettingsStore.FrameSkipChoiceLabel(value),
        _ => value + "%",
    };

    internal static string EditorValue(VideoOptionId id) =>
        _editor != null && _editor.Values.TryGetValue(id, out var value) ? Format(id, value) : "Global";

    internal static string DisplayValue(VideoOptionId id, string fallback) =>
        IsActive && _active!.Values.TryGetValue(id, out var value) ? Format(id, value) : fallback;

    internal static int Effective(VideoOptionId id, int fallback) =>
        IsActive && _active!.Values.TryGetValue(id, out var n) ? n : fallback;

    internal static void ApplyTo(VideoPresentSettings settings)
    {
        if (IsActive) ApplyValues(settings, _active!);
    }

    internal static void ApplyEditor(VideoPresentSettings settings)
    {
        if (EditorEnabled) ApplyValues(settings, _editor!);
    }

    private static void ApplyValues(VideoPresentSettings settings, Profile profile)
    {
        var v = profile.Values;
        if (v.TryGetValue(VideoOptionId.Aspect, out var aspect))
        {
            settings.Aspect = (AspectMode)aspect;
            settings.Letterbox43 = settings.Aspect is AspectMode.Classic43 or AspectMode.Integer43;
            settings.IntegerScale = settings.Aspect == AspectMode.Integer43;
        }
        if (v.TryGetValue(VideoOptionId.Sampling, out var sampling)) settings.Sampling = (TvUpscaleSampling)sampling;
        var g = settings.Geometry;
        int Get(VideoOptionId id, int fallback) => v.TryGetValue(id, out var value) ? value : fallback;
        settings.Geometry = new VideoGeometrySettings(Get(VideoOptionId.Zoom, g.Zoom), Get(VideoOptionId.Left, g.Left),
            Get(VideoOptionId.Right, g.Right), Get(VideoOptionId.Top, g.Top), Get(VideoOptionId.Bottom, g.Bottom),
            Get(VideoOptionId.X, g.X), Get(VideoOptionId.Y, g.Y));
    }

    internal static void ApplyCore(Dictionary<string, string> options)
    {
        if (!IsActive) return;
        if (_active!.Values.TryGetValue(VideoOptionId.Resolution, out var resolution))
            options["pcsx_rearmed_neon_enhancement_enable"] = resolution == 1 ? "enabled" : "disabled";
        if (_active.Values.TryGetValue(VideoOptionId.TextureFixup, out var fixup))
            options["pcsx_rearmed_neon_enhancement_tex_adj_v2"] = fixup == 1 ? "enabled" : "disabled";
    }
}
