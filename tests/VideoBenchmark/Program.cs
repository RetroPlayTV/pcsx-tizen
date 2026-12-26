using System.Diagnostics;
using PcsxTizenTv;

foreach (var (width, height) in new[] { (320, 240), (640, 480) })
foreach (var format in new[] { 2, 1 })
{
    var stride = width * (format == 1 ? 4 : 2);
    var source = new byte[stride * height];
    new Random(42).NextBytes(source);
    var rgba = new byte[width * height * 4];
    for (var i = 0; i < 10; i++) VideoFrameBuffer.ConvertToRgba(source, width, height, stride, format, rgba);
    const int iterations = 120;
    var start = Stopwatch.GetTimestamp();
    var detail = new byte[rgba.Length];
    VideoDetailFilter.Apply(rgba, detail, width, height);
    start = Stopwatch.GetTimestamp();
    var allocated = GC.GetAllocatedBytesForCurrentThread();
    for (var i = 0; i < iterations; i++)
        VideoFrameBuffer.ConvertToRgba(source, width, height, stride, format, rgba);
    var converted = Stopwatch.GetTimestamp();
    for (var i = 0; i < iterations; i++)
        NuiScanlineFilter.ApplyInPlace(rgba, width, height, .35f);
    var filtered = Stopwatch.GetTimestamp();
    for (var i = 0; i < iterations; i++) VideoDetailFilter.Apply(rgba, detail, width, height);
    var sharp = Stopwatch.GetTimestamp();
    var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
    double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency / iterations;
    Console.WriteLine($"{width}x{height} {(format == 2 ? "RGB565" : "XRGB8888")} " +
        $"convert={Ms(converted-start):F3}ms scanlines={Ms(filtered-converted):F3}ms " +
        $"detail={Ms(sharp-filtered):F3}ms allocated={bytes}B checksum={rgba[0]}");
}
