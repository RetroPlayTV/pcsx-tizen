using System.Collections.Generic;
using PcsxTizenTv;
using Xunit;

namespace PcsxTizenTv.Tests;

/// <summary>Toy Story 2 (SLUS-00893) zoom/left-shift regression: PS1 widths, 2x frames and offsets.</summary>
public sealed class VideoGeometryRegressionTests
{
    private static VideoPresentSettings Settings(AspectMode aspect, VideoGeometrySettings geometry)
    {
        var s = RenderProfileDefs.Present(RenderProfile.Balanced);
        s.Aspect = aspect;
        s.Letterbox43 = aspect is AspectMode.Classic43 or AspectMode.Integer43;
        s.IntegerScale = aspect == AspectMode.Integer43;
        s.Geometry = geometry;
        return s;
    }

    public static IEnumerable<object[]> Frames => new[]
    {
        new object[] { 256, 240 }, new object[] { 320, 240 }, new object[] { 368, 240 },
        new object[] { 512, 240 }, new object[] { 640, 240 }, new object[] { 640, 480 },
        // 2x enhanced resolution output for 256/320/368/512 native widths.
        new object[] { 512, 480 }, new object[] { 640, 576 }, new object[] { 736, 480 },
        new object[] { 1024, 480 },
    };

    [Theory]
    [MemberData(nameof(Frames))]
    public void Default_geometry_keeps_the_whole_frame(int w, int h)
    {
        var crop = VideoViewport.SourceCrop(w, h, 4f / 3f, 1920, 1080, AspectMode.Classic43,
            VideoGeometrySettings.Default);
        Assert.Equal(new VideoViewportRect(0, 0, w, h), crop);
    }

    [Theory]
    [MemberData(nameof(Frames))]
    public void Classic_43_output_is_centered_four_by_three_for_every_width(int w, int h)
    {
        var settings = Settings(AspectMode.Classic43, VideoGeometrySettings.Default);
        var crop = VideoViewport.SourceCrop(w, h, 4f / 3f, 1920, 1080, settings.Aspect, settings.Geometry);
        var output = VideoViewport.Output(1920, 1080, w, h, 4.0 / 3.0, crop, settings);
        Assert.Equal(new VideoViewportRect(240, 0, 1440, 1080), output);
    }

    [Theory]
    [MemberData(nameof(Frames))]
    public void Horizontal_offset_without_zoom_does_not_shift_or_crop(int w, int h)
    {
        foreach (var x in new[] { -20, -5, 5, 20 })
        {
            var crop = VideoViewport.SourceCrop(w, h, 4f / 3f, 1920, 1080, AspectMode.Classic43,
                new VideoGeometrySettings(100, 0, 0, 0, 0, x, 0));
            Assert.Equal(new VideoViewportRect(0, 0, w, h), crop);
        }
    }

    [Theory]
    [InlineData(320, 240)]
    [InlineData(512, 240)]
    [InlineData(1024, 480)]
    public void Zoom_is_centered_and_offset_stays_inside_the_frame(int w, int h)
    {
        var centered = VideoViewport.SourceCrop(w, h, 4f / 3f, 1920, 1080, AspectMode.Classic43,
            new VideoGeometrySettings(200, 0, 0, 0, 0, 0, 0));
        Assert.Equal(new VideoViewportRect(w / 4, h / 4, w / 2, h / 2), centered);

        var left = VideoViewport.SourceCrop(w, h, 4f / 3f, 1920, 1080, AspectMode.Classic43,
            new VideoGeometrySettings(200, 0, 0, 0, 0, -20, 0));
        Assert.Equal(w / 4 - w / 5, left.X);
        Assert.InRange(left.X + left.Width, 1, w);
    }

    [Fact]
    public void Crop_rows_use_source_stride_with_non_zero_x_offset()
    {
        const int w = 512, h = 4;
        var src = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                src[(y * w + x) * 4] = (byte)(x + y);
        var crop = new VideoViewportRect(100, 1, 300, 2);
        var dst = new byte[crop.Width * crop.Height * 4];
        VideoViewport.CopyCrop(src, w, crop, dst);
        Assert.Equal((byte)(100 + 1), dst[0]);
        Assert.Equal((byte)((399 + 1) & 0xFF), dst[(crop.Width - 1) * 4]);
        Assert.Equal((byte)(100 + 2), dst[crop.Width * 4]);
    }

    [Fact]
    public void Enhanced_resolution_disables_hires_downscaling_sent_to_core()
    {
        var options = new Dictionary<string, string>
        {
            ["pcsx_rearmed_neon_enhancement_enable"] = "enabled",
            ["pcsx_rearmed_neon_enhancement_tex_adj_v2"] = "enabled",
            ["pcsx_rearmed_scale_hires"] = "enabled",
        };
        CoreOptionMap.GateEffectiveVideoOptions(options);
        Assert.Equal("disabled", options["pcsx_rearmed_scale_hires"]);
        Assert.Equal("enabled", options["pcsx_rearmed_neon_enhancement_tex_adj_v2"]);
    }

    [Fact]
    public void Native_resolution_keeps_hires_downscaling_and_gates_texture_fixup()
    {
        var options = new Dictionary<string, string>
        {
            ["pcsx_rearmed_neon_enhancement_enable"] = "disabled",
            ["pcsx_rearmed_neon_enhancement_tex_adj_v2"] = "enabled",
            ["pcsx_rearmed_scale_hires"] = "enabled",
        };
        CoreOptionMap.GateEffectiveVideoOptions(options);
        Assert.Equal("enabled", options["pcsx_rearmed_scale_hires"]);
        Assert.Equal("disabled", options["pcsx_rearmed_neon_enhancement_tex_adj_v2"]);
    }
}
