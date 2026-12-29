using PoEBot.Application.Models;
using PoEBot.Domain;
using PoEBot.Infrastructure.Persistence;

namespace PoEBot.Infrastructure.Tests;

public sealed class LotJourneyPersistenceTests
{
    private static readonly DateTimeOffset Baseline = DateTimeOffset.Parse("2026-01-03T10:00:00Z");

    [Fact]
    public async Task Query_Returns_One_Journey_Per_Lot_And_Profile_With_Latest_Travel_Action()
    {
        await using var db = await TempDatabase.CreateAsync();
        var profiles = new SqliteSearchProfileRepository(db.Factory);
        var polling = new SqlitePollingStore(db.Factory);
        var travel = new SqliteTravelActionStore(db.Factory);
        var firstProfile = TestData.Profile("Rings");
        var secondProfile = TestData.Profile("Other search", secondQuery: true);
        await profiles.AddAsync(firstProfile, CancellationToken.None);
        await profiles.AddAsync(secondProfile, CancellationToken.None);
        await polling.RecordBaselineAsync(
            firstProfile,
            [new ListingId("old-a")],
            Baseline,
            Baseline,
            CancellationToken.None);
        await polling.RecordBaselineAsync(
            secondProfile,
            [new ListingId("old-b")],
            Baseline,
            Baseline,
            CancellationToken.None);

        var offer = TestData.Offer("shared", Baseline.AddMinutes(1));
        var firstDecision = TestData.Decision(
            firstProfile,
            offer,
            DryRunOutcome.WouldPass,
            [],
            Baseline.AddMinutes(2));
        var secondDecision = TestData.Decision(
            secondProfile,
            offer,
            DryRunOutcome.Rejected,
            [DryRunRejectionReason.CurrencyNotAllowed],
            Baseline.AddMinutes(2));
        await polling.PersistListingAsync(
            firstProfile,
            offer,
            "{}",
            firstDecision,
            Baseline.AddMinutes(2),
            CancellationToken.None);
        await polling.PersistListingAsync(
            secondProfile,
            offer,
            "{}",
            secondDecision,
            Baseline.AddMinutes(2),
            CancellationToken.None);

        var journeys = new SqliteLotJourneyQueryRepository(db.Factory);
        var initial = await journeys.GetRecentAsync(
            LocalIdentity.LocalUserId,
            profileId: null,
            limit: 10,
            CancellationToken.None);
        Assert.Equal(2, initial.Count);
        var firstFacts = Assert.Single(initial, row => row.SearchProfileId == firstProfile.Id);
        var secondFacts = Assert.Single(initial, row => row.SearchProfileId == secondProfile.Id);
        Assert.Equal(DryRunOutcome.WouldPass, firstFacts.DryRunOutcome);
        Assert.Equal(DryRunOutcome.Rejected, secondFacts.DryRunOutcome);
        Assert.Equal([DryRunRejectionReason.CurrencyNotAllowed], secondFacts.DryRunReasons);
        Assert.Equal(0, firstFacts.TravelActionCount);
        Assert.Null(firstFacts.LatestTravel);

        var filtered = await journeys.GetRecentAsync(
            LocalIdentity.LocalUserId,
            firstProfile.Id,
            limit: 10,
            CancellationToken.None);
        Assert.Single(filtered);
        Assert.Equal(firstDecision.Id, Assert.Single(filtered).DecisionId);

        var firstAction = CreateAction(
            firstProfile,
            firstFacts.OfferListingId,
            firstFacts.DecisionId,
            firstFacts.Offer,
            Baseline.AddMinutes(3));
        await travel.AddAsync(firstAction, CancellationToken.None);
        firstAction.BeginPreparation(Baseline.AddMinutes(3).AddSeconds(1));
        firstAction.MarkInitialAttempt(Baseline.AddMinutes(3).AddSeconds(2));
        firstAction.Stop(TravelStopCode.OperatorStopped, Baseline.AddMinutes(3).AddSeconds(3));
        await travel.SaveAsync(firstAction, null, CancellationToken.None);

        var secondAction = CreateAction(
            firstProfile,
            firstFacts.OfferListingId,
            firstFacts.DecisionId,
            firstFacts.Offer,
            Baseline.AddMinutes(4));
        await travel.AddAsync(secondAction, CancellationToken.None);

        var withTravel = await journeys.GetRecentAsync(
            LocalIdentity.LocalUserId,
            profileId: null,
            limit: 10,
            CancellationToken.None);
        var firstWithTravel = Assert.Single(withTravel, row => row.SearchProfileId == firstProfile.Id);
        var secondWithTravel = Assert.Single(withTravel, row => row.SearchProfileId == secondProfile.Id);
        Assert.Equal(2, firstWithTravel.TravelActionCount);
        Assert.NotNull(firstWithTravel.LatestTravel);
        Assert.Equal(secondAction.Id, firstWithTravel.LatestTravel.Id);
        Assert.Equal(TravelActionStatus.Pending, firstWithTravel.LatestTravel.Status);
        Assert.Equal(0, secondWithTravel.TravelActionCount);
        Assert.Null(secondWithTravel.LatestTravel);

        Assert.Empty(await journeys.GetRecentAsync(
            UserId.New(),
            profileId: null,
            limit: 10,
            CancellationToken.None));
    }

    private static TravelAction CreateAction(
        SearchProfile profile,
        OfferListingId offerListingId,
        DryRunDecisionId decisionId,
        OfferSnapshot offer,
        DateTimeOffset createdAtUtc) =>
        TravelAction.Create(
            TravelActionId.New(),
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            offerListingId,
            profile.Id,
            decisionId,
            new TravelExpectation(
                offer.SourceId,
                offer.LeagueId,
                offer.ListingId,
                offer.ItemName,
                offer.BaseType,
                offer.Price!.Value,
                offer.GoldFee!.Value,
                offer.Seller,
                offer.IndexedAt),
            profile.QueryJson,
            createdAtUtc);
}
