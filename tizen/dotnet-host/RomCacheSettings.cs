using System;
using System.IO;

namespace PcsxTizenTv;

internal enum RomCacheLimitMode
{
    Auto,
    Mb512,
    Mb1024,
    Mb2048,
    Mb4096,
    Unlimited,
}

internal enum RomCacheDestination
{
    Auto,
    Internal,
    Usb,
}

/// <summary>PCSX TV Smart Cache — preferências em Data/rom-cache.txt</summary>
internal static class RomCacheSettings
{
    private static RomCacheLimitMode _limit = RomCacheLimitMode.Auto;
    private static RomCacheDestination _destination = RomCacheDestination.Auto;
    private static bool _lru = true;
    private static bool _resume = true;
    private static string? _dataDir;
    private static string? _cachedRoot;
    private static string? _cachedForDataDir;
    private static RomCacheDestination _cachedDest = RomCacheDestination.Auto;

    internal static RomCacheLimitMode Limit => _limit;
    internal static RomCacheDestination Destination => _destination;
    internal static bool LruEnabled => _lru;
    internal static bool ResumeEnabled => _resume;

    internal static string LimitLabel => _limit switch
    {
        RomCacheLimitMode.Mb512 => "512 MB",
        RomCacheLimitMode.Mb1024 => "1 GB",
        RomCacheLimitMode.Mb2048 => "2 GB",
        RomCacheLimitMode.Mb4096 => "4 GB",
        RomCacheLimitMode.Unlimited => UiLocale.Pick("Sem limite", "No limit", "Sin límite"),
        _ => UiLocale.Pick("Automático", "Automatic", "Automático"),
    };

    internal static string DestinationLabel => _destination switch
    {
        RomCacheDestination.Internal => UiLocale.Pick("Interno", "Internal", "Interno"),
        RomCacheDestination.Usb => "USB",
        _ => UiLocale.Pick("Automático", "Automatic", "Automático"),
    };

