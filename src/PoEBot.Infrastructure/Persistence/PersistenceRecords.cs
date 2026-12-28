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

public sealed class TravelActionRecord
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Guid AccountId { get; set; }
    public Guid OfferListingId { get; set; }
    public Guid SearchProfileId { get; set; }
    public Guid DecisionId { get; set; }
    public string QueryJson { get; set; } = "{}";
    public bool AllowReadOnlyHover { get; set; }

    public string ExpectedSourceId { get; set; } = string.Empty;
    public string ExpectedLeagueId { get; set; } = string.Empty;
    public string ExpectedListingId { get; set; } = string.Empty;
    public string? ExpectedItemName { get; set; }
    public string? ExpectedBaseType { get; set; }
    public decimal ExpectedPriceAmount { get; set; }
    public string ExpectedPriceCurrency { get; set; } = string.Empty;
    public long ExpectedGoldFee { get; set; }
    public string? ExpectedSeller { get; set; }
    public DateTimeOffset? ExpectedIndexedAtUtc { get; set; }

    public TravelActionStatus Status { get; set; }
    public TravelStopCode StopCode { get; set; }
    public TravelTeleportSource TeleportAcceptedBy { get; set; }
    public bool IsActive { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public DateTimeOffset? InitialAttemptStartedAtUtc { get; set; }
    public DateTimeOffset? InDemandObservedAtUtc { get; set; }
    public DateTimeOffset? ContinueAttemptStartedAtUtc { get; set; }
    public DateTimeOffset? TeleportAcceptedAtUtc { get; set; }
    public int Version { get; set; }
    public List<InDemandObservationRecord> Observations { get; set; } = [];
}

public sealed class InDemandObservationRecord
{
    public Guid Id { get; set; }
    public Guid TravelActionId { get; set; }
    public Guid OfferListingId { get; set; }
    public Guid OwnerId { get; set; }
    public Guid AccountId { get; set; }
    public DateTimeOffset ObservedAtUtc { get; set; }
    public InDemandObservationKind Kind { get; set; }
    public TravelActionRecord? TravelAction { get; set; }
}
