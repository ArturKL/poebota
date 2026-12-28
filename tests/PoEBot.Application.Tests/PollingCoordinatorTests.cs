using Microsoft.Extensions.Logging.Abstractions;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Application.Services;
using PoEBot.Domain;

namespace PoEBot.Application.Tests;

public sealed class PollingCoordinatorTests
{
    private static readonly DateTimeOffset Baseline = DateTimeOffset.Parse("2026-01-02T10:00:00Z");

    [Fact]
    public async Task First_Sync_Records_Baseline_Without_Fetching_Details()
    {
        var profile = TestData.Profile();
        var repository = Seeded(profile);
        var store = new FakePollingStore();
        var first = new ListingId("first");
        var second = new ListingId("second");
        var trade = new FakeTradeReadClient
        {
            Search = _ => new TradeSearchResult("state-1", [first, second], 100),
        };
        var coordinator = Coordinator(repository, store, trade);

        var summary = await coordinator.SyncProfileAsync(profile.Id, CancellationToken.None);

        Assert.Equal(PollingSyncKind.Baseline, summary.Kind);
        Assert.Equal(0, trade.FetchCalls);
        var baseline = Assert.Single(store.Baselines);
        Assert.Equal(Baseline, baseline.Cutoff);
        Assert.Equal([first, second], baseline.Ids);
        var state = await store.GetStateAsync(profile.Id, CancellationToken.None);
        Assert.True(state.BaselineEstablished);
        Assert.Equal(Baseline, state.BaselineCutoffUtc);
        Assert.Empty(store.Persisted);
    }

    [Fact]
    public async Task Second_Sync_Fetches_Only_New_Listings_And_Persists_DryRun_Decision()
    {
        var profile = TestData.Profile();
        var old = new ListingId("old");
        var fresh = new ListingId("fresh");
        var repository = Seeded(profile);
        var store = new FakePollingStore();
        store.EstablishBaseline(profile.Id, Baseline, old);
        var time = new FixedTimeProvider(Baseline.AddMinutes(5));
        var offer = TestData.Offer(profile, fresh, Baseline.AddMinutes(4));
        var trade = new FakeTradeReadClient
        {
            Search = _ => new TradeSearchResult("state-2", [fresh, old], 100),
            Fetch = request =>
            {
                Assert.Equal([fresh], request.ListingIds);
                return [new TradeFetchedListing(fresh, offer, """{"raw":true}""", null)];
            },
        };
        var coordinator = Coordinator(repository, store, trade, time);

        var summary = await coordinator.SyncProfileAsync(profile.Id, CancellationToken.None);

        Assert.Equal(PollingSyncKind.Success, summary.Kind);
        Assert.Equal(1, summary.NewListings);
        Assert.Equal(0, summary.FailedFetches);
        var persisted = Assert.Single(store.Persisted);
        Assert.Equal(offer, persisted.Offer);
        Assert.Equal("""{"raw":true}""", persisted.RawJson);
        Assert.Equal(DryRunOutcome.WouldPass, persisted.Decision.Outcome);
        Assert.Empty(persisted.Decision.Reasons);
        var success = Assert.Single(store.Successes);
        Assert.Equal(1, success.NewListings);
        Assert.Null(success.Warning);
    }

    [Fact]
    public async Task Existing_Listing_Is_Not_Fetched_Again()
    {
        var profile = TestData.Profile();
        var known = new ListingId("known");
        var store = new FakePollingStore();
        store.EstablishBaseline(profile.Id, Baseline, known);
        var trade = new FakeTradeReadClient
        {
            Search = _ => new TradeSearchResult("state", [known], 100),
        };

        var summary = await Coordinator(Seeded(profile), store, trade)
            .SyncProfileAsync(profile.Id, CancellationToken.None);

        Assert.Equal(PollingSyncKind.Success, summary.Kind);
        Assert.Equal(0, summary.NewListings);
        Assert.Equal(0, trade.FetchCalls);
        Assert.Empty(store.Persisted);
    }

