using PcsxTizenTv;
using Xunit;

namespace PcsxTizenTv.Tests;

public sealed class VideoViewportTests
{
    [Fact]
    public void Classic_43_centers_image_without_distortion_on_widescreen()
    {
        var result = VideoViewport.Compute(1920, 1080, 320, 240, letterbox43: true, integerScale: false);

        Assert.Equal(new VideoViewportRect(240, 0, 1440, 1080), result);
    }

    [Fact]
    public void Integer_43_keeps_high_resolution_ps1_modes_at_four_by_three()
    {
        var result = VideoViewport.Compute(1920, 1080, 512, 240, letterbox43: true, integerScale: true);

        Assert.Equal(new VideoViewportRect(320, 60, 1280, 960), result);
    }

    [Fact]
    public void Stretch_fills_the_whole_viewport()
    {
        var result = VideoViewport.Compute(1920, 1080, 320, 240, letterbox43: false, integerScale: false);

        Assert.Equal(new VideoViewportRect(0, 0, 1920, 1080), result);
    }

    [Fact]
    public void Classic_43_corrects_high_resolution_frame_pixel_aspect()
    {
        var result = VideoViewport.Compute(1920, 1080, 512, 240, letterbox43: true, integerScale: false);

        Assert.Equal(new VideoViewportRect(240, 0, 1440, 1080), result);
    }
}
