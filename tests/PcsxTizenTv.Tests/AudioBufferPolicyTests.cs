using System.Runtime.InteropServices;

namespace PcsxTizenTv.Tests;

public sealed class AudioBufferPolicyTests
{
    private const int Rate = 44100;
    private const int LatencyMs = AudioBufferPolicy.DefaultLatencyMs;

    [Fact]
    public void PrefillAtHalfCapacity_DoesNotSignalUnderrun()
    {
        var capacity = AudioBufferPolicy.RingCapacityBytes(Rate, LatencyMs);
        var prefill = AudioBufferPolicy.StereoBytesForMs(Rate, LatencyMs);
        Assert.Equal(50, AudioBufferPolicy.RingOccupancyPercent(prefill, capacity));
        Assert.False(AudioBufferPolicy.ShouldSignalUnderrun(prefill, capacity, Rate, LatencyMs, 60));
    }

    [Fact]
    public void PostDrainTroughNearThirtyPercent_DoesNotSignalUnderrun_BlackScreenRegression()
    {
        var capacity = AudioBufferPolicy.RingCapacityBytes(Rate, LatencyMs);
        var filled = capacity * 30 / 100;
        Assert.InRange(AudioBufferPolicy.RingOccupancyPercent(filled, capacity), 29, 31);
        Assert.False(AudioBufferPolicy.ShouldSignalUnderrun(filled, capacity, Rate, LatencyMs, 60));
    }

    [Fact]
    public void NearlyEmptySignalsUnderrun()
    {
        var capacity = AudioBufferPolicy.RingCapacityBytes(Rate, LatencyMs);
        var filled = capacity * 10 / 100;
        Assert.True(AudioBufferPolicy.ShouldSignalUnderrun(filled, capacity, Rate, LatencyMs, 60));
    }

    [Fact]
    public void ModerateReserve_DoesNotSignalUnderrun_BlackScreenRegression()
    {
        var capacity = AudioBufferPolicy.RingCapacityBytes(Rate, LatencyMs);
        var filled = capacity * 40 / 100;
        Assert.False(AudioBufferPolicy.ShouldSignalUnderrun(filled, capacity, Rate, LatencyMs, 60));
    }

    [Fact]
    public void WantsCatchUp_OnlyWhenClearlyLow()
    {
        var capacity = AudioBufferPolicy.RingCapacityBytes(Rate, LatencyMs);
        Assert.False(AudioBufferPolicy.WantsCatchUp(capacity / 2, capacity));
        Assert.True(AudioBufferPolicy.WantsCatchUp(capacity * 20 / 100, capacity));
    }

    [Fact]
    public void CoreOptionMap_KeepsFrameskipDisabled()
    {
        using var map = new CoreOptionMap();
        map.ApplyProfile(RenderProfile.Balanced);
        Assert.True(map.TryGetValuePointer("pcsx_rearmed_frameskip_type", out var ptr));
        Assert.Equal("disabled", Marshal.PtrToStringAnsi(ptr));
    }
}