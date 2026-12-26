using System.Text.Json;
using Xunit;

namespace PcsxTizenTv.Tests;

public class PsxCatalogMetaTests
{
    [Fact]
    public void ParseIndex_merges_detail_and_root()
    {
        var json = """
            {
              "serial": "SLUS-00619",
              "title": "Diablo",
              "region": "NTSC-U",
              "detail": {
                "official_title": "Diablo",
                "genre": "RPG",
                "publisher": "Blizzard",
                "description": "Desc",
                "screenshots": ["https://example/a.jpg", "https://example/b.jpg"]
              }
            }
            """;
        using var doc = JsonDocument.Parse(json);
        var meta = PsxCatalogMeta.ParseIndex(doc.RootElement);
        Assert.Equal("SLUS-00619", meta.Serial);
        Assert.Equal("Diablo", meta.OfficialTitle);
        Assert.Equal("RPG", meta.Genre);
        Assert.Equal(2, meta.Screenshots.Count);
    }
}