using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Infrastructure.Persistence;

public sealed class SqliteTravelActionStore : ITravelActionStore
{
    private readonly IDbContextFactory<PoEBotDbContext> _contextFactory;

    public SqliteTravelActionStore(IDbContextFactory<PoEBotDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task AddAsync(TravelAction action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        context.TravelActions.Add(ToRecord(action));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            throw new DuplicateTravelActionException();
        }
    }

    public async Task<TravelAction?> GetAsync(
        TravelActionId id,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var record = await context.TravelActions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id.Value, cancellationToken);
        return record is null ? null : ToDomain(record);
    }

    public async Task<TravelAction?> GetActiveAsync(
        UserId ownerId,
        GameAccountId accountId,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var record = await context.TravelActions.AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.OwnerId == ownerId.Value && x.AccountId == accountId.Value && x.IsActive,
                cancellationToken);
        return record is null ? null : ToDomain(record);
    }

    public async Task<TravelAction?> GetNextPendingAsync(
        UserId ownerId,
        GameAccountId accountId,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var record = await context.TravelActions.AsNoTracking()
            .Where(x => x.OwnerId == ownerId.Value &&
                        x.AccountId == accountId.Value &&
                        x.Status == TravelActionStatus.Pending)
            .OrderBy(x => x.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
        return record is null ? null : ToDomain(record);
    }

    public async Task<IReadOnlyList<TravelAction>> ListIncompleteAsync(
        UserId ownerId,
        GameAccountId accountId,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var records = await context.TravelActions.AsNoTracking()
            .Where(x => x.OwnerId == ownerId.Value &&
                        x.AccountId == accountId.Value &&
                        x.IsActive)
            .OrderBy(x => x.CreatedAtUtc)
            .ToArrayAsync(cancellationToken);
        return records.Select(ToDomain).ToArray();
    }

    public async Task<IReadOnlyList<TravelAction>> ListRecentAsync(
        UserId ownerId,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var records = await context.TravelActions.AsNoTracking()
            .Where(x => x.OwnerId == ownerId.Value)
            .OrderByDescending(x => x.CreatedAtUtc)
            .Take(limit)
            .ToArrayAsync(cancellationToken);
        return records.Select(ToDomain).ToArray();
    }

    public async Task SaveAsync(
        TravelAction action,
        InDemandObservation? observation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var record = await context.TravelActions
            .FirstOrDefaultAsync(x => x.Id == action.Id.Value, cancellationToken)
            ?? throw new InvalidOperationException("Travel action does not exist.");

        Apply(action, record);
        record.Version++;
        context.TravelActions.Update(record);

        if (observation is not null)
        {
            var exists = await context.InDemandObservations.AnyAsync(
                x => x.Id == observation.Id.Value,
                cancellationToken);
            if (!exists)
            {
                context.InDemandObservations.Add(new InDemandObservationRecord
                {
                    Id = observation.Id.Value,
                    TravelActionId = observation.TravelActionId.Value,
                    OfferListingId = observation.OfferListingId.Value,
                    OwnerId = observation.OwnerId.Value,
                    AccountId = observation.AccountId.Value,
                    ObservedAtUtc = observation.ObservedAtUtc,
                    Kind = observation.Kind,
                });
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static TravelActionRecord ToRecord(TravelAction action) =>
        Apply(action, new TravelActionRecord
        {
            Id = action.Id.Value,
            QueryJson = action.QueryJson,
            CreatedAtUtc = action.CreatedAtUtc,
        });

    private static TravelActionRecord Apply(TravelAction action, TravelActionRecord record)
    {
        record.OwnerId = action.OwnerId.Value;
        record.AccountId = action.AccountId.Value;
        record.OfferListingId = action.OfferListingId.Value;
        record.SearchProfileId = action.SearchProfileId.Value;
        record.DecisionId = action.DecisionId.Value;
        record.AllowReadOnlyHover = action.AllowReadOnlyHover;
        record.ExpectedSourceId = action.ExpectedOffer.SourceId.Value;
        record.ExpectedLeagueId = action.ExpectedOffer.LeagueId.Value;
        record.ExpectedListingId = action.ExpectedOffer.ListingId.Value;
        record.ExpectedItemName = action.ExpectedOffer.ItemName;
        record.ExpectedBaseType = action.ExpectedOffer.BaseType;
        record.ExpectedPriceAmount = action.ExpectedOffer.Price.Amount;
        record.ExpectedPriceCurrency = action.ExpectedOffer.Price.Currency.Value;
        record.ExpectedGoldFee = action.ExpectedOffer.GoldFee.Value;
        record.ExpectedSeller = action.ExpectedOffer.Seller;
        record.ExpectedIndexedAtUtc = action.ExpectedOffer.IndexedAt;
        record.Status = action.Status;
        record.StopCode = action.StopCode;
        record.TeleportAcceptedBy = action.TeleportAcceptedBy;
        record.IsActive = action.IsActive;
        record.StartedAtUtc = action.StartedAtUtc;
        record.CompletedAtUtc = action.CompletedAtUtc;
        record.InitialAttemptStartedAtUtc = action.InitialAttemptStartedAtUtc;
        record.InDemandObservedAtUtc = action.InDemandObservedAtUtc;
        record.ContinueAttemptStartedAtUtc = action.ContinueAttemptStartedAtUtc;
        record.TeleportAcceptedAtUtc = action.TeleportAcceptedAtUtc;
        return record;
    }

    private static TravelAction ToDomain(TravelActionRecord record)
    {
        var expected = new TravelExpectation(
            new SourceId(record.ExpectedSourceId),
            new LeagueId(record.ExpectedLeagueId),
            new ListingId(record.ExpectedListingId),
            record.ExpectedItemName,
            record.ExpectedBaseType,
            new Money(record.ExpectedPriceAmount, new CurrencyId(record.ExpectedPriceCurrency)),
            new GoldAmount(record.ExpectedGoldFee),
            record.ExpectedSeller,
            record.ExpectedIndexedAtUtc);

        return TravelAction.Restore(
            new TravelActionId(record.Id),
            new UserId(record.OwnerId),
            new GameAccountId(record.AccountId),
            new OfferListingId(record.OfferListingId),
            new SearchProfileId(record.SearchProfileId),
            new DryRunDecisionId(record.DecisionId),
            expected,
            record.QueryJson,
            record.AllowReadOnlyHover,
            record.Status,
            record.StopCode,
            record.TeleportAcceptedBy,
            record.CreatedAtUtc,
            record.StartedAtUtc,
            record.CompletedAtUtc,
            record.InitialAttemptStartedAtUtc,
            record.InDemandObservedAtUtc,
            record.ContinueAttemptStartedAtUtc,
            record.TeleportAcceptedAtUtc);
    }
}
