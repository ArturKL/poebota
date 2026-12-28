using Microsoft.EntityFrameworkCore;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Infrastructure.Persistence;

public sealed class SqliteSearchProfileRepository : ISearchProfileRepository
{
    private readonly IDbContextFactory<PoEBotDbContext> _contextFactory;

    public SqliteSearchProfileRepository(IDbContextFactory<PoEBotDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task AddAsync(SearchProfile profile, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var record = ToRecord(profile);
        record.PollingState = new SearchPollingStateRecord { SearchProfileId = record.Id };
        context.SearchProfiles.Add(record);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(SearchProfile profile, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var record = await context.SearchProfiles.FirstOrDefaultAsync(x => x.Id == profile.Id.Value, cancellationToken)
            ?? throw new InvalidOperationException("Search profile does not exist.");

        record.Name = profile.Name;
        record.PolicyCurrency = profile.Policy.AllowedCurrency.Value;
        record.PolicyMaxPrice = profile.Policy.MaxPrice.Amount;
        record.PolicyMaxGoldFee = profile.Policy.MaxGoldFee.Value;
        record.Enabled = profile.Enabled;
        record.PollIntervalSeconds = checked((int)profile.PollInterval.TotalSeconds);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(SearchProfileId id, UserId ownerId, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var record = await context.SearchProfiles
            .FirstOrDefaultAsync(x => x.Id == id.Value && x.OwnerId == ownerId.Value, cancellationToken);
        if (record is null)
        {
            return;
        }

        context.SearchProfiles.Remove(record);
        await context.SaveChangesAsync(cancellationToken);

        // SQLite foreign keys removed decisions for the profile. Listings without decisions are no longer visible or needed.
        await context.OfferListings
            .Where(listing => !listing.Decisions.Any())
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<SearchProfile?> GetAsync(SearchProfileId id, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var record = await context.SearchProfiles.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id.Value, cancellationToken);
        return record is null ? null : ToDomain(record);
    }

    public async Task<IReadOnlyList<SearchProfile>> ListAsync(UserId ownerId, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var records = await context.SearchProfiles.AsNoTracking()
            .Where(x => x.OwnerId == ownerId.Value)
            .OrderBy(x => x.CreatedAtUtc)
            .ThenBy(x => x.Name)
            .ToArrayAsync(cancellationToken);
        return records.Select(ToDomain).ToArray();
    }

    public async Task<bool> ExistsEquivalentAsync(
        UserId ownerId,
        SourceId sourceId,
        LeagueId leagueId,
        string queryJson,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.SearchProfiles.AnyAsync(
            x => x.OwnerId == ownerId.Value &&
                 x.SourceId == sourceId.Value &&
                 x.LeagueId == leagueId.Value &&
                 x.QueryJson == queryJson,
            cancellationToken);
    }

    private static SearchProfileRecord ToRecord(SearchProfile profile) =>
        new()
        {
            Id = profile.Id.Value,
            OwnerId = profile.OwnerId.Value,
            AccountId = profile.AccountId.Value,
            Name = profile.Name,
            SourceId = profile.SourceId.Value,
            LeagueId = profile.LeagueId.Value,
            SourceUrl = profile.SourceUrl,
            QueryJson = profile.QueryJson,
            IsInstantBuyoutOnly = profile.IsInstantBuyoutOnly,
            PolicyCurrency = profile.Policy.AllowedCurrency.Value,
            PolicyMaxPrice = profile.Policy.MaxPrice.Amount,
            PolicyMaxGoldFee = profile.Policy.MaxGoldFee.Value,
            Enabled = profile.Enabled,
            PollIntervalSeconds = checked((int)profile.PollInterval.TotalSeconds),
            CreatedAtUtc = profile.CreatedAtUtc,
        };

    private static SearchProfile ToDomain(SearchProfileRecord record) =>
        new(
            new SearchProfileId(record.Id),
            new UserId(record.OwnerId),
            new GameAccountId(record.AccountId),
            record.Name,
            new SourceId(record.SourceId),
            new LeagueId(record.LeagueId),
            record.SourceUrl,
            record.QueryJson,
            record.IsInstantBuyoutOnly,
            new AcquisitionPolicy(
                new CurrencyId(record.PolicyCurrency),
                record.PolicyMaxPrice,
                record.PolicyMaxGoldFee),
            record.Enabled,
            TimeSpan.FromSeconds(record.PollIntervalSeconds),
            record.CreatedAtUtc);
}
