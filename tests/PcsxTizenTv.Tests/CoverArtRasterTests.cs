using SixLabors.ImageSharp;

namespace PcsxTizenTv.Tests;

public sealed class CoverArtRasterTests
{
    [Fact]
    public void WritePlaceholderDisc_CreatesValidPng()
    {
        var path = Path.Combine(Path.GetTempPath(), "pcsx-disc-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            CoverArtRaster.WritePlaceholderDisc(path);
            Assert.True(new FileInfo(path).Length > 256);
            using var img = Image.Load(path);
            Assert.True(img.Width >= 64);
            Assert.True(img.Height >= 64);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}