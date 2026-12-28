using System;
using System.IO;

namespace PcsxTizenTv;

/// <summary>Carregar jogos pela LAN (estilo OPL), sem biblioteca grande na TV.</summary>
internal enum RomSourceMode
{
    Local,
    Network,
    Mixed,
}

internal static class RomNetworkSettings
{
    private static RomSourceMode _mode = RomSourceMode.Local;
    private static string _baseUrl = "";
    private static string _mountPath = "";
    private static string? _dataDir;

    internal static RomSourceMode Mode => _mode;
    internal static string BaseUrl => _baseUrl.Trim();
    internal static string MountPath => _mountPath.Trim();
    internal static bool NetworkEnabled => _mode is RomSourceMode.Network or RomSourceMode.Mixed;

    internal static string ModeLabel => _mode switch
    {
        RomSourceMode.Network => UiLocale.Pick("Só rede", "Network only", "Solo red"),
        RomSourceMode.Mixed => UiLocale.Pick("Local + rede", "Local + network", "Local + red"),
        _ => "local",
    };

    internal static void Load(string? dataDir)
    {
        _dataDir = dataDir;
        if (string.IsNullOrEmpty(dataDir))
            return;
        try
        {
            var path = Path.Combine(dataDir, "network-rom.txt");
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
                    case "mode":
                        _mode = val.ToLowerInvariant() switch
                        {
                            "network" or "rede" or "net" => RomSourceMode.Network,
                            "mixed" or "misto" or "both" => RomSourceMode.Mixed,
                            _ => RomSourceMode.Local,
                        };
                        break;
                    case "url" or "base":
                        _baseUrl = val;
                        break;
                    case "mount" or "folder" or "smb":
                        _mountPath = val;
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("network-rom-load", ex);
        }
    }

    internal static void CycleMode()
    {
        _mode = _mode switch
        {
            RomSourceMode.Local => RomSourceMode.Mixed,
            RomSourceMode.Mixed => RomSourceMode.Network,
            _ => RomSourceMode.Local,
        };
        Persist();
    }

    /// <summary>Um arranque antigo gravava mode=local e url vazia por cima do modelo. Sem URL a TV nem pede o index.</summary>
    internal static void RepairMissingEndpoint()
    {
        if (!string.IsNullOrWhiteSpace(_baseUrl))
            return;
        _baseUrl = "http://192.168.3.99:9090/";
        if (_mode == RomSourceMode.Local)
            _mode = RomSourceMode.Network;
        Persist();
        HostDiag.Note("rede reparada " + _baseUrl + " " + ModeLabel);
    }

    internal static void ReadEndpoint(out int a, out int b, out int c, out int d, out int port)
    {
        a = 192;
        b = 168;
        c = 3;
        d = 99;
        port = 9090;
        var url = _baseUrl.Trim();
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            url = url[7..];
        else if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            url = url[8..];
        var slash = url.IndexOf('/');
        if (slash >= 0)
            url = url[..slash];
        var colon = url.LastIndexOf(':');
        var host = url;
        if (colon > 0 && int.TryParse(url[(colon + 1)..], out var parsed) && parsed is > 0 and <= 65535)
        {
            port = parsed;
            host = url[..colon];
        }

        var parts = host.Split('.');
        if (parts.Length == 4 &&
            int.TryParse(parts[0], out var ia) &&
            int.TryParse(parts[1], out var ib) &&
            int.TryParse(parts[2], out var ic) &&
            int.TryParse(parts[3], out var id))
        {
            a = ClampByte(ia);
            b = ClampByte(ib);
            c = ClampByte(ic);
            d = ClampByte(id);
        }
    }

    internal static void SetEndpoint(int a, int b, int c, int d, int port)
    {
        if (port < 1)
            port = 1;
        if (port > 65535)
            port = 65535;
        _baseUrl = $"http://{ClampByte(a)}.{ClampByte(b)}.{ClampByte(c)}.{ClampByte(d)}:{port}/";
        Persist();
        HostDiag.Note("rede " + _baseUrl);
    }

    private static int ClampByte(int v) => v < 0 ? 0 : v > 255 ? 255 : v;

    internal static void Save() => Persist();

    /// <summary>
    /// Caminho do cache ROM/capas. Fixo em Data/net-cache (não chama ResolveCacheRoot nem libstorage).
    /// Destino USB na aba ARMAZ. fica para quando houver re-ligação segura ao <c>_cachedRoot</c> aquecido no arranque.
    /// </summary>
    internal static string CacheRoot
    {
        get
        {
            var root = string.IsNullOrEmpty(_dataDir)
                ? Path.Combine(Path.GetTempPath(), "pcsx-net")
                : Path.Combine(_dataDir, "net-cache");
            try { Directory.CreateDirectory(root); } catch { /* best-effort */ }
            RomSmartCache.Configure(root);
            return root;
        }
    }

    private static void Persist()
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            var path = Path.Combine(_dataDir, "network-rom.txt");
            File.WriteAllText(path,
                $"# mode: local | mixed | network\nmode={ModeToken()}\nurl={_baseUrl}\nmount={_mountPath}\n");
        }
        catch (Exception ex)
        {
            HostDiag.Fail("network-rom-save", ex);
        }
    }

    private static string ModeToken() => _mode switch
    {
        RomSourceMode.Network => "network",
        RomSourceMode.Mixed => "mixed",
        _ => "local",
    };
}
