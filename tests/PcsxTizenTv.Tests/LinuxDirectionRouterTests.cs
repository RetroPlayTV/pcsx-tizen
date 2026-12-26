using PcsxTizenTv;
using Xunit;

namespace PcsxTizenTv.Tests;

[Collection("SharedPadState")]
public sealed class LinuxDirectionRouterTests
{
    [Fact]
    public void Logged_hat_hold_survives_samsung_expiry_and_releases_without_a_timer()
    {
        PadState.Clear();
        try
        {
            var router = new LinuxDirectionRouter();
            var right = 1 << PadState.Right;
            var square = 1 << PadState.Y;
            PadState.SetEvdevConnected(0, true);
            PadState.SetEvdevConnected(1, true);
            PadState.PublishGamePad(0, right, 0, 0, 0, 0, 0);
            router.ObserveHat("js0", true, 0, true);
            router.ObserveHat("js1", true, 32767, false); // 54444.12 ms
            PadState.SetButton(1, PadState.B, true); // Linux alias, not a second action
            PadState.PublishGamePad(0, square, 0, 0, 0, 0, 0);
            PadState.LatchForCore(); // Samsung direction expired at 54762.88 ms
            Assert.Equal(right | square, PadState.LatchedBits(0));
            Assert.Equal(0, PadState.LatchedBits(1));
            router.ObserveHat("js0", true, -32767, false);
            Assert.Equal(right | square, PadState.Bits);
            router.ObserveHat("js1", true, 0, false); // 55361.65 ms
            PadState.LatchForCore();
            Assert.Equal(square, PadState.LatchedBits(0));

            router.ObserveHat("js1", false, 32767, false);
            PadState.PublishGamePad(0, right | square, 0, 0, 0, 0, 0);
            for (var frame = 0; frame < 600; frame++)
            {
                PadState.LatchForCore();
                Assert.Equal((1 << PadState.Down) | square, PadState.LatchedBits(0));
            }
            router.ObserveHat("js1", false, 0, false);
            PadState.LatchForCore();
            Assert.Equal(square, PadState.LatchedBits(0));
        }
        finally { PadState.Clear(); }
    }

    [Fact]
    public void Resync_disconnect_and_ui_keep_one_source_even_when_neutral()
    {
        PadState.Clear();
        try
        {
            var router = new LinuxDirectionRouter();
            router.ObserveHat("other", true, 32767, true);
            Assert.False(PadState.HasLinuxDirections);
            router.ObserveHat("active", false, -32767, false);
            Assert.True(PadState.HasLinuxDirections);
            var hold = 0;
            var last = UiNavDir.None;
            Assert.True(TvUiNav.TickFromInput(ref hold, ref last, out var dir));
            Assert.Equal(UiNavDir.Up, dir);
            router.BeginResync();
            router.EndResync(new[] { "active", "other" });
            router.ObserveHat("active", false, -32767, true);
            Assert.Equal(1 << PadState.Up, PadState.Bits);
            router.ObserveHat("active", false, 0, false);
            Assert.True(PadState.HasLinuxDirections);
            Assert.False(TvUiNav.TickFromInput(ref hold, ref last, out dir));
            Assert.Equal(UiNavDir.None, dir);
            router.Forget("active");
            Assert.False(PadState.HasLinuxDirections);
            router.ObserveHat("replacement", true, 32767, false);
            Assert.True(PadState.HasLinuxDirections);
            router.BeginResync();
            router.EndResync(new[] { "other" });
            Assert.False(PadState.HasLinuxDirections);
        }
        finally { PadState.Clear(); }
    }
}
