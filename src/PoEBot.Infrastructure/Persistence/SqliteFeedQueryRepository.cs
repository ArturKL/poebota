using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Infrastructure.Persistence;

public sealed class SqliteFeedQueryRepository : IFeedQueryRepository
{
    private readonly IDbContextFactory<PoEBotDbContext> _contextFactory;

    public SqliteFeedQueryRepository(IDbContextFactory<PoEBotDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<IReadOnlyList<FeedOffer>> GetFeedAsync(
        UserId ownerId,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var offers = await context.OfferListings.AsNoTracking()
            .Where(x => x.OwnerId == ownerId.Value)
            .OrderByDescending(x => x.FirstObservedAtUtc)
            .Take(limit)
            .Include(x => x.Decisions)
            .ThenInclude(x => x.SearchProfile)
            .ToArrayAsync(cancellationToken);

        return offers.Select(ToFeedOffer).ToArray();
    }

    public async Task<FeedOffer?> GetOfferAsync(
        UserId ownerId,
        OfferListingId offerListingId,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var offer = await context.OfferListings.AsNoTracking()
            .Where(x => x.OwnerId == ownerId.Value && x.Id == offerListingId.Value)
            .Include(x => x.Decisions)
            .ThenInclude(x => x.SearchProfile)
            .FirstOrDefaultAsync(cancellationToken);
        return offer is null ? null : ToFeedOffer(offer);
    }

    private static FeedOffer ToFeedOffer(OfferListingRecord record)
    {
        var snapshot = new OfferSnapshot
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

        var decisions = record.Decisions
            .OrderBy(x => x.SearchProfile?.Name ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(x => x.EvaluatedAtUtc)
            .Select(x => new FeedProfileDecision(
                new DryRunDecisionId(x.Id),
                new SearchProfileId(x.SearchProfileId),
                x.SearchProfile?.Name ?? "(удалённый профиль)",
                x.Outcome,
                DeserializeReasons(x.ReasonsJson),
                x.EvaluatedAtUtc))
            .ToArray();

        return new FeedOffer(new OfferListingId(record.Id), snapshot, record.FirstObservedAtUtc, decisions);
    }

    private static IReadOnlyList<DryRunRejectionReason> DeserializeReasons(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<DryRunRejectionReason[]>(
                       json,
                       new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })
                   ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
