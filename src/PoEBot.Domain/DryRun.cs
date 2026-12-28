namespace PoEBot.Domain;

public enum DryRunOutcome
{
    WouldPass,
    Rejected,
}

public enum DryRunRejectionReason
{
    NotInstantBuyoutOnly,
    ListingIndexedAtMissing,
    ListingPredatesBaseline,
    PriceMissing,
    CurrencyNotAllowed,
    PriceAboveMaximum,
    GoldFeeMissing,
    GoldFeeAboveMaximum,
}

public sealed record DryRunResult(DryRunOutcome Outcome, IReadOnlyList<DryRunRejectionReason> Reasons);

public static class DryRunEvaluator
{
    public static DryRunResult Evaluate(
        SearchProfile profile,
        OfferSnapshot offer,
        DateTimeOffset baselineCutoffUtc)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(offer);

        var reasons = new List<DryRunRejectionReason>();

        if (!profile.IsInstantBuyoutOnly)
        {
            reasons.Add(DryRunRejectionReason.NotInstantBuyoutOnly);
        }

        if (offer.IndexedAt is null)
        {
            reasons.Add(DryRunRejectionReason.ListingIndexedAtMissing);
        }
        else if (offer.IndexedAt.Value <= baselineCutoffUtc)
        {
            reasons.Add(DryRunRejectionReason.ListingPredatesBaseline);
        }

        if (offer.Price is null)
        {
            reasons.Add(DryRunRejectionReason.PriceMissing);
        }
        else if (offer.Price.Value.Currency != profile.Policy.AllowedCurrency)
        {
            reasons.Add(DryRunRejectionReason.CurrencyNotAllowed);
        }
        else if (offer.Price.Value.IsGreaterThan(profile.Policy.MaxPrice))
        {
            reasons.Add(DryRunRejectionReason.PriceAboveMaximum);
        }

        if (offer.GoldFee is null)
        {
            reasons.Add(DryRunRejectionReason.GoldFeeMissing);
        }
        else if (offer.GoldFee.Value.Value > profile.Policy.MaxGoldFee.Value)
        {
            reasons.Add(DryRunRejectionReason.GoldFeeAboveMaximum);
        }

        var outcome = reasons.Count == 0 ? DryRunOutcome.WouldPass : DryRunOutcome.Rejected;
        return new DryRunResult(outcome, reasons);
    }
}

public sealed record DryRunDecision
{
    public DryRunDecisionId Id { get; }
    public SearchProfileId SearchProfileId { get; }
    public ListingKey ListingKey { get; }
    public AcquisitionPolicy Policy { get; }
    public DryRunOutcome Outcome { get; }
    public IReadOnlyList<DryRunRejectionReason> Reasons { get; }
    public DateTimeOffset EvaluatedAtUtc { get; }

    public DryRunDecision(
        DryRunDecisionId id,
        SearchProfileId searchProfileId,
        ListingKey listingKey,
        AcquisitionPolicy policy,
        DryRunOutcome outcome,
        IReadOnlyList<DryRunRejectionReason> reasons,
        DateTimeOffset evaluatedAtUtc)
    {
        Id = id;
        SearchProfileId = searchProfileId;
        ListingKey = listingKey;
        Policy = policy;
        Outcome = outcome;
        Reasons = reasons.ToArray();
        EvaluatedAtUtc = evaluatedAtUtc;
    }
}
