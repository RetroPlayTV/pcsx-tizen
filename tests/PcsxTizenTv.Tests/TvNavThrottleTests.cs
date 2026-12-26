namespace PcsxTizenTv.Tests;

public sealed class TvNavThrottleTests
{
    [Fact]
    public void ShouldSkipNavStep_RespectsGap()
    {
        Assert.False(TvNavThrottle.ShouldSkipNavStep());
        Assert.True(TvNavThrottle.ShouldSkipNavStep());
        Thread.Sleep(360);
        Assert.False(TvNavThrottle.ShouldSkipNavStep());
    }
}