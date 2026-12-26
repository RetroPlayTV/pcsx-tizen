using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace PcsxTizenTv.Tests;

public sealed class TvPictureTests
{
    [Fact]
    public void ManagedWebpDecoderProducesValidCover()
    {
        using var image = new Image<Rgba32>(96, 96);
        for (int y = 0; y < 96; y++)
            for (int x = 0; x < 96; x++) image[x, y] = new Rgba32((byte)(2*x), (byte)y, (byte)(x+y));
        using var stream = new MemoryStream();
        image.SaveAsWebp(stream);
        var png = CoverArtRaster.NormalizeToPngBytes(stream.ToArray());
        Assert.NotNull(png);
        using var cover = Image.Load(png);
        Assert.Equal(96, cover.Width);
        Assert.Equal(96, cover.Height);
    }

    [Fact]
    public void ShelfOnlyRemovesCompleteCacheMatte()
    {
        int h = 520;
        var bytes = new byte[400 * h * 4];
        for (int i = 0; i < bytes.Length; i += 4)
        {
            bytes[i] = 19;
            bytes[i + 1] = 28;
            bytes[i + 2] = 43;
            bytes[i + 3] = 255;
        }
        bytes[60 * 400 * 4] = 99;
        bytes[0] = 0;
        Assert.Same(bytes, CoverArtRaster.SquarePreview(bytes, 400, ref h));
        bytes[0] = 19;
        var square = CoverArtRaster.SquarePreview(bytes, 400, ref h);
        Assert.Equal(400, h);
        Assert.Equal(99, square[0]);
    }

    [Fact]
    public void ProfileChangeKeepsGeometryAndSharpFilterRoundTrips()
    {
        var dir = Directory.CreateTempSubdirectory();
        void Init(string? path)
        {
            RenderProfileStore.Load(path);
            VideoCoreSettingsStore.Load(path);
            VideoGeometryStore.Load(path);
            AspectModeStore.Load(path);
            VideoUpscaleStore.Load(path);
        }
        try
        {
            Init(dir.FullName);
            AspectModeStore.Set(AspectMode.Integer43);
            VideoGeometryStore.Cycle(VideoGeometryOption.Left);
            RenderProfileStore.CycleNext();
            Init(dir.FullName);
            Assert.Equal(AspectMode.Integer43, AspectModeStore.Current);
            Assert.Equal(5, VideoGeometryStore.Current.Left);
            for (int i = 0; i < 3; i++) VideoUpscaleStore.Cycle();
            VideoUpscaleStore.Load(dir.FullName);
            Assert.Equal(TvUpscaleSampling.SharpLinear, VideoUpscaleStore.Sampling);
            VideoUpscaleStore.Cycle();
            Assert.Equal(TvUpscaleSampling.Auto, VideoUpscaleStore.Sampling);
        }
        finally { Init(null); dir.Delete(true); }
    }

    [Fact]
    public void IndividualSamplingAndResolutionAreAppliedAfterThePreset()
    {
        var dir = Directory.CreateTempSubdirectory();
        var game = new GameEntry("Test", "example.cue", serial: "SLUS-00001");
        try
        {
            VideoCoreSettingsStore.Load(null);
            GameVideoProfileStore.Load(dir.FullName);
            GameVideoProfileStore.OpenEditor(game);
            GameVideoProfileStore.CycleEditor(VideoOptionId.Resolution);
            for (int i = 0; i < 3; i++) GameVideoProfileStore.CycleEditor(VideoOptionId.Sampling);
            GameVideoProfileStore.Activate(game);
            using var map = new CoreOptionMap();
            map.ApplyProfile(RenderProfile.Quality);
            Assert.True(map.TryGetValuePointer("pcsx_rearmed_neon_enhancement_tex_adj_v2", out var value));
            Assert.Equal("disabled", System.Runtime.InteropServices.Marshal.PtrToStringAnsi(value));
            var settings = RenderProfileDefs.Present(RenderProfile.Quality);
            GameVideoProfileStore.ApplyTo(settings);
            Assert.Equal(TvUpscaleSampling.SharpLinear, settings.Sampling);
        }
        finally { GameVideoProfileStore.Deactivate(); GameVideoProfileStore.Load(""); dir.Delete(true); }
    }

    [Theory]
    [InlineData(1920,1080,1280,960)]
    [InlineData(3840,2160,2880,2160)]
    public void IntegerScaleUsesActualPresentationWindow(int w,int h,int dw,int dh)
    {
        var preset = new VideoPresentSettings { Aspect = AspectMode.Integer43, IntegerScale = true };
        var rect = VideoViewport.Output(w,h,320,240,4.0/3,new VideoViewportRect(0,0,320,240),preset);
        Assert.Equal(dw, rect.Width);
        Assert.Equal(dh, rect.Height);
    }
}
