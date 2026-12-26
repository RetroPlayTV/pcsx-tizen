using System.Runtime.InteropServices;

namespace PcsxTizenTv.Tests;

public sealed class VideoReviewTests
{
    [Theory]
    [InlineData(1280, 720, 160, 0, 960, 720)]
    [InlineData(1920, 1080, 240, 0, 1440, 1080)]
    [InlineData(3840, 2160, 480, 0, 2880, 2160)]
    public void FourByThreeFitsTelevision(int w, int h, int x, int y, int dw, int dh)
    {
        Assert.Equal(new VideoViewportRect(x, y, dw, dh), VideoViewport.Fit(w, h, 240, 4.0 / 3, false));
    }

    [Theory]
    [InlineData(256)]
    [InlineData(320)]
    [InlineData(368)]
    [InlineData(512)]
    [InlineData(640)]
    public void ZoomCropsCenterWithoutAssumingSquarePs1Pixels(int width)
    {
        var crop = VideoViewport.SourceCrop(width, 240, 4.0 / 3, 1920, 1080,
            AspectMode.Zoom, VideoGeometrySettings.Default);
        Assert.Equal(width, crop.Width);
        Assert.InRange(crop.Height, 179, 181);
        Assert.InRange(crop.Y, 29, 31);
    }

    [Fact]
    public void IndependentCropAndPositionCopyTheExpectedMarkers()
    {
        var settings = new VideoGeometrySettings(100, 10, 20, 5, 15, 0, 0);
        var crop = VideoViewport.SourceCrop(20, 20, 4.0 / 3, 1920, 1080, AspectMode.Classic43, settings);
        Assert.Equal(new VideoViewportRect(2, 1, 14, 16), crop);
        var src = new byte[20 * 20 * 4];
        for (var y = 0; y < 20; y++)
            for (var x = 0; x < 20; x++)
                src[(y * 20 + x) * 4] = (byte)(y * 20 + x);
        var dst = new byte[crop.Width * crop.Height * 4];
        VideoViewport.CopyCrop(src, 20, crop, dst);
        Assert.Equal(src[(1 * 20 + 2) * 4], dst[0]);
        Assert.Equal(src[(16 * 20 + 15) * 4], dst[(14 * 16 - 1) * 4]);
    }

    [Fact]
    public void DefaultCoreValuesArePublishedAndIdenticalMapsStayClean()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            GameVideoProfileStore.Deactivate();
            VideoCoreSettingsStore.Load(dir);
            using var map = new CoreOptionMap();
            map.ApplyProfile(RenderProfile.Balanced);
            Assert.True(map.ConsumeDirty());
            AssertValue("pcsx_rearmed_analog_combo", "disabled");
            AssertValue("pcsx_rearmed_show_overscan", "disabled");
            AssertValue("pcsx_rearmed_screen_centering", "auto");
            AssertValue("pcsx_rearmed_screen_centering_x", "0");
            AssertValue("pcsx_rearmed_screen_centering_y", "0");
            AssertValue("pcsx_rearmed_screen_centering_h_adj", "0");
            AssertValue("pcsx_rearmed_neon_interlace_enable_v2", "auto");
            map.ApplyProfile(RenderProfile.Balanced);
            Assert.False(map.ConsumeDirty());
            VideoCoreSettingsStore.CycleHorizontalOverscan();
            map.ApplyProfile(RenderProfile.Balanced);
            VideoCoreSettingsStore.CycleHorizontalOverscan();
            VideoCoreSettingsStore.CycleHorizontalOverscan();
            map.ApplyProfile(RenderProfile.Balanced);
            Assert.False(map.ConsumeDirty());
            VideoCoreSettingsStore.CycleHorizontalOverscan();
            VideoCoreSettingsStore.CycleScreenCentering();
            map.ApplyProfile(RenderProfile.Balanced);
            Assert.True(map.ConsumeDirty());
            VideoCoreSettingsStore.CycleHorizontalOverscan();
            VideoCoreSettingsStore.CycleHorizontalOverscan();
            VideoCoreSettingsStore.CycleScreenCentering();
            VideoCoreSettingsStore.CycleScreenCentering();
            VideoCoreSettingsStore.CycleScreenCentering();
            map.ApplyProfile(RenderProfile.Balanced);
            Assert.True(map.ConsumeDirty());
            AssertValue("pcsx_rearmed_show_overscan", "disabled");
            AssertValue("pcsx_rearmed_screen_centering", "auto");

