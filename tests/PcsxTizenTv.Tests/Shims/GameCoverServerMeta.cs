namespace PcsxTizenTv;

/// <summary>Test shim — keep in sync with <see cref="GameCoverServerMeta"/>.</summary>
internal readonly struct GameCoverServerMeta
{
    internal static readonly GameCoverServerMeta None = default;

    internal string? Id { get; init; }
    internal string? Status { get; init; }
    internal int Revision { get; init; }
}