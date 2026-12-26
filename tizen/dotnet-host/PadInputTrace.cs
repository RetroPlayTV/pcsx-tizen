using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PcsxTizenTv;

/// <summary>Optional diagnostic export, enabled by a config file in the diagnostic package.</summary>
internal static class PadInputTrace
{
    private const int Capacity = 4096;
    private static readonly ConcurrentQueue<string> Events = new();
    private static readonly long Started = Stopwatch.GetTimestamp();
    private static volatile bool _enabled;
    private static int _queued;
    private static int _dropped;
    private static int _started;

    internal static bool Enabled => _enabled;

    internal static void Start()
    {
        var bin = Path.GetDirectoryName(typeof(PadInputTrace).Assembly.Location);
        if (string.IsNullOrEmpty(bin))
            return;
        var config = Path.Combine(bin, "pad-trace-url.txt");
        if (!File.Exists(config))
            return;
        if (!Uri.TryCreate(File.ReadAllText(config).Trim(), UriKind.Absolute, out var endpoint)
            || (endpoint.Scheme != "http" && endpoint.Scheme != "https")
            || Interlocked.Exchange(ref _started, 1) != 0)
            return;

        _enabled = true;
        Write("start", "clock=monotonic_ms mask=libretro_hex");
        _ = Task.Run(() => SendAsync(endpoint));
    }

    internal static void Write(string source, string value, long timestamp = 0)
    {
        if (!_enabled)
            return;
        if (Interlocked.Increment(ref _queued) > Capacity)
        {
            Interlocked.Decrement(ref _queued);
            Interlocked.Increment(ref _dropped);
            return;
        }

        if (timestamp == 0)
            timestamp = Stopwatch.GetTimestamp();
        var ms = (timestamp - Started) * 1000.0 / Stopwatch.Frequency;
        Events.Enqueue($"{ms.ToString("F2", CultureInfo.InvariantCulture)} {source} {value}");
    }

    private static async Task SendAsync(Uri endpoint)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var batch = new StringBuilder();
        long sequence = 0;
        var session = Guid.NewGuid().ToString("N");
        while (true)
        {
            await Task.Delay(250).ConfigureAwait(false);
            if (batch.Length == 0)
            {
                var state = PadInputTelemetry.Read();
                batch.AppendLine(FormattableString.Invariant(
                    $"summary session={session} batch={++sequence} polls={state.PollCount} missed={state.FailedPollCount} avg={state.PollAverageMs:F2} max={state.PollMaxMs:F2} coreReads={state.CoreSnapshotCount} apiPress={state.ApiPresses} apiRelease={state.ApiReleases} corePress={state.CorePresses} coreRelease={state.CoreReleases} dropped={Interlocked.Exchange(ref _dropped, 0)}"));
                for (var i = 0; i < 256 && Events.TryDequeue(out var item); i++)
                {
                    Interlocked.Decrement(ref _queued);
                    batch.AppendLine(item);
                }
            }

            try
            {
                using var content = new StringContent(batch.ToString(), Encoding.UTF8, "text/plain");
                using var response = await client.PostAsync(endpoint, content).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                    batch.Clear();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // Retain this batch and retry. Capture continues into the bounded queue.
            }
        }
    }
}
