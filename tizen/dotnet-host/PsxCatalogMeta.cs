using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PcsxTizenTv;

/// <summary>Metadados PSX DataCenter (index.json <c>psx_catalog</c> ou API).</summary>
internal readonly struct PsxCatalogMeta
{
    internal static readonly PsxCatalogMeta None = default;

    internal PsxCatalogMeta(
        string? serial,
        string? catalogTitle,
        string? officialTitle,
        string? region,
        string? genre,
        string? developer,
        string? publisher,
        string? releaseDate,
        string? players,
        string? memoryBlocks,
        string? trackCount,
        string? imageSize,
        string? description,
        string? features,
        string? datacenterUrl,
        IReadOnlyList<string>? screenshots)
    {
        Serial = serial;
        CatalogTitle = catalogTitle;
        OfficialTitle = officialTitle;
        Region = region;
        Genre = genre;
        Developer = developer;
        Publisher = publisher;
        ReleaseDate = releaseDate;
        Players = players;
        MemoryBlocks = memoryBlocks;
        TrackCount = trackCount;
        ImageSize = imageSize;
        Description = description;
        Features = features;
        DatacenterUrl = datacenterUrl;
        Screenshots = screenshots ?? Array.Empty<string>();
    }

    internal string? Serial { get; }
    internal string? CatalogTitle { get; }
    internal string? OfficialTitle { get; }
    internal string? Region { get; }
    internal string? Genre { get; }
    internal string? Developer { get; }
    internal string? Publisher { get; }
    internal string? ReleaseDate { get; }
    internal string? Players { get; }
    internal string? MemoryBlocks { get; }
    internal string? TrackCount { get; }
    internal string? ImageSize { get; }
    internal string? Description { get; }
    internal string? Features { get; }
    internal string? DatacenterUrl { get; }
    internal IReadOnlyList<string> Screenshots { get; }

    internal bool IsEmpty =>
        string.IsNullOrWhiteSpace(Serial) &&
        string.IsNullOrWhiteSpace(OfficialTitle) &&
        string.IsNullOrWhiteSpace(Genre);

    internal bool HasRichDetail =>
        !string.IsNullOrWhiteSpace(Description) ||
        !string.IsNullOrWhiteSpace(Developer) ||
        !string.IsNullOrWhiteSpace(Publisher);

    internal string DisplayTitle(string fallbackDisplayName) =>
        !string.IsNullOrWhiteSpace(OfficialTitle) ? OfficialTitle!.Trim()
        : !string.IsNullOrWhiteSpace(CatalogTitle) ? CatalogTitle!.Trim()
        : fallbackDisplayName;

    internal PsxCatalogMeta Merge(PsxCatalogMeta other)
    {
        if (other.IsEmpty)
            return this;
        return new PsxCatalogMeta(
            other.Serial ?? Serial,
            other.CatalogTitle ?? CatalogTitle,
            other.OfficialTitle ?? OfficialTitle,
            other.Region ?? Region,
            other.Genre ?? Genre,
            other.Developer ?? Developer,
            other.Publisher ?? Publisher,
            other.ReleaseDate ?? ReleaseDate,
            other.Players ?? Players,
            other.MemoryBlocks ?? MemoryBlocks,
            other.TrackCount ?? TrackCount,
            other.ImageSize ?? ImageSize,
            other.Description ?? Description,
            other.Features ?? Features,
            other.DatacenterUrl ?? DatacenterUrl,
            other.Screenshots.Count > 0 ? other.Screenshots : Screenshots);
    }

    internal static PsxCatalogMeta ParseIndex(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return None;
        var serial = Str(root, "serial");
        var catalogTitle = Str(root, "title");
        var region = Str(root, "region");
        var datacenterUrl = Str(root, "datacenter_url");
        if (root.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.Object)
            return FromDetail(detail).Merge(new PsxCatalogMeta(
                serial, catalogTitle, null, region, null, null, null, null, null, null, null, null, null, null,
                datacenterUrl, null));
        return new PsxCatalogMeta(
            serial, catalogTitle, null, region, null, null, null, null, null, null, null, null, null, null,
            datacenterUrl, null);
    }

    internal static PsxCatalogMeta FromDetail(JsonElement d)
    {
        var shots = ParseScreenshots(d);
        return new PsxCatalogMeta(
            Str(d, "serial"),
            Str(d, "common_title"),
            Str(d, "official_title"),
            Str(d, "region"),
            Str(d, "genre"),
            Str(d, "developer"),
            Str(d, "publisher"),
            Str(d, "release_date"),
            Str(d, "players"),
            Str(d, "number_of_memory_card_blocks") ?? Str(d, "memory_blocks"),
            Str(d, "track_count"),
            Str(d, "image_size_mb"),
            Trunc(Str(d, "description"), 900),
            Trunc(Str(d, "features"), 480),
            Str(d, "page_url"),
            shots);
    }

    internal static PsxCatalogMeta ParseApiGame(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return None;
        var serial = Str(root, "serial");
        var title = Str(root, "title");
        var region = Str(root, "region");
        var url = Str(root, "info_url");
        PsxCatalogMeta meta = new(serial, title, title, region, null, null, null, null, null, null, null, null,
            null, null, url, null);
        if (root.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.Object)
            meta = FromDetail(detail).Merge(meta);
        return meta;
    }

    private static IReadOnlyList<string> ParseScreenshots(JsonElement d)
    {
        if (!d.TryGetProperty("screenshots", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();
        var list = new List<string>(4);
        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.String)
                continue;
            var u = el.GetString();
            if (string.IsNullOrWhiteSpace(u))
                continue;
            list.Add(u);
            if (list.Count >= 3)
                break;
        }
        return list;
    }

    private static string? Str(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            ? EmptyToNull(p.GetString())
            : null;

    private static string? EmptyToNull(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string? Trunc(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s))
            return null;
        s = s.Trim();
        if (s.Length <= max)
            return s;
        return s[..(max - 1)].TrimEnd() + "…";
    }
}