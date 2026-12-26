namespace PcsxTizenTv.Tests;

public sealed class StoreAndProfileTests
{
    [Fact]
    public void RenderProfileDefs_CoreOptions_IncludeBiosAndMemcard()
    {
        var opts = RenderProfileDefs.CoreOptions(RenderProfile.Balanced);
        Assert.DoesNotContain(opts, kv => kv.Key.Contains("analog_combo") || kv.Key.Contains("spu_") || kv.Key.Contains("multitap"));
        Assert.Contains(opts, kv => kv.Key == "pcsx_rearmed_frameskip_type" && kv.Value == "disabled");
        var perf = RenderProfileDefs.CoreOptions(RenderProfile.Performance);
        Assert.Contains(perf, kv => kv.Key == "pcsx_rearmed_frameskip_type" && kv.Value == "disabled");
    }

    [Fact]
    public void RenderProfileDefs_Next_CyclesAllProfiles()
    {
        Assert.Equal(RenderProfile.Balanced, RenderProfileDefs.Next(RenderProfile.Performance));
        Assert.Equal(RenderProfile.Quality, RenderProfileDefs.Next(RenderProfile.Balanced));
        var visited = new HashSet<RenderProfile>();
        var p = RenderProfile.Performance;
        while (visited.Add(p)) p = RenderProfileDefs.Next(p);
        Assert.Equal(8, visited.Count);
        Assert.Equal(RenderProfile.Performance, p);
        Assert.Equal(RenderProfile.Retro, RenderProfileDefs.Next(RenderProfile.Quality));
    }

