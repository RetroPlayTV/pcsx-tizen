namespace PcsxTizenTv.Tests;

public sealed class JoydevPulseFilterTests
{
    [Fact]
    public void AbruptR2DropBridgesFirstLongGapButGradualReleaseDoesNot()
    {
        var trigger = new JoydevPulseFilter();
        Assert.True(trigger.ObserveTrigger(32767, true, 0));
        Assert.False(trigger.ObserveTrigger(-32767, false, 55));
        Assert.False(trigger.ReleaseDue(229));
        Assert.False(trigger.ObserveTrigger(32767, true, 229));
        Assert.False(trigger.ObserveTrigger(-32767, false, 300));
        Assert.True(trigger.ReleaseDue(550));
        Assert.True(trigger.ObserveTrigger(32767, true, 600));
        Assert.False(trigger.ObserveTrigger(12000, true, 640));
        Assert.False(trigger.ObserveTrigger(-12000, false, 660));
        Assert.True(trigger.ReleaseDue(755));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void VerticalPulseTrainHoldsThroughLongGapsAndReleasesOnce(int direction)
    {
        var filter = new JoydevPulseFilter();
        Assert.True(filter.Observe(direction, 0));
        Assert.False(filter.Observe(0, 58));
        Assert.False(filter.ReleaseDue(129));
        Assert.False(filter.Observe(direction, 130));
        Assert.False(filter.Observe(0, 361));
        Assert.False(filter.ReleaseDue(589));
        Assert.False(filter.Observe(direction, 590));
        Assert.False(filter.Observe(0, 660));
        Assert.False(filter.ReleaseDue(909));
        Assert.True(filter.ReleaseDue(910));
        Assert.False(filter.ReleaseDue(911));
    }

    [Fact]
    public void OppositeDirectionAndInitialSnapshotCancelPendingRelease()
    {
        var filter = new JoydevPulseFilter();
        Assert.True(filter.Observe(-1, 0));
        Assert.False(filter.Observe(0, 70));
        Assert.True(filter.Observe(1, 71));
        Assert.False(filter.ReleaseDue(200));
        Assert.False(filter.Observe(0, 210));
        Assert.True(filter.Observe(0, 220, initial: true));
        Assert.False(filter.ReleaseDue(500));
    }

    [Fact]
    public void IsolatedTapAndTriggerNoiseDoNotProlongRelease()
    {
        var filter = new JoydevPulseFilter();
        Assert.True(filter.Observe(1, 0));
        Assert.False(filter.Observe(1, 30));
        Assert.False(filter.Observe(0, 60));
        Assert.False(filter.Observe(0, 130));
        Assert.False(filter.ReleaseDue(154));
        Assert.True(filter.ReleaseDue(155));
        Assert.True(filter.Observe(1, 165));
    }

    [Fact]
    public void R2PulsesRemainIndependentOfVerticalRelease()
    {
        var trigger = new JoydevPulseFilter();
        var vertical = new JoydevPulseFilter();
        Assert.True(vertical.Observe(-1, 0));
        Assert.False(vertical.Observe(0, 40));
        Assert.True(trigger.Observe(1, 0));
        Assert.False(trigger.Observe(0, 55));
        Assert.False(trigger.Observe(1, 125));
        Assert.True(vertical.ReleaseDue(135));
        Assert.False(trigger.Observe(0, 199));
        Assert.False(trigger.ReleaseDue(344));
        Assert.False(trigger.Observe(1, 344));
        Assert.False(trigger.ReleaseDue(800));
    }
}
