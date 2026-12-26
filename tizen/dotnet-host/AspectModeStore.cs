using System;
using System.IO;

namespace PcsxTizenTv;

internal enum AspectMode
{
  Classic43,
  Stretch,
  Integer43,
  Zoom,
}

internal static class AspectModeStore
{
    private static AspectMode _mode = AspectMode.Classic43;
    private static string? _dataDir;

    internal static AspectMode Current => _mode;
    internal static string Label => _mode switch
    {
        AspectMode.Stretch => UiLocale.Pick("16:9 / Esticar", "16:9 / Stretch", "16:9 / Estirar"),
        AspectMode.Integer43 => UiLocale.Pick("4:3 inteiro", "4:3 integer", "4:3 entero"),
        AspectMode.Zoom => UiLocale.Pick("16:9 / Zoom proporcional", "16:9 / Proportional zoom", "16:9 / Zoom proporcional"),
        _ => "4:3",
    };

    internal static void Load(string? dataDir)
    {
        _dataDir = dataDir;
        if (string.IsNullOrEmpty(dataDir))
            return;
        try
        {
            var path = Path.Combine(dataDir, "aspect-mode.txt");
            if (!File.Exists(path))
                return;
            var t = File.ReadAllText(path).Trim().ToLowerInvariant();
            _mode = t switch
            {
                "stretch" or "esticar" => AspectMode.Stretch,
                "integer" or "inteiro" => AspectMode.Integer43,
                "zoom" => AspectMode.Zoom,
                _ => AspectMode.Classic43,
            };
        }
        catch
        {
        }
    }

    internal static void Cycle()
    {
        _mode = _mode switch
        {
            AspectMode.Classic43 => AspectMode.Integer43,
            AspectMode.Integer43 => AspectMode.Stretch,
            AspectMode.Stretch => AspectMode.Zoom,
            _ => AspectMode.Classic43,
        };
        Persist();
    }

    internal static void Set(AspectMode mode) { _mode = mode; Persist(); }
    internal static void Save() => Persist();

    internal static void ApplyTo(VideoPresentSettings s)
    {
        s.Aspect = _mode;
        switch (_mode)
        {
            case AspectMode.Zoom:
            case AspectMode.Stretch:
                s.Letterbox43 = false;
                s.IntegerScale = false;
                break;
            case AspectMode.Integer43:
                s.Letterbox43 = true;
                s.IntegerScale = true;
                break;
            default:
                s.Letterbox43 = true;
                s.IntegerScale = false;
                break;
        }
    }

    private static void Persist()
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            var token = _mode switch
            {
                AspectMode.Stretch => "stretch",
                AspectMode.Integer43 => "integer",
                AspectMode.Zoom => "zoom",
                _ => "classic",
            };
            SettingsFile.Write(Path.Combine(_dataDir, "aspect-mode.txt"), token);
        }
        catch
        {
        }
    }
}