            void AssertValue(string key, string value)
            {
                Assert.True(map.TryGetValuePointer(key, out var pointer));
                Assert.Equal(value, Marshal.PtrToStringAnsi(pointer));
            }
        }
        finally { VideoCoreSettingsStore.Load(null); Directory.Delete(dir, true); }
    }

    [Fact]
    public void SnapshotIncludesItsOwnVersionAndSession()
    {
        var buffer = new VideoFrameBuffer();
        var bytes = new byte[] { 1, 2, 3, 4 };
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            buffer.Clear();
            var session = buffer.Session;
            buffer.Push(pin.AddrOfPinnedObject(), 2, 1, 4, 2);
            byte[]? copy = null;
            Assert.True(buffer.TryTakeRaw(ref copy, out var w, out var h, out var stride, out var format,
                out var version, out var capturedSession));
            Assert.Equal(session, capturedSession);
            Assert.Equal(buffer.Version, version);
            Assert.Equal((2, 1, 4, 2), (w, h, stride, format));
            Assert.Equal(bytes, copy);
            buffer.Clear();
            Assert.True(buffer.Session > capturedSession);
            Assert.False(buffer.TryTakeRaw(ref copy, out _, out _, out _, out _));
        }
        finally { pin.Free(); }
    }

    [Fact]
    public void GameOverridesFollowSerialAcrossLocationsAndDoNotChangeGlobalCoreSettings()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            GameVideoProfileStore.Load(dir);
            VideoCoreSettingsStore.Load(dir);
            var local = new GameEntry("Game", "/local/game.cue", serial: "SLUS-01120");
            var remote = new GameEntry("Game", "http://example.test/game.cue", serial: "SLUS-01120");
            Assert.Equal(GameVideoProfileStore.Identify(local), GameVideoProfileStore.Identify(remote));
            GameVideoProfileStore.OpenEditor(local);
            GameVideoProfileStore.CycleEditor(VideoOptionId.Resolution);
            GameVideoProfileStore.CycleEditor(VideoOptionId.Resolution);
            GameVideoProfileStore.Activate(remote);
            var options = VideoCoreSettingsStore.CoreOptions(RenderProfile.Balanced);
            Assert.Equal("enabled", options["pcsx_rearmed_neon_enhancement_enable"]);
            GameVideoProfileStore.Deactivate();
            options = VideoCoreSettingsStore.CoreOptions(RenderProfile.Balanced);
            Assert.Equal("disabled", options["pcsx_rearmed_neon_enhancement_enable"]);
            GameVideoProfileStore.OpenEditor(remote);
            GameVideoProfileStore.ResetEditor();
            GameVideoProfileStore.Activate(local);
            Assert.False(GameVideoProfileStore.IsActive);
        }
        finally
        {
            GameVideoProfileStore.Deactivate();
            VideoCoreSettingsStore.Load(null);
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void PartialGeometryFileRecoversEachValue()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "video-geometry.txt"), "150,broken,10");
            VideoGeometryStore.Load(dir);
            Assert.Equal(150, VideoGeometryStore.Current.Zoom);
            Assert.Equal(0, VideoGeometryStore.Current.Left);
            Assert.Equal(10, VideoGeometryStore.Current.Right);
            VideoGeometryStore.Cycle(VideoGeometryOption.Reset);
            VideoGeometryStore.Load(dir);
            Assert.Equal(100, VideoGeometryStore.Current.Zoom);
            Assert.Equal(0, VideoGeometryStore.Current.Right);
        }
        finally { VideoGeometryStore.Load(null); Directory.Delete(dir, true); }
    }
}

public sealed class VideoPresentationStateTests
{
    [Fact]
    public void FailedBindingCanRetryAndSettingsCanRedrawAStaticFrame()
    {
        var state = new VideoPresentationState();
        state.BeginSession(4);
        Assert.False(state.IsCurrent(12));
        // A failed upload or bind has no commit.
        Assert.False(state.IsCurrent(12));
        Assert.True(state.Commit(12, 4));
        Assert.True(state.IsCurrent(12));
        state.InvalidateSettings();
        Assert.False(state.IsCurrent(12));
        Assert.True(state.Commit(12, 4));
        state.BeginSession(5);
        Assert.False(state.IsCurrent(12));
        Assert.False(state.Commit(12, 4));
        Assert.True(state.Commit(13, 5));
    }
}

public sealed class CoreSessionDefaultsTests
{
    [Fact]
    public void AudioMigrationDoesNotFollowLaterVideoProfiles()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            CoreSessionDefaults.Load(dir, RenderProfile.Performance);
            Assert.Equal("off", CoreSessionDefaults.AudioInterpolation);
            CoreSessionDefaults.Load(dir, RenderProfile.Quality);
            Assert.Equal("off", CoreSessionDefaults.AudioInterpolation);
            File.WriteAllText(Path.Combine(dir, "audio-core-interpolation.txt"), "gaussian");
            CoreSessionDefaults.Load(dir, RenderProfile.Performance);
            Assert.Equal("gaussian", CoreSessionDefaults.AudioInterpolation);
        }
        finally { Directory.Delete(dir, true); }
    }
}

public sealed class SettingsFileTests
{
    [Fact]
    public void BatchWritesAndInterruptedBatchCanBeRecovered()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var first = Path.Combine(dir, "first.txt");
            var second = Path.Combine(dir, "second.txt");
            SettingsFile.Batch(dir + Path.DirectorySeparatorChar, () =>
            {
                SettingsFile.Write(first, "one");
                SettingsFile.Write(second, "two");
                Assert.False(File.Exists(first));
            });
            Assert.Equal("one", File.ReadAllText(first));
            Assert.Equal("two", File.ReadAllText(second));
            string Encode(string value) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));
            File.WriteAllText(Path.Combine(dir, "video-settings.pending"),
                Encode("first.txt") + ":" + Encode("recovered"));
            SettingsFile.Recover(dir);
            Assert.Equal("recovered", File.ReadAllText(first));
            Assert.False(File.Exists(Path.Combine(dir, "video-settings.pending")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
