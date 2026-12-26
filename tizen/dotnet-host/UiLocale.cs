using System;
using System.IO;

namespace PcsxTizenTv;

internal enum AppLanguage
{
    Pt,
    En,
    Es,
}

/// <summary>Idioma da interface (persistido em Data/locale.txt).</summary>
internal static class UiLocale
{
    private static AppLanguage _current = AppLanguage.En;
    private static string? _dataDir;

    internal static AppLanguage Current => _current;

    internal static event Action? Changed;

    internal static void Load(string? dataDir)
    {
        _dataDir = dataDir;
        _current = AppLanguage.En;
        if (string.IsNullOrEmpty(dataDir))
            return;
        try
        {
            var path = Path.Combine(dataDir, "locale.txt");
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
                if (!t[..eq].Trim().Equals("lang", StringComparison.OrdinalIgnoreCase))
                    continue;
                ApplyCode(t[(eq + 1)..].Trim());
                return;
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("locale-load", ex);
        }
    }

    internal static void Save()
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            File.WriteAllText(Path.Combine(_dataDir, "locale.txt"),
                "# pt | en | es\nlang=" + Code + "\n");
        }
        catch (Exception ex)
        {
            HostDiag.Fail("locale-save", ex);
        }
    }

    internal static void Cycle()
    {
        _current = _current switch
        {
            AppLanguage.Pt => AppLanguage.En,
            AppLanguage.En => AppLanguage.Es,
            _ => AppLanguage.Pt,
        };
        Save();
        Changed?.Invoke();
    }

    internal static void Set(AppLanguage lang)
    {
        bool changed = _current != lang;
        _current = lang;
        Save();
        if (changed) Changed?.Invoke();
    }

    internal static string Code => _current switch
    {
        AppLanguage.En => "en",
        AppLanguage.Es => "es",
        _ => "pt",
    };

    internal static string DisplayName => NameOf(_current);

    internal static string NameOf(AppLanguage language) => language switch
    {
        AppLanguage.En => "English",
        AppLanguage.Es => "Español",
        _ => "Português",
    };

    internal static string Pick(string pt, string en, string es) =>
        _current switch
        {
            AppLanguage.En => en,
            AppLanguage.Es => es,
            _ => pt,
        };

    private static void ApplyCode(string raw)
    {
        var c = raw.Trim().ToLowerInvariant();
        _current = c switch
        {
            "pt" or "pt-br" or "pt-pt" or "portuguese" or "portugues" or "português" => AppLanguage.Pt,
            "es" or "esp" or "spanish" or "espanol" or "español" => AppLanguage.Es,
            _ => AppLanguage.En,
        };
    }
}