using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PcsxTizenTv.Tests;

public sealed class CoverHeaderTests
{
    private static byte[] Encode(bool jpeg, int w, int h)
    {
        using var image = new Image<Rgba32>(w, h, new Rgba32(200, 20, 20, 255));
        using var ms = new MemoryStream();
        if (jpeg) image.SaveAsJpeg(ms); else image.SaveAsPng(ms);
        return ms.ToArray();
    }

    [Theory]
    [InlineData(false, 400, 520)]
    [InlineData(false, 128, 128)]
    [InlineData(true, 300, 200)]
    public void HeaderSizeAndCanDecodeWorkWithoutDecoding(bool jpeg, int w, int h)
    {
        var bytes = Encode(jpeg, w, h);
        Assert.True(CoverArtRaster.TryReadHeaderSize(bytes, out var hw, out var hh));
        Assert.Equal((w, h), (hw, hh));
        Assert.True(CoverArtRaster.CanDecode(bytes));
    }

    [Fact]
    public void GarbageAndTinyImagesAreRejected()
    {
        Assert.False(CoverArtRaster.CanDecode(new byte[200]));
        Assert.False(CoverArtRaster.CanDecode(Encode(false, 4, 4)));
        var truncated = Encode(false, 400, 520);
        Assert.False(CoverArtRaster.TryReadHeaderSize(truncated[..20], out _, out _));
    }
}
