namespace PcsxTizenTv.Tests;

public sealed class PsxDiscSerialTests
{
    [Theory]
    [InlineData("SLUS01120", "SLUS-01120")]
    [InlineData("slus01120", "SLUS-01120")]
    public void NormalizeSerialStem_AcceptsCompactOrDashed(string input, string expected) =>
        Assert.Equal(expected, PsxDiscSerial.NormalizeSerialStem(input));

    [Fact]
    public void NormalizeSerialStem_RejectsGarbage() =>
        Assert.Null(PsxDiscSerial.NormalizeSerialStem("not-a-serial"));

    [Fact]
    public void ToXlenoreFileStem_FormatsNineChars()
    {
        Assert.Equal("SLUS-01120", PsxDiscSerial.ToCoverFileStem("SLUS01120"));
        Assert.Equal("xy", PsxDiscSerial.ToCoverFileStem("xy"));
    }

    [Fact]
    public void TryGetCoverSerial_FromFilename()
    {
        PsxDiscSerial.ClearCache();
        var serial = PsxDiscSerial.TryGetCoverSerial("/games/Crash [SLUS-011.20].cue", catalogSerial: null);
        Assert.Equal("SLUS-01120", serial);
    }

    [Fact]
    public void TryGetCoverSerial_PrefersCatalogStem()
    {
        PsxDiscSerial.ClearCache();
        var serial = PsxDiscSerial.TryGetCoverSerial("/games/unknown.cue", catalogSerial: "SLPS_025.89");
        Assert.Equal("SLPS-02589", serial);
    }

    [Fact]
    public void TryGetCoverSerial_FromBinPattern()
    {
        PsxDiscSerial.ClearCache();
        var dir = Path.Combine(Path.GetTempPath(), "pcsx-serial-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var bin = Path.Combine(dir, "game.bin");
            var payload = new byte[4096];
            var tag = "SLUS-011.20"u8.ToArray();
            tag.CopyTo(payload, 0x8000 % 4096); // within first 4 KiB read
            tag.CopyTo(payload, 512);
            File.WriteAllBytes(bin, payload);
            var serial = PsxDiscSerial.TryGetCoverSerial(bin, null);
            Assert.Equal("SLUS-01120", serial);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
