using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Infrastructure.Persistence;

public sealed class SqlitePollingStore : IPollingStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IDbContextFactory<PoEBotDbContext> _contextFactory;

    public SqlitePollingStore(IDbContextFactory<PoEBotDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<PollingStateView> GetStateAsync(
        SearchProfileId id,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var state = await context.SearchPollingStates.AsNoTracking()
            .FirstOrDefaultAsync(x => x.SearchProfileId == id.Value, cancellationToken);
        return state is null ? PollingStateView.Empty(id) : ToView(state);
    }

    public async Task<IReadOnlyDictionary<SearchProfileId, PollingStateView>> GetStatesAsync(
        UserId ownerId,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var states = await (
                from state in context.SearchPollingStates.AsNoTracking()
                join profile in context.SearchProfiles.AsNoTracking() on state.SearchProfileId equals profile.Id
                where profile.OwnerId == ownerId.Value
                select state)
            .ToArrayAsync(cancellationToken);

        return states.ToDictionary(
            state => new SearchProfileId(state.SearchProfileId),
            ToView);
    }

    public async Task<IReadOnlySet<ListingId>> GetSeenListingIdsAsync(
        SearchProfileId id,
        IReadOnlyCollection<ListingId> candidates,
        CancellationToken cancellationToken)
    {
        if (candidates.Count == 0)
        {
            return new HashSet<ListingId>();
        }

        var candidateValues = candidates.Select(x => x.Value).Distinct().ToArray();
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var seen = await context.ProfileSeenListings.AsNoTracking()
            .Where(x => x.SearchProfileId == id.Value && candidateValues.Contains(x.ListingId))
            .Select(x => x.ListingId)
            .ToArrayAsync(cancellationToken);
        return seen.Select(x => new ListingId(x)).ToHashSet();
    }

    public async Task RecordBaselineAsync(
        SearchProfile profile,
        IReadOnlyCollection<ListingId> listingIds,
        DateTimeOffset baselineCutoffUtc,
        DateTimeOffset completedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var state = await context.SearchPollingStates
            .FirstOrDefaultAsync(x => x.SearchProfileId == profile.Id.Value, cancellationToken)
            ?? throw new InvalidOperationException("Polling state does not exist for the profile.");

        foreach (var listingId in listingIds.Distinct())
        {
            var seen = await context.ProfileSeenListings.FindAsync([profile.Id.Value, listingId.Value], cancellationToken);
            if (seen is null)
            {
                context.ProfileSeenListings.Add(new ProfileSeenListingRecord
                {
                    SearchProfileId = profile.Id.Value,
                    ListingId = listingId.Value,
                    IsBaseline = true,
                    SeenAtUtc = completedAtUtc,
                });
            }
        }

        state.BaselineEstablished = true;
        state.BaselineCutoffUtc = baselineCutoffUtc;
        state.LastAttemptAtUtc = baselineCutoffUtc;
        state.LastSuccessAtUtc = completedAtUtc;
        state.LastError = null;
        state.LastWarning = null;
        state.LastNewListings = 0;

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task PersistListingAsync(
        SearchProfile profile,
        OfferSnapshot offer,
        string rawJson,
        DryRunDecision decision,
        DateTimeOffset observedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var listing = await context.OfferListings.FirstOrDefaultAsync(
            x => x.OwnerId == profile.OwnerId.Value &&
                 x.SourceId == offer.SourceId.Value &&
                 x.LeagueId == offer.LeagueId.Value &&
                 x.ListingId == offer.ListingId.Value,
            cancellationToken);

        if (listing is null)
        {
            listing = new OfferListingRecord
            {
                Id = OfferListingId.New().Value,
                OwnerId = profile.OwnerId.Value,
                SourceId = offer.SourceId.Value,
                LeagueId = offer.LeagueId.Value,
                ListingId = offer.ListingId.Value,
                ItemName = offer.ItemName,
                BaseType = offer.BaseType,
                PriceAmount = offer.Price?.Amount,
                PriceCurrency = offer.Price?.Currency.Value,
                GoldFee = offer.GoldFee?.Value,
                Seller = offer.Seller,
                Method = offer.Method,
                IndexedAtUtc = offer.IndexedAt,
                StashName = offer.StashName,
                RawJson = rawJson,
                FirstObservedAtUtc = observedAtUtc,
            };
            context.OfferListings.Add(listing);
            await context.SaveChangesAsync(cancellationToken);
        }

        var decisionRecord = await context.DryRunDecisions.AnyAsync(
            x => x.OfferListingId == listing.Id && x.SearchProfileId == profile.Id.Value,
            cancellationToken);
        if (!decisionRecord)
        {
            context.DryRunDecisions.Add(new DryRunDecisionRecord
            {
                Id = decision.Id.Value,
                OfferListingId = listing.Id,
                SearchProfileId = profile.Id.Value,
                PolicyCurrency = decision.Policy.AllowedCurrency.Value,
                PolicyMaxPrice = decision.Policy.MaxPrice.Amount,
                PolicyMaxGoldFee = decision.Policy.MaxGoldFee.Value,
                Outcome = decision.Outcome,
                ReasonsJson = JsonSerializer.Serialize(decision.Reasons, JsonOptions),
                EvaluatedAtUtc = decision.EvaluatedAtUtc,
            });
        }

        var seen = await context.ProfileSeenListings.FindAsync(
            [profile.Id.Value, offer.ListingId.Value],
            cancellationToken);
        if (seen is null)
        {
            context.ProfileSeenListings.Add(new ProfileSeenListingRecord
            {
                SearchProfileId = profile.Id.Value,
                ListingId = offer.ListingId.Value,
                IsBaseline = false,
                SeenAtUtc = observedAtUtc,
            });
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RecordSuccessAsync(
        SearchProfileId id,
        DateTimeOffset attemptedAtUtc,
        DateTimeOffset completedAtUtc,
        int newListings,
        string? warning,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var state = await context.SearchPollingStates
            .FirstOrDefaultAsync(x => x.SearchProfileId == id.Value, cancellationToken)
            ?? throw new InvalidOperationException("Polling state does not exist for the profile.");

        state.LastAttemptAtUtc = attemptedAtUtc;
        state.LastSuccessAtUtc = completedAtUtc;
        state.LastNewListings = newListings;
        state.LastError = null;
        state.LastWarning = warning;
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RecordFailureAsync(
        SearchProfileId id,
        DateTimeOffset attemptedAtUtc,
        string error,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var state = await context.SearchPollingStates
            .FirstOrDefaultAsync(x => x.SearchProfileId == id.Value, cancellationToken)
            ?? throw new InvalidOperationException("Polling state does not exist for the profile.");

        state.LastAttemptAtUtc = attemptedAtUtc;
        state.LastError = error;
        await context.SaveChangesAsync(cancellationToken);
    }

    private static PollingStateView ToView(SearchPollingStateRecord state) =>
        new(
            new SearchProfileId(state.SearchProfileId),
            state.BaselineEstablished,
            state.BaselineCutoffUtc,
            state.LastAttemptAtUtc,
            state.LastSuccessAtUtc,
            state.LastError,
            state.LastWarning,
            state.LastNewListings);
}
