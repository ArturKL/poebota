namespace PoEBot.Domain;

public sealed record OfferSnapshot
{
    public required SourceId SourceId { get; init; }
    public required LeagueId LeagueId { get; init; }
    public required ListingId ListingId { get; init; }
    public string? ItemName { get; init; }
    public string? BaseType { get; init; }
    public Money? Price { get; init; }
    public GoldAmount? GoldFee { get; init; }
    public string? Seller { get; init; }
    public string? Method { get; init; }
    public DateTimeOffset? IndexedAt { get; init; }
    public string? StashName { get; init; }

    public ListingKey Key => new(SourceId, LeagueId, ListingId);
}
