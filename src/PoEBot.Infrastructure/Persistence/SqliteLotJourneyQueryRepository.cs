using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Infrastructure.Persistence;

public sealed class SqliteLotJourneyQueryRepository : ILotJourneyQueryRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IDbContextFactory<PoEBotDbContext> _contextFactory;

    public SqliteLotJourneyQueryRepository(IDbContextFactory<PoEBotDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<IReadOnlyList<LotJourneyFacts>> GetRecentAsync(
        UserId ownerId,
        SearchProfileId? profileId,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var query =
            from decision in context.DryRunDecisions.AsNoTracking()
            join offer in context.OfferListings.AsNoTracking() on decision.OfferListingId equals offer.Id
            join profile in context.SearchProfiles.AsNoTracking() on decision.SearchProfileId equals profile.Id
            where offer.OwnerId == ownerId.Value
            select new { Decision = decision, Offer = offer, Profile = profile };

        if (profileId is { } requestedProfileId)
        {
            query = query.Where(row => row.Decision.SearchProfileId == requestedProfileId.Value);
        }

        var rows = await query
            .OrderByDescending(row => row.Offer.FirstObservedAtUtc)
            .ThenByDescending(row => row.Decision.EvaluatedAtUtc)
            .ThenBy(row => row.Profile.Name)
            .Take(limit)
            .ToArrayAsync(cancellationToken);

        if (rows.Length == 0)
        {
            return [];
        }

        var offerIds = rows.Select(row => row.Offer.Id).Distinct().ToArray();
        var actions = await context.TravelActions.AsNoTracking()
            .Where(action => action.OwnerId == ownerId.Value && offerIds.Contains(action.OfferListingId))
            .Select(action => new
            {
                action.Id,
                action.OfferListingId,
                action.SearchProfileId,
                action.Status,
                action.StopCode,
                action.CreatedAtUtc,
                action.StartedAtUtc,
                action.InitialAttemptStartedAtUtc,
                action.InDemandObservedAtUtc,
                action.ContinueAttemptStartedAtUtc,
                action.TeleportAcceptedAtUtc,
                action.CompletedAtUtc,
            })
            .ToArrayAsync(cancellationToken);

        var actionsByJourney = actions
            .GroupBy(action => (action.OfferListingId, action.SearchProfileId))
            .ToDictionary(group => group.Key, group => group.ToArray());

        return rows.Select(row =>
        {
            actionsByJourney.TryGetValue(
                (row.Offer.Id, row.Decision.SearchProfileId),
                out var journeyActions);

            var latestAction = journeyActions?
                .OrderBy(action => action.CreatedAtUtc)
                .ThenBy(action => action.Id)
                .LastOrDefault();

            return new LotJourneyFacts(
                new OfferListingId(row.Offer.Id),
                new SearchProfileId(row.Decision.SearchProfileId),
                new DryRunDecisionId(row.Decision.Id),
                row.Profile.Name,
                ToSnapshot(row.Offer),
                row.Offer.FirstObservedAtUtc,
                row.Decision.Outcome,
                DeserializeReasons(row.Decision.ReasonsJson),
                row.Decision.EvaluatedAtUtc,
                latestAction is null
                    ? null
                    : new LotTravelSnapshot(
                        new TravelActionId(latestAction.Id),
                        latestAction.Status,
                        latestAction.StopCode,
                        latestAction.CreatedAtUtc,
                        latestAction.StartedAtUtc,
                        latestAction.InitialAttemptStartedAtUtc,
                        latestAction.InDemandObservedAtUtc,
                        latestAction.ContinueAttemptStartedAtUtc,
                        latestAction.TeleportAcceptedAtUtc,
                        latestAction.CompletedAtUtc),
                journeyActions?.Length ?? 0,
                TradeItemCharacteristicsParser.Parse(row.Offer.RawJson));
        }).ToArray();
    }

    private static OfferSnapshot ToSnapshot(OfferListingRecord record) =>
        new()
        {
            SourceId = new SourceId(record.SourceId),
            LeagueId = new LeagueId(record.LeagueId),
            ListingId = new ListingId(record.ListingId),
            ItemName = record.ItemName,
            BaseType = record.BaseType,
            Price = record.PriceAmount is not null && record.PriceCurrency is not null
                ? new Money(record.PriceAmount.Value, new CurrencyId(record.PriceCurrency))
                : null,
            GoldFee = record.GoldFee is not null ? new GoldAmount(record.GoldFee.Value) : null,
            Seller = record.Seller,
            Method = record.Method,
            IndexedAt = record.IndexedAtUtc,
            StashName = record.StashName,
        };

    private static IReadOnlyList<DryRunRejectionReason> DeserializeReasons(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<DryRunRejectionReason[]>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
