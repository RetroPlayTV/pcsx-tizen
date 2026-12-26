using System;
using System.IO;

namespace PcsxTizenTv;

/// <summary>Preferencias da biblioteca (estilo OPL: capas, refresh automatico).</summary>
internal static class LibraryUiStore
{
    internal static bool ListView { get; private set; }
    internal static void ToggleView()
    {
        ListView = !ListView;
        Persist();
    }

    private static bool _coverArt = true;
    private static CoverArtLayout _coverLayout = CoverArtLayout.Front;
    private static bool _autoRefresh = true;
    private static bool _hudMetrics;
    private static string? _dataDir;

    internal static bool CoverArtEnabled => _coverArt;
    internal static CoverArtLayout CoverLayout => _coverLayout;
    internal static bool AutoRefreshEnabled => _autoRefresh;

    internal static string CoverLabel => UiStrings.OnOff(_coverArt);
    internal static string CoverLayoutLabel => _coverLayout switch
    {
        CoverArtLayout.JewelCase => UiStrings.CoverLayoutJewel,
        CoverArtLayout.Front => UiStrings.CoverLayoutFront,
        _ => UiStrings.CoverLayoutDisc,
    };
    internal static string AutoRefreshLabel => UiStrings.OnOff(_autoRefresh);
    internal static bool HudMetricsEnabled => _hudMetrics;
    internal static string HudLabel => UiStrings.OnOff(_hudMetrics);

    internal static void Load(string? dataDir)
    {
        _dataDir = dataDir;
        ListView = false;
        if (string.IsNullOrEmpty(dataDir))
            return;
        try
        {
            var path = Path.Combine(dataDir, "library-ui.txt");
            if (!File.Exists(path))
                return;
            foreach (var line in File.ReadLines(path))
            {
                var t = line.Trim();
                if (t.Length == 0 || t[0] == '#')
                    continue;
                var eq = t.IndexOf('=');
                if (eq <= 0)
                    continue;
                var key = t[..eq].Trim().ToLowerInvariant();
                var val = t[(eq + 1)..].Trim();
                switch (key)
                {
                    case "view":
                        ListView = val.Equals("list", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "coverart":
                    case "capas":
                        _coverArt = val is "1" or "on" or "true" or "sim";
                        break;
                    case "coverlayout":
                    case "capalayout":
                    case "exibicao":
                        _coverLayout = ParseLayout(val);
                        break;
                    case "autorefresh":
                    case "refresh":
                        _autoRefresh = val is not ("0" or "off" or "false" or "nao");
                        break;
                    case "hud":
                    case "metrics":
                    case "fps":
                        _hudMetrics = val is "1" or "on" or "true" or "sim";
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("library-ui-load", ex);
        }
    }

    private static CoverArtLayout ParseLayout(string val)
    {
        var v = val.ToLowerInvariant();
        if (v is "front" or "frente") return CoverArtLayout.Front;
        if (v is "jewel" or "jewelcase" or "caixa" or "frentecontra" or "capacontra" or "case")
            return CoverArtLayout.JewelCase;
        return CoverArtLayout.Disc;
    }

    internal static void CycleCoverArt()
    {
        _coverArt = !_coverArt;
        Persist();
    }

    internal static void CycleCoverLayout()
    {
        _coverLayout = _coverLayout switch { CoverArtLayout.Disc => CoverArtLayout.Front,
            CoverArtLayout.Front => CoverArtLayout.JewelCase, _ => CoverArtLayout.Disc };
        Persist();
    }

    internal static void CycleAutoRefresh()
    {
        _autoRefresh = !_autoRefresh;
        Persist();
    }

    internal static void CycleHudMetrics()
    {
        _hudMetrics = !_hudMetrics;
        Persist();
    }

    internal static void Save() => Persist();

    private static void Persist()
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            var layout = _coverLayout switch { CoverArtLayout.JewelCase => "jewel", CoverArtLayout.Front => "front", _ => "disc" };
            File.WriteAllText(Path.Combine(_dataDir, "library-ui.txt"),
                $"# capas|layout|refresh|hud on|off\ncoverart={(_coverArt ? "on" : "off")}\n"
                + $"view={(ListView ? "list" : "grid")}\n"
                + $"coverlayout={layout}\n"
                + $"autorefresh={(_autoRefresh ? "on" : "off")}\nhud={(_hudMetrics ? "on" : "off")}\n");
        }
        catch (Exception ex)
        {
            HostDiag.Fail("library-ui-save", ex);
        }
    }

    internal static string AboutText() => UiStrings.AboutBody();
}