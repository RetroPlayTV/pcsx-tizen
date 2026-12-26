using System;
using System.Diagnostics;
using System.Globalization;

namespace PcsxTizenTv;

/// <summary>Rates count successful uploads. NUI presentation is estimated from uploads.</summary>
internal sealed class VideoPerformanceMetrics
{
    private long _windowStart = Stopwatch.GetTimestamp();
    private long _lastVersion = -1;
    private int _received, _uploads, _dropped;
    private double _convert, _filter, _upload;
    private string _lines = "";
    internal string Lines => _lines;

    internal void Reset()
    {
        _windowStart = Stopwatch.GetTimestamp();
        _lastVersion = -1;
        _received = _uploads = _dropped = 0;
        _convert = _filter = _upload = 0;
        _lines = "";
    }

    internal void Record(long version, double conversionMs, double filterMs, double uploadMs,
        double coreFps, int width, int height, int format)
    {
        if (version != _lastVersion)
        {
            var count = _lastVersion < 0 ? 1 : Math.Max(1, Math.Min(10000, version - _lastVersion));
            _received += (int)count;
            _dropped += (int)count - 1;
            _lastVersion = version;
        }
        _uploads++;
        _convert += conversionMs;
        _filter += filterMs;
        _upload += uploadMs;
        var now = Stopwatch.GetTimestamp();
        var seconds = (now - _windowStart) / (double)Stopwatch.Frequency;
        if (seconds < 1) return;
        var memory = GC.GetTotalMemory(false) / (1024 * 1024);
        long rss = 0;
        try { using var process = Process.GetCurrentProcess(); rss = process.WorkingSet64 / (1024 * 1024); }
        catch { }
        string F(double n) => n.ToString("0.0", CultureInfo.InvariantCulture);
        _lines = $"core:{F(coreFps)} recv:{F(_received / seconds)} up:{F(_uploads / seconds)}\n" +
            $"present est:{F(_uploads / seconds)} drop:{_dropped}\n" +
            $"ms c:{F(_convert / _uploads)} f:{F(_filter / _uploads)} u:{F(_upload / _uploads)}\n" +
            $"nui {width}x{height} fmt:{format} rss:{rss} gc:{memory}";
        _windowStart = now;
        _received = _uploads = _dropped = 0;
        _convert = _filter = _upload = 0;
    }
}
