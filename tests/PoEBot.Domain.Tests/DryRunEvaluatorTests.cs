using PoEBot.Domain;

namespace PoEBot.Domain.Tests;

public sealed class DryRunEvaluatorTests
{
    private static readonly DateTimeOffset Baseline = DateTimeOffset.Parse("2026-01-01T12:00:00Z");
    private static readonly CurrencyId Exalted = new("greater-exalted-orb");
    private static readonly LeagueId League = new("Standard");
    private static readonly SourceId Source = new("pathofexile2");

    [Fact]
    public void Passes_When_All_Known_Rules_Match()
    {
        var result = DryRunEvaluator.Evaluate(Profile(), Offer(price: new Money(3, Exalted), fee: new GoldAmount(1000)), Baseline);

        Assert.Equal(DryRunOutcome.WouldPass, result.Outcome);
        Assert.Empty(result.Reasons);
    }

    [Fact]
    public void Rejects_Wrong_Currency_Without_Comparing_Price()
    {
        var result = DryRunEvaluator.Evaluate(
            Profile(),
            Offer(price: new Money(100, new CurrencyId("divine")), fee: new GoldAmount(100)),
            Baseline);

        Assert.Equal(DryRunOutcome.Rejected, result.Outcome);
        Assert.Equal([DryRunRejectionReason.CurrencyNotAllowed], result.Reasons);
    }

    [Fact]
    public void Rejects_Price_Above_Maximum()
    {
        var result = DryRunEvaluator.Evaluate(
            Profile(),
            Offer(price: new Money(5.01m, Exalted), fee: new GoldAmount(100)),
            Baseline);

        Assert.Equal([DryRunRejectionReason.PriceAboveMaximum], result.Reasons);
    }

    [Fact]
    public void Rejects_Missing_Price_And_Fee_As_Unknown_Not_Zero()
    {
        var result = DryRunEvaluator.Evaluate(Profile(), Offer(price: null, fee: null), Baseline);

        Assert.Equal(DryRunOutcome.Rejected, result.Outcome);
        Assert.Equal([DryRunRejectionReason.PriceMissing, DryRunRejectionReason.GoldFeeMissing], result.Reasons);
    }

    [Fact]
    public void Zero_Fee_Present_Is_Known_And_Can_Pass()
    {
        var result = DryRunEvaluator.Evaluate(Profile(), Offer(new Money(1, Exalted), new GoldAmount(0)), Baseline);

        Assert.Equal(DryRunOutcome.WouldPass, result.Outcome);
    }

    [Fact]
    public void Rejects_Fee_Above_Maximum()
    {
        var result = DryRunEvaluator.Evaluate(Profile(), Offer(new Money(1, Exalted), new GoldAmount(1001)), Baseline);

        Assert.Equal([DryRunRejectionReason.GoldFeeAboveMaximum], result.Reasons);
    }

    [Fact]
    public void Rejects_Missing_Or_Stale_Indexed_Time()
    {
        var missing = Offer(new Money(1, Exalted), new GoldAmount(1));
        missing = missing with { IndexedAt = null };
        var stale = Offer(new Money(1, Exalted), new GoldAmount(1)) with { IndexedAt = Baseline };

        Assert.Equal(
            [DryRunRejectionReason.ListingIndexedAtMissing],
            DryRunEvaluator.Evaluate(Profile(), missing, Baseline).Reasons);
        Assert.Equal(
            [DryRunRejectionReason.ListingPredatesBaseline],
            DryRunEvaluator.Evaluate(Profile(), stale, Baseline).Reasons);
    }

    [Fact]
    public void Rejects_Profile_That_Is_Not_Instant_Buyout_Only()
    {
        var result = DryRunEvaluator.Evaluate(
            Profile(instantBuyoutOnly: false),
            Offer(new Money(1, Exalted), new GoldAmount(1)),
            Baseline);

        Assert.Equal([DryRunRejectionReason.NotInstantBuyoutOnly], result.Reasons);
    }

    [Fact]
    public void Collects_All_Reasons_In_Stable_Order()
    {
        var result = DryRunEvaluator.Evaluate(
            Profile(instantBuyoutOnly: false),
            Offer(price: null, fee: null),
            Baseline);

        Assert.Equal(
            [
                DryRunRejectionReason.NotInstantBuyoutOnly,
                DryRunRejectionReason.PriceMissing,
                DryRunRejectionReason.GoldFeeMissing,
            ],
            result.Reasons);
    }

    private static SearchProfile Profile(bool instantBuyoutOnly = true) =>
        new(
            SearchProfileId.New(),
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            "Test",
            Source,
            League,
            "https://pathofexile2.com/trade/search/poe2/Standard/abc",
            """{"status":{"option":"securable"}}""",
            instantBuyoutOnly,
            new AcquisitionPolicy(Exalted, 5, 1000),
            enabled: true,
            TimeSpan.FromSeconds(15),
            DateTimeOffset.Parse("2026-01-01T00:00:00Z"));

    private static OfferSnapshot Offer(Money? price, GoldAmount? fee) =>
        new()
        {
            SourceId = Source,
            LeagueId = League,
            ListingId = new ListingId("listing-1"),
            ItemName = "Test item",
            BaseType = "Test base",
            Price = price,
            GoldFee = fee,
            IndexedAt = Baseline.AddMinutes(1),
        };
}
