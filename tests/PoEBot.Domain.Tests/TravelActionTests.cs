using PoEBot.Domain;

namespace PoEBot.Domain.Tests;

public sealed class TravelActionTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-03T10:00:00Z");

    [Fact]
    public void New_Action_Is_Pending_And_Active()
    {
        var action = Create();

        Assert.Equal(TravelActionStatus.Pending, action.Status);
        Assert.True(action.IsActive);
        Assert.Null(action.InitialAttemptStartedAtUtc);
        Assert.Null(action.InDemandObservedAtUtc);
    }

    [Fact]
    public void InDemand_Requires_A_Preceding_Attempt_And_The_Continue_Can_Be_Attempted_Only_Once()
    {
        var action = Create();
        Assert.Throws<InvalidOperationException>(() => action.MarkInDemand(Now));

        action.BeginPreparation(Now);
        action.MarkInitialAttempt(Now);
        action.MarkInDemand(Now);
        action.MarkContinueAttempt(Now);

        Assert.Equal(TravelActionStatus.ContinueRequestInFlight, action.Status);
        Assert.Equal(Now, action.InDemandObservedAtUtc);
        Assert.Throws<InvalidOperationException>(() => action.MarkContinueAttempt(Now));
    }

    [Fact]
    public void Accepted_Teleport_Is_Recorded_With_Source_And_Can_Be_Verified_Without_Purchase()
    {
        var action = Create();
        action.BeginPreparation(Now);
        action.MarkInitialAttempt(Now);
        action.AcceptInitialTeleport(Now.AddSeconds(1));

        Assert.Equal(TravelTeleportSource.InitialRequest, action.TeleportAcceptedBy);
        Assert.Equal(TravelActionStatus.TeleportAccepted, action.Status);

        action.BeginVerification(Now.AddSeconds(2));
        action.MarkVerified(Now.AddSeconds(3));
        Assert.Equal(TravelActionStatus.Verified, action.Status);
        Assert.False(action.IsActive);
        Assert.Equal(Now.AddSeconds(3), action.CompletedAtUtc);
    }

    [Fact]
    public void Unknown_Is_Allowed_Only_For_An_In_Flight_Request()
    {
        var action = Create();
        Assert.Throws<InvalidOperationException>(() => action.MarkUnknown(TravelStopCode.Interrupted, Now));

        action.BeginPreparation(Now);
        action.MarkInitialAttempt(Now);
        action.MarkUnknown(TravelStopCode.OperationTimedOut, Now);

        Assert.Equal(TravelActionStatus.Unknown, action.Status);
        Assert.Equal(TravelStopCode.OperationTimedOut, action.StopCode);
        Assert.False(action.IsActive);
    }

    [Fact]
    public void Game_Verification_Requires_Merchant_Highlight_Item_Price_Currency_And_Fee()
    {
        var expected = Create().ExpectedOffer;
        var good = Observation();

        var result = TravelOfferComparer.VerifyGame(expected, good);
        Assert.Equal(TravelGameVerificationOutcome.Verified, result.Outcome);
        Assert.Equal(TravelStopCode.None, result.StopCode);

        Assert.Equal(
            TravelStopCode.PriceMismatch,
            TravelOfferComparer.VerifyGame(expected, good with { PriceAmount = 2 }).StopCode);
        Assert.Equal(
            TravelStopCode.FeeMismatch,
            TravelOfferComparer.VerifyGame(expected, good with { GoldFee = 1 }).StopCode);
        Assert.Equal(
            TravelStopCode.CurrencyMismatch,
            TravelOfferComparer.VerifyGame(expected, good with { CurrencyId = "divine" }).StopCode);
        Assert.Equal(
            TravelStopCode.MerchantNotDetected,
            TravelOfferComparer.VerifyGame(expected, good with { MerchantDetected = false }).StopCode);
        Assert.Equal(
            TravelStopCode.ItemMismatch,
            TravelOfferComparer.VerifyGame(expected, good with { BaseType = "Other base" }).StopCode);
    }

    [Fact]
    public void Fresh_Listing_Must_Match_Every_Expected_Field()
    {
        var expected = Create().ExpectedOffer;
        var fresh = new OfferSnapshot
        {
            SourceId = expected.SourceId,
            LeagueId = expected.LeagueId,
            ListingId = expected.ListingId,
            ItemName = expected.ItemName,
            BaseType = expected.BaseType,
            Price = expected.Price,
            GoldFee = expected.GoldFee,
            Seller = expected.Seller,
        };

        Assert.Null(TravelOfferComparer.CompareFresh(expected, fresh));
        Assert.Equal(
            TravelStopCode.OfferChanged,
            TravelOfferComparer.CompareFresh(expected, fresh with { Seller = "someone#else" }));
        Assert.Equal(
            TravelStopCode.PriceMismatch,
            TravelOfferComparer.CompareFresh(
                expected,
                fresh with { Price = new Money(4, expected.Price.Currency) }));
    }

    private static TravelAction Create() =>
        TravelAction.Create(
            TravelActionId.New(),
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            OfferListingId.New(),
            SearchProfileId.New(),
            DryRunDecisionId.New(),
            new TravelExpectation(
                new SourceId("pathofexile2"),
                new LeagueId("Standard"),
                new ListingId("listing-1"),
                "Test Item",
                "Test Base",
                new Money(3, new CurrencyId("greater-exalted-orb")),
                new GoldAmount(500),
                "seller#1",
                DateTimeOffset.Parse("2026-01-03T09:00:00Z")),
            """{"status":{"option":"securable"}}""",
            Now);

    private static GameOfferObservation Observation() =>
        new(
            MerchantDetected: true,
            PurpleHighlightDetected: true,
            ItemName: "Test Item",
            BaseType: "Test Base",
            PriceAmount: 3,
            CurrencyId: "greater-exalted-orb",
            GoldFee: 500);
}
