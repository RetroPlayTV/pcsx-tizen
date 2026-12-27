using System.Runtime.InteropServices;

namespace PcsxTizenTv.Tests;

public sealed class V5Tests
{
    [Theory]
    [InlineData(1280,720,80)]
    [InlineData(1920,1080,95)]
    [InlineData(3840,2160,90)]
    public void Underscan_keeps_all_edges_and_centers_output(int w,int h,int zoom)
    {
        foreach (var aspect in new[] {AspectMode.Classic43,AspectMode.Stretch,AspectMode.Integer43})
        {
            var s = RenderProfileDefs.Present(RenderProfile.Original);
            s.Aspect=aspect;
            s.IntegerScale=aspect==AspectMode.Integer43;
            s.Geometry=new VideoGeometrySettings(zoom,0,0,0,0,0,0);
            var crop=VideoViewport.SourceCrop(512,240,4.0/3,w,h,aspect,s.Geometry);
            Assert.Equal(new VideoViewportRect(0,0,512,240),crop);
            var r=VideoViewport.Output(w,h,512,240,4.0/3,crop,s);
            Assert.Equal((w-r.Width)/2,r.X);
            Assert.Equal((h-r.Height)/2,r.Y);
            Assert.True(r.X>0 && r.Y>0);
            Assert.True(r.Height<=h*zoom/100 && r.Width<=w*zoom/100);
        }
    }

    [Fact]
    public void Two_players_keep_independent_buttons_and_latched_axes_for_300_frames()
    {
        PadState.Clear();
        try
        {
            for(int i=0;i<300;i++)
            {
                PadState.PublishGamePad(0,1<<PadState.A,i,4000,6000,0,0);
                PadState.PublishGamePad(1,1<<PadState.X,i,-5000,7000,9000,-13000);
                PadState.LatchForCore();
                Assert.Equal(1<<PadState.A,PadState.LatchedBits(0));
                Assert.Equal(1<<PadState.X,PadState.LatchedBits(1));
                Assert.Equal(-13000,PadState.LatchedAnalogAxis(1,1,1));
                Assert.Equal(4000,PadState.LatchedAnalogAxis(0,0,0));
            }
            PadState.ClearGamePadPort(1);
            PadState.LatchForCore();
            Assert.Equal(0,PadState.LatchedBits(1));
            Assert.Equal(0,PadState.LatchedAnalogAxis(1,1,1));
        }
        finally { PadState.Clear(); }
    }

