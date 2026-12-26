using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace PcsxTizenTv;

/// <summary>Best-effort host stats (/proc, GC, process RSS).</summary>
internal static class TvHardwareMetrics
{
    private static long _nextSampleMs;
    private static int _memAvailMb;
    private static int _memTotalMb;
    private static int _rssMb;
    private static int _managedMb;
    private static double _load1;
    private static int _coreFrames;

    internal static void NoteCoreFrames(int frameCount) => _coreFrames = frameCount;

    internal static void Sample()
    {
        var now = Environment.TickCount64;
        if (now < _nextSampleMs)
            return;
        _nextSampleMs = now + 1000;

        _managedMb = (int)(GC.GetTotalMemory(false) / (1024 * 1024));
        ReadMemInfo();
        ReadRss();
        ReadLoadAvg();

        try
        {
            using var proc = Process.GetCurrentProcess();
            var ws = proc.WorkingSet64 / (1024 * 1024);
            if (ws > 0)
                _rssMb = (int)ws;
        }
        catch
        {
            // optional on some hosts
        }
    }

  /// <param name="uiFps">Taxa de upload do vídeo na UI (não é FPS do emulador).</param>
    internal static string CompactLine(int uiFps = 0)
    {
        Sample();
        var ui = uiFps > 0 ? $" ui{uiFps}" : "";
        var key = PadState.LastKey.Replace(' ', '_');
        if (key.Length > 18)
            key = key[..18];
        var input = $"{TvGamePad.Status} js{EvdevPad.Devices} {PadState.InputCompactLine} key:{key}";
        return $"{input} mem{_memAvailMb}/{_memTotalMb} rss{_rssMb} gc{_managedMb} ld{_load1:0.0}{ui}";
    }

    private static void ReadMemInfo()
    {
        try
        {
            if (!File.Exists("/proc/meminfo"))
                return;
            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                if (line.StartsWith("MemTotal:", StringComparison.Ordinal))
                    _memTotalMb = ParseKbLine(line) / 1024;
                else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                    _memAvailMb = ParseKbLine(line) / 1024;
                if (_memTotalMb > 0 && _memAvailMb > 0)
                    break;
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("meminfo", ex);
        }
    }

    private static void ReadRss()
    {
        try
        {
            if (!File.Exists("/proc/self/status"))
                return;
            foreach (var line in File.ReadLines("/proc/self/status"))
            {
                if (!line.StartsWith("VmRSS:", StringComparison.Ordinal))
                    continue;
                _rssMb = ParseKbLine(line) / 1024;
                break;
            }
        }
        catch
        {
        }
    }

    private static void ReadLoadAvg()
    {
        try
        {
            if (!File.Exists("/proc/loadavg"))
                return;
            var parts = File.ReadAllText("/proc/loadavg").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var load))
                _load1 = load;
        }
        catch
        {
        }
    }

    private static int ParseKbLine(string line)
    {
        var span = line.AsSpan();
        var i = span.IndexOf(':');
        if (i < 0)
            return 0;
        span = span[(i + 1)..].Trim();
        var end = span.IndexOf(' ');
        if (end < 0)
            end = span.Length;
        return int.TryParse(span[..end], NumberStyles.Integer, CultureInfo.InvariantCulture, out var kb) ? kb : 0;
    }
}