    internal static void Load(string? dataDir)
    {
        _dataDir = dataDir;
        if (string.IsNullOrEmpty(dataDir))
            return;
        try
        {
            var path = Path.Combine(dataDir, "rom-cache.txt");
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
                var val = t[(eq + 1)..].Trim().ToLowerInvariant();
                switch (key)
                {
                    case "limit":
                        _limit = val switch
                        {
                            "512" or "512mb" => RomCacheLimitMode.Mb512,
                            "1024" or "1g" or "1gb" => RomCacheLimitMode.Mb1024,
                            "2048" or "2g" or "2gb" => RomCacheLimitMode.Mb2048,
                            "4096" or "4g" or "4gb" => RomCacheLimitMode.Mb4096,
                            "none" or "unlimited" or "0" => RomCacheLimitMode.Unlimited,
                            _ => RomCacheLimitMode.Auto,
                        };
                        break;
                    case "destination" or "dest":
                        _destination = val switch
                        {
                            "internal" or "interno" => RomCacheDestination.Internal,
                            "usb" => RomCacheDestination.Usb,
                            _ => RomCacheDestination.Auto,
                        };
                        break;
                    case "lru":
                        _lru = val is not ("0" or "off" or "false" or "nao");
                        break;
                    case "resume":
                        _resume = val is not ("0" or "off" or "false" or "nao");
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("rom-cache-settings", ex);
        }

        InvalidateCacheRoot();
    }

    /// <summary>Resolve uma vez na thread NUI (OnCreate). Evita storage nativo em threads de scan/capas.</summary>
    internal static void WarmCacheRoot(string? dataDir = null)
    {
        try
        {
            dataDir ??= _dataDir;
            _cachedRoot = ComputeCacheRoot(dataDir);
            _cachedForDataDir = dataDir;
            _cachedDest = _destination;
            if (!string.IsNullOrEmpty(_cachedRoot))
                RomSmartCache.Configure(_cachedRoot);
        }
        catch (Exception ex)
        {
            HostDiag.Fail("rom-cache-warm", ex);
            var data = dataDir ?? _dataDir ?? Path.GetTempPath();
            _cachedRoot = EnsureDir(Path.Combine(data, "net-cache"));
            _cachedForDataDir = dataDir ?? _dataDir;
            _cachedDest = _destination;
        }
    }

    internal static void InvalidateCacheRoot() => _cachedRoot = null;

    internal static void CycleLimit()
    {
        _limit = _limit switch
        {
            RomCacheLimitMode.Auto => RomCacheLimitMode.Mb512,
            RomCacheLimitMode.Mb512 => RomCacheLimitMode.Mb1024,
            RomCacheLimitMode.Mb1024 => RomCacheLimitMode.Mb2048,
            RomCacheLimitMode.Mb2048 => RomCacheLimitMode.Mb4096,
            RomCacheLimitMode.Mb4096 => RomCacheLimitMode.Unlimited,
            _ => RomCacheLimitMode.Auto,
        };
        Persist();
    }

    internal static void CycleDestination()
    {
        _destination = _destination switch
        {
            RomCacheDestination.Auto => RomCacheDestination.Internal,
            RomCacheDestination.Internal => RomCacheDestination.Usb,
            _ => RomCacheDestination.Auto,
        };
        Persist();
        InvalidateCacheRoot();
        WarmCacheRoot();
    }

    internal static void ToggleLru()
    {
        _lru = !_lru;
        Persist();
    }

    internal static void ToggleResume()
    {
        _resume = !_resume;
        Persist();
    }

    internal static void Save() => Persist();

    internal static string ResolveCacheRoot(string? dataDir)
    {
        dataDir ??= _dataDir;
        if (!string.IsNullOrEmpty(_cachedRoot)
            && _cachedForDataDir == dataDir
            && _cachedDest == _destination)
            return _cachedRoot;

        // Threads de biblioteca/capas: não chamar libstorage / MountRoots (crash QN90B).
        if (System.Threading.Thread.CurrentThread.IsBackground)
        {
            if (!string.IsNullOrEmpty(dataDir))
                return EnsureDir(Path.Combine(dataDir, "net-cache"));
            return Path.Combine(Path.GetTempPath(), "pcsx-net");
        }

        WarmCacheRoot(dataDir);
        return _cachedRoot ?? ComputeCacheRoot(dataDir);
    }

    private static string ComputeCacheRoot(string? dataDir)
    {
        if (string.IsNullOrEmpty(dataDir))
            return Path.Combine(Path.GetTempPath(), "pcsx-net");

        var internalRoot = Path.Combine(dataDir, "net-cache");
        var dest = _destination;
        if (dest == RomCacheDestination.Internal)
            return EnsureDir(internalRoot);

        if (dest == RomCacheDestination.Auto)
            return EnsureDir(internalRoot);

        if (dest == RomCacheDestination.Usb)
        {
            var usbRoot = TryUsbCacheRoot();
            if (usbRoot != null)
                return EnsureDir(usbRoot);
        }

        return EnsureDir(internalRoot);
    }

    private static string? TryUsbCacheRoot()
    {
        try
        {
            foreach (var root in ExternalStorageRoots.MountRoots())
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                        continue;
                    return Path.Combine(root.TrimEnd('/'), "pcsx-net-cache");
                }
                catch
                {
                    /* next */
                }
            }
        }
        catch (Exception ex)
        {
            HostDiag.FailOnce("rom-cache-usb", ex);
        }

        return null;
    }

    private static string EnsureDir(string root)
    {
        try { Directory.CreateDirectory(root); } catch { /* best-effort */ }
        return root;
    }

    private static void Persist()
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        try
        {
            Directory.CreateDirectory(_dataDir);
            var limit = _limit switch
            {
                RomCacheLimitMode.Mb512 => "512",
                RomCacheLimitMode.Mb1024 => "1024",
                RomCacheLimitMode.Mb2048 => "2048",
                RomCacheLimitMode.Mb4096 => "4096",
                RomCacheLimitMode.Unlimited => "none",
                _ => "auto",
            };
            var dest = _destination switch
            {
                RomCacheDestination.Internal => "internal",
                RomCacheDestination.Usb => "usb",
                _ => "auto",
            };
            File.WriteAllText(Path.Combine(_dataDir, "rom-cache.txt"),
                "# PCSX TV Smart Cache\n"
                + $"limit={limit}\n"
                + $"destination={dest}\n"
                + $"lru={(_lru ? "on" : "off")}\n"
                + $"resume={(_resume ? "on" : "off")}\n");
        }
        catch (Exception ex)
        {
            HostDiag.Fail("rom-cache-save", ex);
        }
    }
}