using System.Runtime.InteropServices;

namespace PcsxTizenTv.Tests;

public sealed class VideoFrameBufferTests
{
    [Fact]
    public void ConvertToRgba_Rgb565_ExpandsBitsLikeHost()
    {
        const int w = 2;
        const int h = 1;
        const int stride = 4;
        var src = new byte[] { 0x00, 0xF8, 0xE0, 0x07 };
        var dst = new byte[w * h * 4];
        VideoFrameBuffer.ConvertToRgba(src, w, h, stride, pixelFormat: 2, dst);
        Assert.Equal<byte>(255, dst[0]);
        Assert.Equal<byte>(0, dst[1]);
        Assert.Equal<byte>(0, dst[2]);
        Assert.Equal<byte>(255, dst[3]);
        Assert.Equal<byte>(0, dst[4]);
        Assert.Equal<byte>(255, dst[5]);
        Assert.Equal<byte>(0, dst[6]);
        Assert.Equal<byte>(255, dst[7]);
    }

    [Fact]
    public void ConvertToRgba_Xrgb8888_ToRgba()
    {
        const int w = 1;
        const int h = 1;
        const int stride = 4;
        var src = new byte[] { 0x11, 0x22, 0x33, 0xFF };
        var dst = new byte[4];
        VideoFrameBuffer.ConvertToRgba(src, w, h, stride, pixelFormat: 1, dst);
        Assert.Equal(0x33, dst[0]);
        Assert.Equal(0x22, dst[1]);
        Assert.Equal(0x11, dst[2]);
        Assert.Equal(255, dst[3]);
    }

    [Fact]
    public void TryTakeRaw_ReturnsLatestPublishedFrame()
    {
        var buf = new VideoFrameBuffer();
        var raw = new byte[] { 0x00, 0xF8, 0xE0, 0x07 };
        var handle = GCHandle.Alloc(raw, GCHandleType.Pinned);
        try
        {
            buf.Push(handle.AddrOfPinnedObject(), 2, 1, 4, pixelFormat: 2);
        }
        finally
        {
            handle.Free();
        }

        byte[]? snapshot = null;
        Assert.True(buf.TryTakeRaw(ref snapshot, out var w, out var h, out var stride, out var fmt));
        Assert.Equal(2, w);
        Assert.Equal(1, h);
        Assert.Equal(4, stride);
        Assert.Equal(2, fmt);
        Assert.NotNull(snapshot);
        Assert.Equal(4, snapshot!.Length);
    }
}