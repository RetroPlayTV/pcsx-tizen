using PcsxTizenTv;
using Xunit;

namespace PcsxTizenTv.Tests;

public sealed class VideoProcessingTests
{
    [Fact]
    public void Scanlines_dim_alternating_rows_and_preserve_alpha()
    {
        var rgba = new byte[]
        {
            200, 160, 120, 77,
            200, 160, 120, 77,
            200, 160, 120, 77,
            200, 160, 120, 77,
        };

        NuiScanlineFilter.ApplyInPlace(rgba, width: 2, height: 2, strength: 0.35f);

        Assert.Equal(new byte[]
        {
            200, 160, 120, 77,
            200, 160, 120, 77,
            130, 104, 78, 77,
            130, 104, 78, 77,
        }, rgba);
    }

    [Fact]
    public void Disabled_scanlines_leave_frame_unchanged()
    {
        var rgba = new byte[] { 200, 160, 120, 77, 90, 80, 70, 60 };
        var original = (byte[])rgba.Clone();

        NuiScanlineFilter.ApplyInPlace(rgba, width: 1, height: 2, strength: 0f);

        Assert.Equal(original, rgba);
    }

    [Fact]
    public void Scanline_thickness_darkens_blocks_and_preserves_alpha()
    {
        var rgba = new byte[6 * 4];
        for (var y = 0; y < 6; y++)
        {
            rgba[y * 4] = 100;
            rgba[y * 4 + 1] = 80;
            rgba[y * 4 + 2] = 60;
            rgba[y * 4 + 3] = 42;
        }

        NuiScanlineFilter.ApplyInPlace(rgba, width: 1, height: 6, strength: 0.5f, thickness: 2);

        Assert.Equal(new byte[]
        {
            100, 80, 60, 42,
            100, 80, 60, 42,
            50, 40, 30, 42,
            50, 40, 30, 42,
            100, 80, 60, 42,
            100, 80, 60, 42,
        }, rgba);
    }

    [Fact]
    public void Fast_forward_uses_shortened_frame_period()
    {
        Assert.Equal(5, FramePacing.SleepMilliseconds(framePeriodMs: 8.33, elapsedMs: 3.1));
        Assert.Equal(13, FramePacing.SleepMilliseconds(framePeriodMs: 16.67, elapsedMs: 3.1));
    }

    [Fact]
    public void Frame_pacing_handles_overrun_and_caps_long_sleep()
    {
        Assert.Equal(1, FramePacing.SleepMilliseconds(framePeriodMs: 8.33, elapsedMs: 9));
        Assert.Equal(50, FramePacing.SleepMilliseconds(framePeriodMs: 100, elapsedMs: 0));
    }

    [Fact]
    public void Presentation_limit_caps_output_without_redefining_content_cadence()
    {
        Assert.Equal(50.0, FramePacing.PresentationIntervalMilliseconds(20));
        Assert.Equal(16.6667, FramePacing.PresentationIntervalMilliseconds(60), 3);
        Assert.Equal(16.6667, FramePacing.PresentationIntervalMilliseconds(120), 3);

        var next = 0.0;
        var count = 0;
        for (var now = 0.0; now <= 1600; now += 16)
        {
            if (FramePacing.TrySchedulePresentation(now, ref next, 40))
                count++;
        }

        Assert.InRange(count, 62, 66);
    }
}
