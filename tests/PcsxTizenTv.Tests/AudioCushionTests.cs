using System;
using Xunit;

namespace PcsxTizenTv.Tests;

public sealed class AudioCushionTests
{
    private static byte[] Frames(int count, byte start)
    {
        var b = new byte[count * 4];
        for (var i = 0; i < b.Length; i++) b[i] = (byte)(start + i);
        return b;
    }

    [Fact]
    public void Sizes_follow_the_sample_rate()
    {
        Assert.Equal(3528 * 4, AudioCushion.BytesForMs(44100, 80));
        Assert.Equal(80.0, AudioCushion.MsForBytes(44100, 3528 * 4), 3);
        Assert.Equal(0, new AudioCushion(4001).Capacity % 4);
    }

    [Fact]
    public void Fifo_order_survives_wraparound()
    {
        var c = new AudioCushion(40); // 10 frames
        Assert.Equal(24, c.Write(Frames(6, 0)));
        var dst = new byte[16];
        Assert.Equal(16, c.Read(dst));
        Assert.Equal(Frames(4, 0), dst);
        var more = Frames(8, 100);
        Assert.Equal(32, c.Write(more)); // wraps
        Assert.Equal(40, c.Count);
        Assert.Equal(0, c.Free);
        var all = new byte[40];
        Assert.Equal(40, c.Read(all));
        Assert.Equal(Frames(6, 0).AsSpan(16, 8).ToArray(), all.AsSpan(0, 8).ToArray());
        Assert.Equal(more, all.AsSpan(8, 32).ToArray());
        Assert.Equal(0, c.Count);
    }

    [Fact]
    public void Full_cushion_rejects_extra_and_drop_oldest_keeps_newest()
    {
        var c = new AudioCushion(16); // 4 frames
        Assert.Equal(16, c.Write(Frames(6, 0)));
        Assert.Equal(0, c.Write(Frames(1, 50)));
        Assert.Equal(8, c.DropOldest(6)); // rounds up to whole frames
        Assert.Equal(8, c.Write(Frames(2, 200)));
        var all = new byte[16];
        c.Read(all);
        Assert.Equal(Frames(4, 0).AsSpan(8, 8).ToArray(), all.AsSpan(0, 8).ToArray());
        Assert.Equal(Frames(2, 200), all.AsSpan(8, 8).ToArray());
    }

    [Fact]
    public void Reads_and_writes_use_whole_frames_only()
    {
        var c = new AudioCushion(40);
        Assert.Equal(4, c.Write(new byte[7]));
        Assert.Equal(0, c.Read(new byte[3]));
        Assert.Equal(4, c.Read(new byte[9]));
        c.Write(Frames(3, 1));
        c.Clear();
        Assert.Equal(0, c.Count);
        Assert.Equal(40, c.Free);
    }
}
