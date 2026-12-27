using Microsoft.EntityFrameworkCore;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;
using PoEBot.Infrastructure.Persistence;

namespace PoEBot.Infrastructure.Tests;

public sealed class PersistenceTests
{
    private static readonly DateTimeOffset Baseline = DateTimeOffset.Parse("2026-01-02T10:00:00Z");

    [Fact]
    public async Task Profile_RoundTrips_And_Detects_Equivalent_Query()
    {
        await using var db = await TempDatabase.CreateAsync();
        var repository = new SqliteSearchProfileRepository(db.Factory);
        var profile = TestData.Profile("  Rings  ");

        await repository.AddAsync(profile, CancellationToken.None);

        var loaded = await repository.GetAsync(profile.Id, CancellationToken.None);
        Assert.NotNull(loaded);
        Assert.Equal("Rings", loaded.Name);
        Assert.Equal(profile.QueryJson, loaded.QueryJson);
        Assert.True(await repository.ExistsEquivalentAsync(
            LocalIdentity.LocalUserId,
            TestData.Source,
            TestData.League,
            profile.QueryJson,
            CancellationToken.None));
        Assert.False(await repository.ExistsEquivalentAsync(
            UserId.New(),
            TestData.Source,
            TestData.League,
            profile.QueryJson,
            CancellationToken.None));

        var disabled = new SearchProfile(
            profile.Id,
            profile.OwnerId,
            profile.AccountId,
            "Renamed",
            profile.SourceId,
            profile.LeagueId,
            profile.SourceUrl,
            profile.QueryJson,
            profile.IsInstantBuyoutOnly,
            new AcquisitionPolicy(new CurrencyId("divine"), 2, 50),
            enabled: false,
            TimeSpan.FromSeconds(30),
            profile.CreatedAtUtc);
        await repository.UpdateAsync(disabled, CancellationToken.None);

        var reloaded = await repository.GetAsync(profile.Id, CancellationToken.None);
        Assert.NotNull(reloaded);
        Assert.False(reloaded.Enabled);
        Assert.Equal("divine", reloaded.Policy.AllowedCurrency.Value);
        Assert.Equal(30, reloaded.PollInterval.TotalSeconds);
    }

    [Fact]
    public async Task Baseline_Is_Persisted_And_Seen_Ids_Are_Not_Repeated()
    {
        await using var db = await TempDatabase.CreateAsync();
        var profiles = new SqliteSearchProfileRepository(db.Factory);
        var store = new SqlitePollingStore(db.Factory);
        var profile = TestData.Profile();
        await profiles.AddAsync(profile, CancellationToken.None);

        await store.RecordBaselineAsync(
            profile,
            [new ListingId("a"), new ListingId("b")],
            Baseline,
            Baseline.AddSeconds(1),
            CancellationToken.None);

        var state = await store.GetStateAsync(profile.Id, CancellationToken.None);
        Assert.True(state.BaselineEstablished);
        Assert.Equal(Baseline, state.BaselineCutoffUtc);
        Assert.Equal(Baseline.AddSeconds(1), state.LastSuccessAtUtc);

        var seen = await store.GetSeenListingIdsAsync(
            profile.Id,
            [new ListingId("a"), new ListingId("c")],
            CancellationToken.None);
        Assert.Equal([new ListingId("a")], seen.ToArray());

        await store.RecordFailureAsync(profile.Id, Baseline.AddMinutes(1), "boom", CancellationToken.None);
        var failed = await store.GetStateAsync(profile.Id, CancellationToken.None);
        Assert.True(failed.BaselineEstablished);
        Assert.Equal("boom", failed.LastError);
        Assert.Equal(Baseline.AddSeconds(1), failed.LastSuccessAtUtc);

        await store.RecordSuccessAsync(
            profile.Id,
            Baseline.AddMinutes(2),
            Baseline.AddMinutes(2).AddSeconds(1),
            newListings: 2,
            warning: "partial",
            CancellationToken.None);
        var recovered = await store.GetStateAsync(profile.Id, CancellationToken.None);
        Assert.Null(recovered.LastError);
        Assert.Equal("partial", recovered.LastWarning);
        Assert.Equal(2, recovered.LastNewListings);
    }

