namespace PcsxTizenTv.Tests;

public sealed class RomCueSheetTests
{
    private const string MultiTrackCue =
        "FILE \"audio.wav\" WAVE\n"
        + "  TRACK 01 AUDIO\n"
        + "    INDEX 01 00:00:00\n"
        + "FILE \"game.bin\" BINARY\n"
        + "  TRACK 02 MODE1/2048\n"
        + "    INDEX 01 00:00:00\n";

    [Fact]
    public void FirstDataBinFile_SkipsAudioTrack()
    {
        Assert.Equal("game.bin", RomCueSheet.FirstDataBinFile(MultiTrackCue));
    }

    [Fact]
    public void AllFileNames_YieldsEachFileEntry()
    {
        var names = RomCueSheet.AllFileNames(MultiTrackCue).ToArray();
        Assert.Equal(2, names.Length);
        Assert.Equal("audio.wav", names[0]);
        Assert.Equal("game.bin", names[1]);
    }

    [Fact]
    public void DataBinFileNames_SkipsAudioWave()
    {
        var names = RomCueSheet.DataBinFileNames(MultiTrackCue).ToArray();
        Assert.Single(names);
        Assert.Equal("game.bin", names[0]);
    }

    [Fact]
    public void OmitAudioOnlyFiles_RemovesAudioBlock()
    {
        var trimmed = RomCueSheet.OmitAudioOnlyFiles(MultiTrackCue);
        Assert.DoesNotContain("audio.wav", trimmed, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("game.bin", trimmed, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FirstDataBinFile_FallsBackToFirstFileWhenNoDataTrack()
    {
        const string cue =
            "FILE \"only.bin\" BINARY\n"
            + "  TRACK 01 AUDIO\n"
            + "    INDEX 01 00:00:00\n";
        Assert.Equal("only.bin", RomCueSheet.FirstDataBinFile(cue));
    }
}