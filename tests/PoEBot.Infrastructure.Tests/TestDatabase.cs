using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PoEBot.Application.Ports;
using PoEBot.Domain;
using PoEBot.Infrastructure.Persistence;

namespace PoEBot.Infrastructure.Tests;

internal sealed class TestDbContextFactory : IDbContextFactory<PoEBotDbContext>
{
    private readonly DbContextOptions<PoEBotDbContext> _options;

    public TestDbContextFactory(string databasePath)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString();
        _options = new DbContextOptionsBuilder<PoEBotDbContext>()
            .UseSqlite(connectionString)
            .Options;
    }

    public PoEBotDbContext CreateDbContext() => new(_options);
}

internal sealed class TempDatabase : IAsyncDisposable
{
    private readonly string _path;

    private TempDatabase(string path)
    {
        _path = path;
        Factory = new TestDbContextFactory(path);
    }

    public IDbContextFactory<PoEBotDbContext> Factory { get; }

    public static async Task<TempDatabase> CreateAsync()
    {
        var directory = System.IO.Path.Combine(AppContext.BaseDirectory, "test-data");
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, $"poebota-tests-{Guid.NewGuid():N}.db");
        var database = new TempDatabase(path);
        await DatabaseInitializer.MigrateAsync(database.Factory);
        return database;
    }

    public IDbContextFactory<PoEBotDbContext> NewFactoryForSameFile() => new TestDbContextFactory(_path);

    public ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Best-effort cleanup of temp files.
            }
        }

        return ValueTask.CompletedTask;
    }
}

internal static class TestData
{
    public static readonly SourceId Source = new("pathofexile2");
    public static readonly LeagueId League = new("Standard");
    private const string QueryA = """{"status":{"option":"securable"}}""";
    private const string QueryB = """{"filters":{"trade_filters":{"filters":{"fee":{"max":1000}}}},"status":{"option":"securable"}}""";

    public static SearchProfile Profile(
        string name = "Rings",
        SearchProfileId? id = null,
        bool enabled = true,
        string currency = "greater-exalted-orb",
        decimal maxPrice = 5,
        long maxFee = 1000,
        bool secondQuery = false) =>
        new(
            id ?? SearchProfileId.New(),
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            name,
            Source,
            League,
            "https://pathofexile2.com/trade/search/poe2/Standard/state",
            secondQuery ? QueryB : QueryA,
            true,
            new AcquisitionPolicy(new CurrencyId(currency), maxPrice, maxFee),
            enabled,
            TimeSpan.FromSeconds(15),
            DateTimeOffset.Parse("2026-01-01T00:00:00Z"));

    public static OfferSnapshot Offer(
        string listingId,
        DateTimeOffset indexedAt,
        string currency = "greater-exalted-orb",
        decimal amount = 3,
        long fee = 500) =>
        new()
        {
            SourceId = Source,
            LeagueId = League,
            ListingId = new ListingId(listingId),
            ItemName = "Test item",
            BaseType = "Test base",
            Price = new Money(amount, new CurrencyId(currency)),
            GoldFee = new GoldAmount(fee),
            IndexedAt = indexedAt,
            Seller = "seller#1",
            Method = "psapi",
            StashName = "stash",
        };

    public static DryRunDecision Decision(
        SearchProfile profile,
        OfferSnapshot offer,
        DryRunOutcome outcome,
        IReadOnlyList<DryRunRejectionReason> reasons,
        DateTimeOffset evaluatedAt) =>
        new(
            DryRunDecisionId.New(),
            profile.Id,
            offer.Key,
            profile.Policy,
            outcome,
            reasons,
            evaluatedAt);
}
