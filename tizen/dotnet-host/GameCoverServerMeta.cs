namespace PcsxTizenTv;

/// <summary>Metadados de capa vindos do index.json (servidor PC).</summary>
internal readonly struct GameCoverServerMeta
{
    internal static readonly GameCoverServerMeta None = default;

    internal GameCoverServerMeta(
        string? id,
        string? status,
        int revision,
        string? thumbUrl,
        string? frontUrl,
        string? discUrl,
        string? jewelUrl,
        string? backUrl = null)
    {
        Id = id;
        Status = status;
        Revision = revision;
        ThumbUrl = thumbUrl;
        FrontUrl = frontUrl;
        DiscUrl = discUrl;
        JewelUrl = jewelUrl;
        BackUrl = backUrl;
    }

    internal bool IsNetworkUnavailable =>
        string.Equals(Status, "unavailable", System.StringComparison.OrdinalIgnoreCase);

    internal bool IsUnavailable => IsNetworkUnavailable;

    internal bool HasTierUrls =>
        !string.IsNullOrWhiteSpace(ThumbUrl) ||
        !string.IsNullOrWhiteSpace(FrontUrl) ||
        !string.IsNullOrWhiteSpace(DiscUrl) ||
        !string.IsNullOrWhiteSpace(JewelUrl) ||
        !string.IsNullOrWhiteSpace(BackUrl);

    internal string? UrlFor(NetCoverCache.Tier tier) => tier switch
    {
        NetCoverCache.Tier.Thumb => ThumbUrl,
        NetCoverCache.Tier.Preview => FrontUrl,
        NetCoverCache.Tier.Disc => DiscUrl,
        NetCoverCache.Tier.Jewel => JewelUrl,
        _ => FrontUrl,
    };

    internal string? Id { get; }
    internal string? Status { get; }
    internal int Revision { get; }
    internal string? ThumbUrl { get; }
    internal string? FrontUrl { get; }
    internal string? DiscUrl { get; }
    internal string? JewelUrl { get; }
    internal string? BackUrl { get; }
}