    [Fact]
    public void Frame_switches_pitch_and_texture_size_without_reusing_old_pixels()
    {
        var fb=new VideoFrameBuffer();
        var pipeline=new PicturePipeline();
        var s=new VideoPresentSettings { Effects=new PictureEffects {Scale=1,Compare=true} };
        var ptr=Marshal.AllocHGlobal(1024*480*4);
        try
        {
            byte[]? raw=null;
            foreach(var (width,height,pad,color) in new[]{(512,240,64,0xf800),(1024,480,0,0x07e0),(320,240,16,0x001f),(640,480,0,0xf800),(512,240,0,0x07e0)})
            {
                int stride=2*width+pad;
                var bytes=new byte[stride*height];
                for(int y=0;y<height;y++)
                for(int x=0;x<width;x++)
                {
                    bytes[y*stride+2*x]=(byte)color;
                    bytes[y*stride+2*x+1]=(byte)(color>>8);
                }
                Marshal.Copy(bytes,0,ptr,bytes.Length);
                fb.Push(ptr,(uint)width,(uint)height,(ulong)stride,2);
                Assert.True(fb.TryTakeRaw(ref raw,out int w,out int h,out var pitch,out var fmt));
                var rgba=new byte[w*h*4];
                VideoFrameBuffer.ConvertToRgba(raw!,w,h,pitch,fmt,rgba);
                var result=pipeline.Process(rgba,ref w,ref h,s);
                Assert.Equal(width<=512 ? width*2 : width,w);
                Assert.Equal(w*h*4,result.Length);
                int channel=color==0xf800?0:color==0x07e0?1:2;
                foreach(var index in new[]{0,w-1,w*(h-1),w*h-1}) Assert.True(result[index*4+channel]>=248);
            }
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    [Fact]
    public void Scale2x_follows_diagonal_without_changing_input()
    {
        int w=3,h=3;
        var src=new byte[36];
        src[4]=src[12]=200;
        var s=new VideoPresentSettings {Effects=new PictureEffects {Scale=1}};
        var output=new PicturePipeline().Process(src,ref w,ref h,s);
        Assert.Equal(200,output[(2*6+2)*4]);
        Assert.Equal(0,output[(2*6+3)*4]);
        Assert.Equal(0,src[16]);
    }

    [Fact]
    public void Bilinear_strength_increases_blending()
    {
        int last=0;
        for(int i=2;i<=5;i++)
        {
            int w=2,h=1;
            var s=new VideoPresentSettings {Effects=new PictureEffects {Scale=i}};
            var output=new PicturePipeline().Process(new byte[]{0,0,0,255,255,255,255,255},ref w,ref h,s);
            Assert.True(output[4]>last);
            last=output[4];
            Assert.Equal(255,output[7]);
        }
        Assert.Equal(64,last);
    }

    [Fact]
    public void Compare_protects_left_and_source_and_allows_reuse()
    {
        int w=4,h=3;
        var a=Enumerable.Repeat((byte)80,w*h*4).ToArray();
        var pipeline=new PicturePipeline();
        var s=new VideoPresentSettings { Effects=new PictureEffects { Compare=true,Brightness=15,Gamma=10,Contrast=5 } };
        var b=pipeline.Process(a,ref w,ref h,s);
        Assert.Equal(80,b[0]);
        Assert.True(b[12]>80);
        Assert.Equal(80,b[15]);
        Assert.Equal(80,a[12]);
        Assert.Same(b,pipeline.Process(a,ref w,ref h,s));
        s.Effects=default;
        Assert.Same(a,pipeline.Process(a,ref w,ref h,s));
    }

    [Fact]
    public void Dither_softens_low_contrast_only()
    {
        int w=3,h=3;
        var a=Enumerable.Repeat((byte)100,36).ToArray();
        var s=new VideoPresentSettings {Effects=new PictureEffects {Dither=100}};
        for(int c=0;c<3;c++) a[16+c]=112;
        Assert.Equal(106,new PicturePipeline().Process(a,ref w,ref h,s)[16]);
        for(int c=0;c<3;c++) a[16+c]=255;
        Assert.Equal(255,new PicturePipeline().Process(a,ref w,ref h,s)[16]);
    }

    [Fact]
    public void Profile_roundtrip_and_no_persistent_experimental_shader()
    {
        var dir=Directory.CreateTempSubdirectory();
        void Init(string? path)
        {
            VideoCoreSettingsStore.Load(path);
            VideoGeometryStore.Load(path);
            VideoUpscaleStore.Load(path);
            VideoOutputFpsStore.Load(path);
            AspectModeStore.Load(path);
            RenderProfileStore.Load(path);
        }
        try
        {
            Init(dir.FullName);
            foreach(var p in Enum.GetValues<RenderProfile>())
            {
                RenderProfileStore.ResetTo(p);
                Init(dir.FullName);
                Assert.Equal(p,RenderProfileStore.Current);
                if(p==RenderProfile.Pixel) Assert.True(RenderProfileStore.PresentSettings.IntegerScale);
                if(p==RenderProfile.Tv4K) Assert.Equal(40,RenderProfileStore.PresentSettings.Effects.Sharp);
            }
            VideoGeometryStore.SelectZoom(85);
            PictureStore.Set(VideoOptionId.Gamma,15);
            PictureStore.Set(VideoOptionId.Gpu,4);
            PictureStore.Set(VideoOptionId.Compare,1);
            Init(dir.FullName);
            Assert.Equal(15,PictureStore.Current.Gamma);
            Assert.Equal(0,PictureStore.Current.Gpu);
            Assert.False(PictureStore.Current.Compare);
            Assert.Equal(85,VideoGeometryStore.Current.Zoom);
        }
        finally { Init(null);dir.Delete(true); }
    }

    [Fact]
    public void Video_rows_follow_the_effective_resolution_and_pause_policy()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            VideoCoreSettingsStore.Load(dir.FullName);
            RenderProfileStore.Load(dir.FullName);
            foreach(int resolution in new[]{1,2,1})
            {
                VideoCoreSettingsStore.SelectResolution(resolution);
                var rows=VideoOptionCatalog.List(VideoCategory.Graphics,false);
                Assert.Equal(resolution==1,rows.Any(x=>x.Id==VideoOptionId.HiResDownscaling));
                Assert.Equal(resolution==2,rows.Any(x=>x.Id==VideoOptionId.TextureFixup));
            }
            var pause=VideoOptionCatalog.List(null,true);
            Assert.All(pause,o=>Assert.Equal(VideoOptionPolicy.Immediate,o.Policy));
            Assert.Contains(pause,o=>o.Id==VideoOptionId.Recover);
            Assert.DoesNotContain(VideoOptionCatalog.List(null,false),o=>o.Id==VideoOptionId.Recover);
            foreach(var row in pause) Assert.NotEmpty(row.Label);
        }
        finally { VideoCoreSettingsStore.Load(null);RenderProfileStore.Load(null);dir.Delete(true); }
    }

