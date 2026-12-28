namespace PoEBot.Domain;

public readonly record struct UserId(Guid Value)
{
    public static UserId New() => new(Guid.NewGuid());
}

public readonly record struct GameAccountId(Guid Value)
{
    public static GameAccountId New() => new(Guid.NewGuid());
}

public readonly record struct SearchProfileId(Guid Value)
{
    public static SearchProfileId New() => new(Guid.NewGuid());
}

public readonly record struct OfferListingId(Guid Value)
{
    public static OfferListingId New() => new(Guid.NewGuid());
}

public readonly record struct DryRunDecisionId(Guid Value)
{
    public static DryRunDecisionId New() => new(Guid.NewGuid());
}

public readonly record struct TravelActionId(Guid Value)
{
    public static TravelActionId New() => new(Guid.NewGuid());
}

public readonly record struct InDemandObservationId(Guid Value)
{
    public static InDemandObservationId New() => new(Guid.NewGuid());
}

public readonly record struct SourceId
{
    public string Value { get; }

    public SourceId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Source id is required.", nameof(value));
        }

        Value = value.Trim();
    }

    public override string ToString() => Value;
}

public readonly record struct LeagueId
{
    public string Value { get; }

    public LeagueId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("League id is required.", nameof(value));
        }

        Value = value.Trim();
    }

    public override string ToString() => Value;
}

public readonly record struct ListingId
{
    public string Value { get; }

    public ListingId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Listing id is required.", nameof(value));
        }

        Value = value.Trim();
    }

    public override string ToString() => Value;
}

public readonly record struct ListingKey(SourceId SourceId, LeagueId LeagueId, ListingId ListingId);

public static class LocalIdentity
{
    public static readonly UserId LocalUserId = new(Guid.Parse("00000000-0000-0000-0000-000000000001"));
    public static readonly GameAccountId LocalGameAccountId = new(Guid.Parse("00000000-0000-0000-0000-000000000002"));
}
