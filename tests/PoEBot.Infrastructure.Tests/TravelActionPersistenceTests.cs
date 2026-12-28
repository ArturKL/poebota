using Microsoft.EntityFrameworkCore;
using PoEBot.Application.Ports;
using PoEBot.Domain;
using PoEBot.Infrastructure.Persistence;

namespace PoEBot.Infrastructure.Tests;

public sealed class TravelActionPersistenceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-03T10:00:00Z");

    [Fact]
    public async Task Action_RoundTrips_With_Expected_Snapshot_And_Unique_Active_Per_Account()
    {
        await using var db = await TempDatabase.CreateAsync();
        var store = new SqliteTravelActionStore(db.Factory);
        var action = CreateAction();
        await store.AddAsync(action, CancellationToken.None);

        var loaded = await store.GetAsync(action.Id, CancellationToken.None);
        Assert.NotNull(loaded);
        Assert.Equal(action.ExpectedOffer, loaded.ExpectedOffer);
        Assert.Equal(action.QueryJson, loaded.QueryJson);
        Assert.Equal(TravelActionStatus.Pending, loaded.Status);
        var active = await store.GetActiveAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None);
        Assert.NotNull(active);
        Assert.Equal(loaded.Id, active.Id);

        await Assert.ThrowsAsync<DuplicateTravelActionException>(() =>
            store.AddAsync(CreateAction(), CancellationToken.None));

        loaded.Stop(TravelStopCode.OperatorStopped, Now);
        await store.SaveAsync(loaded, null, CancellationToken.None);
        await store.AddAsync(CreateAction(), CancellationToken.None);
        Assert.Single(await store.ListIncompleteAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            CancellationToken.None));
    }

    [Fact]
    public async Task InDemand_Marker_And_Observation_Are_Persisted()
    {
        await using var db = await TempDatabase.CreateAsync();
        var store = new SqliteTravelActionStore(db.Factory);
        var action = CreateAction();
        await store.AddAsync(action, CancellationToken.None);
        action.BeginPreparation(Now);
        action.MarkInitialAttempt(Now);
        action.MarkInDemand(Now.AddSeconds(1));
        var observation = new InDemandObservation(
            InDemandObservationId.New(),
            action.Id,
            action.OfferListingId,
            action.OwnerId,
            action.AccountId,
            Now.AddSeconds(1),
            InDemandObservationKind.InitialRequest);

        await store.SaveAsync(action, observation, CancellationToken.None);

        var loaded = await store.GetAsync(action.Id, CancellationToken.None);
        Assert.NotNull(loaded);
        Assert.Equal(TravelActionStatus.InDemand, loaded.Status);
        Assert.Equal(Now.AddSeconds(1), loaded.InDemandObservedAtUtc);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = await db.Factory.CreateDbContextAsync(cancellationToken);
        var persisted = await context.InDemandObservations.SingleAsync(cancellationToken);
        Assert.Equal(observation.Id.Value, persisted.Id);
        Assert.Equal(InDemandObservationKind.InitialRequest, persisted.Kind);
        Assert.Equal(observation.OfferListingId.Value, persisted.OfferListingId);
    }

    [Fact]
    public void Persistence_Records_Do_Not_Expose_Cookie_Or_Token_Fields()
    {
        var forbidden = new[] { "cookie", "token", "secret", "hideout" };
        var properties = typeof(TravelActionRecord).GetProperties()
            .Concat(typeof(InDemandObservationRecord).GetProperties())
            .Select(property => property.Name)
            .ToArray();

        foreach (var property in properties)
        {
            Assert.DoesNotContain(forbidden, part => property.Contains(part, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static TravelAction CreateAction() =>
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
                Now),
            """{"status":{"option":"securable"}}""",
            Now);
}