    [Fact]
    public async Task Same_Lot_From_Two_Profiles_Is_One_Feed_Card_With_Two_Decisions()
    {
        await using var db = await TempDatabase.CreateAsync();
        var profiles = new SqliteSearchProfileRepository(db.Factory);
        var store = new SqlitePollingStore(db.Factory);
        var firstProfile = TestData.Profile("Rings");
        var secondProfile = TestData.Profile("Other search", secondQuery: true, currency: "divine");
        await profiles.AddAsync(firstProfile, CancellationToken.None);
        await profiles.AddAsync(secondProfile, CancellationToken.None);
        await store.RecordBaselineAsync(firstProfile, [new ListingId("old-a")], Baseline, Baseline, CancellationToken.None);
        await store.RecordBaselineAsync(secondProfile, [new ListingId("old-b")], Baseline, Baseline, CancellationToken.None);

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

        await store.PersistListingAsync(
            firstProfile,
            offer,
            """{"first":true}""",
            firstDecision,
            Baseline.AddMinutes(2),
            CancellationToken.None);
        await store.PersistListingAsync(
            secondProfile,
            offer,
            """{"second":true}""",
            secondDecision,
            Baseline.AddMinutes(2),
            CancellationToken.None);

        var restarted = new SqliteFeedQueryRepository(db.NewFactoryForSameFile());
        var feed = await restarted.GetFeedAsync(LocalIdentity.LocalUserId, 50, CancellationToken.None);
        var card = Assert.Single(feed);
        Assert.Equal("shared", card.Offer.ListingId.Value);
        Assert.Equal(2, card.Decisions.Count);
        Assert.Contains(card.Decisions, d => d.ProfileName == "Rings" && d.Outcome == DryRunOutcome.WouldPass);
        Assert.Contains(
            card.Decisions,
            d => d.ProfileName == "Other search" &&
                 d.Outcome == DryRunOutcome.Rejected &&
                 d.Reasons.SequenceEqual([DryRunRejectionReason.CurrencyNotAllowed]));

        var token = TestContext.Current.CancellationToken;
        await using var context = await db.Factory.CreateDbContextAsync(token);
        Assert.Equal(1, await context.OfferListings.CountAsync(token));
        Assert.Equal(2, await context.DryRunDecisions.CountAsync(token));
    }

    [Fact]
    public async Task Persisting_The_Same_Decision_Twice_Is_Idempotent()
    {
        await using var db = await TempDatabase.CreateAsync();
        var profiles = new SqliteSearchProfileRepository(db.Factory);
        var store = new SqlitePollingStore(db.Factory);
        var profile = TestData.Profile();
        await profiles.AddAsync(profile, CancellationToken.None);
        await store.RecordBaselineAsync(profile, [], Baseline, Baseline, CancellationToken.None);
        var offer = TestData.Offer("same", Baseline.AddMinutes(1));
        var decision = TestData.Decision(profile, offer, DryRunOutcome.WouldPass, [], Baseline.AddMinutes(2));

        await store.PersistListingAsync(profile, offer, "{}", decision, Baseline.AddMinutes(2), CancellationToken.None);
        await store.PersistListingAsync(profile, offer, "{}", decision, Baseline.AddMinutes(2), CancellationToken.None);

        var token = TestContext.Current.CancellationToken;
        await using var context = await db.Factory.CreateDbContextAsync(token);
        Assert.Equal(1, await context.OfferListings.CountAsync(token));
        Assert.Equal(1, await context.DryRunDecisions.CountAsync(token));
        Assert.Equal(1, await context.ProfileSeenListings.CountAsync(x => x.ListingId == "same", token));
    }

    [Fact]
    public async Task Deleting_Profile_Removes_Its_State_Seen_Rows_Decisions_And_Orphan_Offers()
    {
        await using var db = await TempDatabase.CreateAsync();
        var profiles = new SqliteSearchProfileRepository(db.Factory);
        var store = new SqlitePollingStore(db.Factory);
        var feed = new SqliteFeedQueryRepository(db.Factory);
        var profile = TestData.Profile();
        await profiles.AddAsync(profile, CancellationToken.None);
        await store.RecordBaselineAsync(profile, [new ListingId("old")], Baseline, Baseline, CancellationToken.None);
        var offer = TestData.Offer("new", Baseline.AddMinutes(1));
        var decision = TestData.Decision(profile, offer, DryRunOutcome.WouldPass, [], Baseline.AddMinutes(2));
        await store.PersistListingAsync(profile, offer, "{}", decision, Baseline.AddMinutes(2), CancellationToken.None);

        await profiles.DeleteAsync(profile.Id, LocalIdentity.LocalUserId, CancellationToken.None);

        Assert.Null(await profiles.GetAsync(profile.Id, CancellationToken.None));
        Assert.Empty(await feed.GetFeedAsync(LocalIdentity.LocalUserId, 50, CancellationToken.None));
        var token = TestContext.Current.CancellationToken;
        await using var context = await db.Factory.CreateDbContextAsync(token);
        Assert.Equal(0, await context.SearchProfiles.CountAsync(token));
        Assert.Equal(0, await context.SearchPollingStates.CountAsync(token));
        Assert.Equal(0, await context.ProfileSeenListings.CountAsync(token));
        Assert.Equal(0, await context.DryRunDecisions.CountAsync(token));
        Assert.Equal(0, await context.OfferListings.CountAsync(token));
    }
}
