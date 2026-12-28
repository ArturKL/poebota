using PoEBot.Domain;

namespace PoEBot.Infrastructure.Persistence;

public sealed class SearchProfileRecord
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Guid AccountId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public string LeagueId { get; set; } = string.Empty;
    public string SourceUrl { get; set; } = string.Empty;
    public string QueryJson { get; set; } = string.Empty;
    public bool IsInstantBuyoutOnly { get; set; }
    public string PolicyCurrency { get; set; } = string.Empty;
    public decimal PolicyMaxPrice { get; set; }
    public long PolicyMaxGoldFee { get; set; }
    public bool Enabled { get; set; }
    public int PollIntervalSeconds { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public SearchPollingStateRecord? PollingState { get; set; }
}

public sealed class SearchPollingStateRecord
{
    public Guid SearchProfileId { get; set; }
    public bool BaselineEstablished { get; set; }
    public DateTimeOffset? BaselineCutoffUtc { get; set; }
    public DateTimeOffset? LastAttemptAtUtc { get; set; }
    public DateTimeOffset? LastSuccessAtUtc { get; set; }
    public string? LastError { get; set; }
    public string? LastWarning { get; set; }
    public int LastNewListings { get; set; }
    public SearchProfileRecord? SearchProfile { get; set; }
}

public sealed class ProfileSeenListingRecord
{
    public Guid SearchProfileId { get; set; }
    public string ListingId { get; set; } = string.Empty;
    public bool IsBaseline { get; set; }
    public DateTimeOffset SeenAtUtc { get; set; }
    public SearchProfileRecord? SearchProfile { get; set; }
}

public sealed class OfferListingRecord
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public string SourceId { get; set; } = string.Empty;
    public string LeagueId { get; set; } = string.Empty;
    public string ListingId { get; set; } = string.Empty;
    public string? ItemName { get; set; }
    public string? BaseType { get; set; }
    public decimal? PriceAmount { get; set; }
    public string? PriceCurrency { get; set; }
    public long? GoldFee { get; set; }
    public string? Seller { get; set; }
    public string? Method { get; set; }
    public DateTimeOffset? IndexedAtUtc { get; set; }
    public string? StashName { get; set; }
    public string RawJson { get; set; } = "{}";
    public DateTimeOffset FirstObservedAtUtc { get; set; }
    public List<DryRunDecisionRecord> Decisions { get; set; } = [];
}

public sealed class DryRunDecisionRecord
{
    public Guid Id { get; set; }
    public Guid OfferListingId { get; set; }
    public Guid SearchProfileId { get; set; }
    public string PolicyCurrency { get; set; } = string.Empty;
    public decimal PolicyMaxPrice { get; set; }
    public long PolicyMaxGoldFee { get; set; }
    public DryRunOutcome Outcome { get; set; }
    public string ReasonsJson { get; set; } = "[]";
    public DateTimeOffset EvaluatedAtUtc { get; set; }
    public OfferListingRecord? OfferListing { get; set; }
    public SearchProfileRecord? SearchProfile { get; set; }
}
