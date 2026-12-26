using System.IO;

namespace PcsxTizenTv;

internal static class FastForwardStore
{
    private static int _mult = 1;
    private static string? _dataDir;

    internal static int Multiplier => _mult is >= 2 and <= 3 ? _mult : 1;

    internal static string Label => Multiplier switch
    {
        3 => "3x",
        2 => "2x",
        _ => "off",
    };

    internal static void Load(string? dataDir)
    {
        _dataDir = dataDir;
        if (string.IsNullOrEmpty(dataDir))
            return;
        try
        {
            var path = Path.Combine(dataDir, "fast-forward.txt");
            if (File.Exists(path) &&
                int.TryParse(File.ReadAllText(path).Trim(), out var m) &&
                m is >= 1 and <= 3)
                _mult = m;
        }
        catch
        {
        }
    }

    internal static void ForceRealtime()
    {
        if (_mult <= 1)
            return;
        _mult = 1;
        Persist();
        HostDiag.Note("fast-forward off (velocidade normal)");
    }

    internal static void Cycle()
    {
        _mult = _mult switch
        {
            1 => 2,
            2 => 3,
            _ => 1,
        };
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
            File.WriteAllText(Path.Combine(_dataDir, "fast-forward.txt"), _mult.ToString());
        }
        catch
        {
        }
    }
}