    [Fact]
    public void VideoCoreSettings_AutoFollowsRenderProfileAndOverridesApplyToCoreOptions()
    {
        var dir = NewTempDir();
        try
        {
            VideoCoreSettingsStore.Load(dir);
            var quality = VideoCoreSettingsStore.CoreOptions(RenderProfile.Quality);
            Assert.Equal("enabled", quality["pcsx_rearmed_neon_enhancement_enable"]);
            Assert.Equal("enabled", quality["pcsx_rearmed_neon_enhancement_tex_adj_v2"]);
            Assert.Equal("enabled", quality["pcsx_rearmed_dithering"]);

            VideoCoreSettingsStore.CycleEnhancedResolution(); // Auto -> Off
            VideoCoreSettingsStore.CycleDithering(); // Auto -> Off
            VideoCoreSettingsStore.CycleThreadedRendering(); // Profile -> core Auto
            Assert.Equal("auto", VideoCoreSettingsStore.CoreOptions(RenderProfile.Quality)["pcsx_rearmed_gpu_thread_rendering"]);
            VideoCoreSettingsStore.CycleThreadedRendering(); // Auto -> Off
            VideoCoreSettingsStore.CycleRgb32Output();
            VideoCoreSettingsStore.CycleHorizontalOverscan(); // Off -> Auto
            VideoCoreSettingsStore.CycleScreenCentering(); // Auto -> game-controlled

            var options = VideoCoreSettingsStore.CoreOptions(RenderProfile.Quality);
            Assert.Equal("disabled", options["pcsx_rearmed_neon_enhancement_enable"]);
            Assert.Equal("disabled", options["pcsx_rearmed_dithering"]);
            Assert.Equal("disabled", options["pcsx_rearmed_gpu_thread_rendering"]);
            Assert.Equal("enabled", options["pcsx_rearmed_rgb32_output"]);
            Assert.Equal("auto", options["pcsx_rearmed_show_overscan"]);
            Assert.Equal("game", options["pcsx_rearmed_screen_centering"]);
            Assert.Equal("disabled", File.ReadAllText(Path.Combine(dir, "video-core-enhanced-resolution.txt")));
            Assert.Equal("enabled", File.ReadAllText(Path.Combine(dir, "video-core-rgb32-output.txt")));
        }
        finally
        {
            VideoCoreSettingsStore.Load(null);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VideoCoreSettings_LoadSave_CoversSupportedManualGeometryAndReloadOption()
    {
        var dir = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "video-core-hires-downscaling.txt"), "enabled");
            File.WriteAllText(Path.Combine(dir, "video-core-texture-fixup.txt"), "enabled");
            File.WriteAllText(Path.Combine(dir, "video-core-dithering.txt"), "force");
            File.WriteAllText(Path.Combine(dir, "video-core-interlaced-video.txt"), "disabled");
            File.WriteAllText(Path.Combine(dir, "video-core-centering-x.txt"), "-4");
            File.WriteAllText(Path.Combine(dir, "video-core-centering-y.txt"), "5");
            File.WriteAllText(Path.Combine(dir, "video-core-centering-height.txt"), "-8");
            VideoCoreSettingsStore.Load(dir);

            var options = VideoCoreSettingsStore.CoreOptions(RenderProfile.Balanced);
            Assert.Equal("enabled", options["pcsx_rearmed_scale_hires"]);
            Assert.Equal("enabled", options["pcsx_rearmed_neon_enhancement_tex_adj_v2"]);
            Assert.Equal("force", options["pcsx_rearmed_dithering"]);
            Assert.Equal("disabled", options["pcsx_rearmed_neon_interlace_enable_v2"]);
            Assert.Equal("-4", options["pcsx_rearmed_screen_centering_x"]);
            Assert.Equal("5", options["pcsx_rearmed_screen_centering_y"]);
            Assert.Equal("-8", options["pcsx_rearmed_screen_centering_h_adj"]);

            VideoCoreSettingsStore.CycleRgb32Output();
            VideoCoreSettingsStore.Save();
            Assert.Equal("enabled", File.ReadAllText(Path.Combine(dir, "video-core-hires-downscaling.txt")));
            Assert.Equal("force", File.ReadAllText(Path.Combine(dir, "video-core-dithering.txt")));
            Assert.Equal("enabled", File.ReadAllText(Path.Combine(dir, "video-core-rgb32-output.txt")));

            VideoCoreSettingsStore.Load(null);
            VideoCoreSettingsStore.Load(dir);
            Assert.Equal("-4", VideoCoreSettingsStore.CenteringXLabel);
            Assert.Equal("+5", VideoCoreSettingsStore.CenteringYLabel);
            Assert.Equal("-8", VideoCoreSettingsStore.CenteringHeightLabel);
            Assert.Contains("next game", VideoCoreSettingsStore.Rgb32OutputLabel, StringComparison.Ordinal);
        }
        finally
        {
            VideoCoreSettingsStore.Load(null);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void FastForwardStore_LoadAndCycle_Persists()
    {
        var dir = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "fast-forward.txt"), "2");
            FastForwardStore.Load(dir);
            Assert.Equal(2, FastForwardStore.Multiplier);
            FastForwardStore.Cycle();
            Assert.Equal(3, FastForwardStore.Multiplier);
            FastForwardStore.Save();
            Assert.Equal("3", File.ReadAllText(Path.Combine(dir, "fast-forward.txt")).Trim());
            FastForwardStore.ForceRealtime();
            Assert.Equal(1, FastForwardStore.Multiplier);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void AspectModeStore_ApplyTo_UpdatesPresentSettings()
    {
        var dir = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "aspect-mode.txt"), "stretch");
            AspectModeStore.Load(dir);
            var s = RenderProfileDefs.Present(RenderProfile.Balanced);
            AspectModeStore.ApplyTo(s);
            Assert.False(s.Letterbox43);
            Assert.False(s.IntegerScale);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Aspect_mode_cycles_all_three_layouts_and_persists_each_change()
    {
        var dir = NewTempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "aspect-mode.txt"), "classic");
            AspectModeStore.Load(dir);
            Assert.Equal("4:3", AspectModeStore.Label);

            AspectModeStore.Cycle();
            Assert.Equal("4:3 integer", AspectModeStore.Label);
            var integer = RenderProfileDefs.Present(RenderProfile.Balanced);
            AspectModeStore.ApplyTo(integer);
            Assert.True(integer.Letterbox43);
            Assert.True(integer.IntegerScale);
            Assert.Equal("integer", File.ReadAllText(Path.Combine(dir, "aspect-mode.txt")));

            AspectModeStore.Cycle();
            Assert.Equal("16:9 / Stretch", AspectModeStore.Label);
            var stretch = RenderProfileDefs.Present(RenderProfile.Balanced);
            AspectModeStore.ApplyTo(stretch);
            Assert.False(stretch.Letterbox43);
            Assert.False(stretch.IntegerScale);
            Assert.Equal("stretch", File.ReadAllText(Path.Combine(dir, "aspect-mode.txt")));

            AspectModeStore.Cycle();
            Assert.Equal("16:9 / Proportional zoom", AspectModeStore.Label);
            Assert.Equal("zoom", File.ReadAllText(Path.Combine(dir, "aspect-mode.txt")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VideoOutputFpsStore_CyclesAndPersistsOnlySupportedLimits()
    {
        var dir = NewTempDir();
        try
        {
            VideoOutputFpsStore.Load(dir);
            Assert.Equal(0, VideoOutputFpsStore.TargetFps);
            Assert.Equal(60, VideoOutputFpsStore.EffectiveMaxFps);

            foreach (var fps in new[] { 20, 25, 30, 40, 50, 60, 0 })
            {
                VideoOutputFpsStore.Cycle();
                VideoOutputFpsStore.Save();
                Assert.Equal(fps, VideoOutputFpsStore.TargetFps);
                Assert.Equal(fps == 0 ? 60 : fps, VideoOutputFpsStore.EffectiveMaxFps);
            }

            VideoOutputFpsStore.Load(dir);
            Assert.Equal(0, VideoOutputFpsStore.TargetFps);
            File.WriteAllText(Path.Combine(dir, "video-output-fps.txt"), "29");
            VideoOutputFpsStore.Load(dir);
            Assert.Equal(0, VideoOutputFpsStore.TargetFps);
            VideoOutputFpsStore.Cycle();
            Assert.Equal("20 FPS", VideoOutputFpsStore.Label);
        }
        finally
        {
            VideoOutputFpsStore.Load(null);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void UiLocale_LoadSaveAndPick()
    {
        var dir = NewTempDir();
        try
        {
            UiLocale.Load(null);
            UiLocale.Set(AppLanguage.Pt);
            UiLocale.Load(dir);
            Assert.Equal(AppLanguage.En, UiLocale.Current);
            File.WriteAllText(Path.Combine(dir, "locale.txt"), "lang=invalid\n");
            UiLocale.Load(dir);
            Assert.Equal(AppLanguage.En, UiLocale.Current);
            File.WriteAllText(Path.Combine(dir, "locale.txt"), "lang=en\n");
            UiLocale.Load(dir);
            Assert.Equal(AppLanguage.En, UiLocale.Current);
            Assert.Equal("Hello", UiLocale.Pick("Ola", "Hello", "Hola"));
            UiLocale.Cycle();
            Assert.Equal(AppLanguage.Es, UiLocale.Current);
            foreach (var (language, code, name) in new[] {
                (AppLanguage.Es, "es", "Español"),
                (AppLanguage.En, "en", "English"),
                (AppLanguage.Pt, "pt", "Português")
            })
            {
                UiLocale.Set(language);
                Assert.Contains("lang=" + code, File.ReadAllText(Path.Combine(dir, "locale.txt")));
                UiLocale.Load(null);
                UiLocale.Cycle();
                UiLocale.Load(dir);
                Assert.Equal(language, UiLocale.Current);
                Assert.Equal(name, UiLocale.DisplayName);
            }
        }
        finally
        {
            UiLocale.Load(null);
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcsx-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