    [Fact]
    public void All_selector_rows_and_toolbar_refresh_reachable()
    {
        foreach(int n in new[]{0,1,4,5,42})
        {
            Assert.Equal(-1, TvNavigation.SettingsStep(0,-1,n));
            Assert.Equal(-1, TvNavigation.SettingsStep(n-1,1,n));
            Assert.Equal(n-1, TvNavigation.SettingsStep(-1,-1,n));
            Assert.Equal(n == 0 ? -1 : 0, TvNavigation.SettingsStep(-1,1,n));
            Assert.True(TvNavigation.Refresh(3,1,false));
            Assert.False(TvNavigation.Refresh(3,1,true));
            Assert.False(TvNavigation.Refresh(0,1,false));
        }
        foreach(int count in new[]{1,7,8,25,26})
        {
            int at=0;
            for(int i=0;i<count;i++)
            {
                Assert.Equal(i,at);
                at=TvNavigation.Step(at,1,count);
            }
            Assert.Equal(0,at);
            Assert.Equal(count-1,TvNavigation.Step(0,-1,count));
            Assert.InRange(TvNavigation.Page(count-1,1,count,7),0,count-1);
        }
    }
}

public sealed class ControllerModesTests
{
    [Fact]
    public void Two_persistent_port_defaults_and_independent_game_override()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            ControllerModes.Load(dir.FullName);
            GameVideoProfileStore.Load(dir.FullName);
            Assert.Equal(1u,ControllerModes.Device(0));
            ControllerModes.Cycle(0);
            ControllerModes.Cycle(1);
            ControllerModes.Cycle(1);
            ControllerModes.Load(dir.FullName);
            Assert.Equal(517u,ControllerModes.Device(0));
            Assert.Equal(261u,ControllerModes.Device(1));
            var game = new GameEntry("Toy Story 2","sample.cue",serial:"SLUS-00893");
            GameVideoProfileStore.OpenEditor(game);
            GameVideoProfileStore.SelectEditor(VideoOptionId.PadOne,0);
            GameVideoProfileStore.SelectEditor(VideoOptionId.PadTwo,1);
            GameVideoProfileStore.SelectEditor(VideoOptionId.Zoom,90);
            GameVideoProfileStore.Activate(game);
            Assert.Equal(1u,ControllerModes.Device(0));
            Assert.Equal(517u,ControllerModes.Device(1));
            var settings = new VideoPresentSettings();
            GameVideoProfileStore.ApplyTo(settings);
            Assert.Equal(90,settings.Geometry.Zoom);
            GameVideoProfileStore.Deactivate();
            Assert.Equal(517u,ControllerModes.Device(0));
            Assert.Equal(261u,ControllerModes.Device(1));
        }
        finally { ControllerModes.Load(null); GameVideoProfileStore.Deactivate(); dir.Delete(true); }
    }

    [Fact]
    public void Linux_stick_keeps_both_axes_through_center_until_disconnect()
    {
        PadState.Clear();
        try
        {
            PadState.SetLinuxDirections("js3", 0);
            PadState.SetEvdevConnected(0, true);
            PadState.PublishGamePad(0, 0, 1, 31789, 19000, 22000, 0);
            PadState.EvdevSetStickAxis(0, true, false, -32767);
            PadState.EvdevSetStickAxis(0, true, true, 129);
            PadState.LatchForCore();
            Assert.Equal(1 << PadState.Up, PadState.LatchedBits(0));
            Assert.Equal(0, PadState.LatchedAnalogAxis(0, 0, 0));
            Assert.Equal(-32767, PadState.LatchedAnalogAxis(0, 0, 1));
            Assert.Equal(22000, PadState.LatchedAnalogAxis(0, 1, 0));

            PadState.EvdevSetStickAxis(0, true, true, -24000);
            PadState.LatchForCore();
            Assert.Equal((1 << PadState.Up) | (1 << PadState.Left), PadState.LatchedBits(0));
            PadState.EvdevSetStickAxis(0, true, true, 0);
            PadState.EvdevSetStickAxis(0, true, false, 0);
            PadState.LatchForCore();
            Assert.Equal(0, PadState.LatchedBits(0));
            Assert.Equal(0, PadState.LatchedAnalogAxis(0, 0, 1));

            PadState.ClearEvdevPort(0);
            PadState.SetEvdevConnected(0, false);
            Assert.Equal(31789, PadState.AnalogAxis(0, 0, 0));
        }
        finally { PadState.Clear(); }
    }

    [Fact]
    public void Neutral_validated_hat_and_left_stick_work_in_digital_and_analog_modes()
    {
        PadState.Clear();
        try
        {
            PadState.SetLinuxDirections("js2",0);
            PadState.SetEvdevConnected(0,true);
            PadState.EvdevSetStickAxis(0,true,true,short.MinValue);
            PadState.LatchForCore();
            Assert.Equal(1<<PadState.Left,PadState.LatchedBits(0));
            PadState.LatchForCore(true,false);
            Assert.Equal(0,PadState.LatchedBits(0));
            Assert.Equal(short.MinValue,PadState.LatchedAnalogAxis(0,0,0));
            PadState.EvdevSetStickAxis(0,true,true,2200);
            PadState.LatchForCore(true,false);
            Assert.Equal(0,PadState.LatchedAnalogAxis(0,0,0));
        }
        finally { PadState.Clear(); }
    }
}
