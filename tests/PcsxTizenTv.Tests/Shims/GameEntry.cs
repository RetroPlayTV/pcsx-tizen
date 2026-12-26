namespace PcsxTizenTv;

/// <summary>Test shim — keep in sync with <see cref="GameLibrary"/>.</summary>
internal readonly struct GameEntry
{
    internal GameEntry(
        string displayName,
        string path,
        string? coverUrl = null,
        string? serial = null,
        string? dataBinUrl = null,
        GameCoverServerMeta serverCover = default,
        PsxCatalogMeta catalog = default)
    {
        DisplayName = displayName;
        Path = path;
        CoverUrl = coverUrl;
        Serial = serial;
        DataBinUrl = dataBinUrl;
        ServerCover = serverCover;
        Catalog = catalog;
    }

    internal string DisplayName { get; }
    internal string Path { get; }
    internal string? CoverUrl { get; }
    internal string? Serial { get; }
    internal string? DataBinUrl { get; }
    internal GameCoverServerMeta ServerCover { get; }
    internal PsxCatalogMeta Catalog { get; }
}