    [Fact]
    public async Task Listing_Indexed_Before_Baseline_Is_Rejected_And_Marked_Seen()
    {
        var profile = TestData.Profile();
        var newId = new ListingId("resurfaced-old-lot");
        var store = new FakePollingStore();
        store.EstablishBaseline(profile.Id, Baseline, new ListingId("other"));
        var offer = TestData.Offer(profile, newId, Baseline.AddSeconds(-1));
        var trade = new FakeTradeReadClient
        {
            Search = _ => new TradeSearchResult("state", [newId], 100),
            Fetch = _ => [new TradeFetchedListing(newId, offer, "{}", null)],
        };

        var summary = await Coordinator(Seeded(profile), store, trade)
            .SyncProfileAsync(profile.Id, CancellationToken.None);

        Assert.Equal(PollingSyncKind.Success, summary.Kind);
        var persisted = Assert.Single(store.Persisted);
        Assert.Equal(DryRunOutcome.Rejected, persisted.Decision.Outcome);
        Assert.Equal([DryRunRejectionReason.ListingPredatesBaseline], persisted.Decision.Reasons);
        var seen = await store.GetSeenListingIdsAsync(profile.Id, [newId], CancellationToken.None);
        Assert.Contains(newId, seen);
    }

    [Fact]
    public async Task Partial_Fetch_Failure_Saves_Successes_And_Retries_Failures_Later()
    {
        var profile = TestData.Profile();
        var good = new ListingId("good");
        var bad = new ListingId("bad");
        var store = new FakePollingStore();
        store.EstablishBaseline(profile.Id, Baseline, new ListingId("old"));
        var goodOffer = TestData.Offer(profile, good, Baseline.AddMinutes(3));
        var trade = new FakeTradeReadClient
        {
            Search = _ => new TradeSearchResult("state", [bad, good], 100),
            Fetch = _ =>
            [
                new TradeFetchedListing(good, goodOffer, "{}", null),
                new TradeFetchedListing(bad, null, null, "not returned"),
            ],
        };

        var summary = await Coordinator(Seeded(profile), store, trade)
            .SyncProfileAsync(profile.Id, CancellationToken.None);

        Assert.Equal(PollingSyncKind.Success, summary.Kind);
        Assert.Equal(1, summary.NewListings);
        Assert.Equal(1, summary.FailedFetches);
        Assert.Contains("1 из 2", summary.Warning);
        Assert.Contains("not returned", summary.Warning);
        Assert.Equal(good, Assert.Single(store.Persisted).Offer.ListingId);
        var seen = await store.GetSeenListingIdsAsync(profile.Id, [bad, good], CancellationToken.None);
        Assert.Contains(good, seen);
        Assert.DoesNotContain(bad, seen);
    }

    [Fact]
    public async Task Trade_Failure_Records_Status_And_Does_Not_Create_Baseline()
    {
        var profile = TestData.Profile();
        var store = new FakePollingStore();
        var trade = new FakeTradeReadClient
        {
            Search = _ => throw new TradeClientException("HTTP 429: слишком много запросов.", 429, true),
        };

        var summary = await Coordinator(Seeded(profile), store, trade)
            .SyncProfileAsync(profile.Id, CancellationToken.None);

        Assert.Equal(PollingSyncKind.Failed, summary.Kind);
        Assert.Contains("429", summary.Error);
        Assert.Empty(store.Baselines);
        var failure = Assert.Single(store.Failures);
        Assert.Contains("429", failure.Error);
        var state = await store.GetStateAsync(profile.Id, CancellationToken.None);
        Assert.False(state.BaselineEstablished);
        Assert.Equal(Baseline, state.LastAttemptAtUtc);
    }

    [Fact]
    public async Task Disabled_Profile_Is_Skipped()
    {
        var profile = TestData.Profile(enabled: false);
        var trade = new FakeTradeReadClient();

        var summary = await Coordinator(Seeded(profile), new FakePollingStore(), trade)
            .SyncProfileAsync(profile.Id, CancellationToken.None);

        Assert.Equal(PollingSyncKind.Skipped, summary.Kind);
        Assert.Equal(0, trade.SearchCalls);
    }

    [Fact]
    public async Task Missing_Profile_Returns_NotFound()
    {
        var trade = new FakeTradeReadClient();
        var summary = await Coordinator(new FakeSearchProfileRepository(), new FakePollingStore(), trade)
            .SyncProfileAsync(SearchProfileId.New(), CancellationToken.None);

        Assert.Equal(PollingSyncKind.NotFound, summary.Kind);
        Assert.Equal(0, trade.SearchCalls);
    }

    private static FakeSearchProfileRepository Seeded(SearchProfile profile)
    {
        var repository = new FakeSearchProfileRepository();
        repository.Seed(profile);
        return repository;
    }

    private static PollingCoordinator Coordinator(
        FakeSearchProfileRepository repository,
        FakePollingStore store,
        FakeTradeReadClient trade,
        FixedTimeProvider? time = null) =>
        new(
            repository,
            store,
            trade,
            time ?? new FixedTimeProvider(Baseline),
            NullLogger<PollingCoordinator>.Instance);
}
