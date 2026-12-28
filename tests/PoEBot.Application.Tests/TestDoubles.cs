using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Application.Tests;

internal sealed class FixedTimeProvider : TimeProvider
{
    public FixedTimeProvider(DateTimeOffset utcNow) => UtcNow = utcNow;

    public DateTimeOffset UtcNow { get; set; }

    public override DateTimeOffset GetUtcNow() => UtcNow;
}

internal sealed class FakeLinkImporter : ITradeLinkImporter
{
    public TradeLinkImportResult Result { get; set; } =
        TradeLinkImportResult.Failure(TradeLinkImportError.InvalidUrl);

    public string? LastUrl { get; private set; }

    public TradeLinkImportResult Import(string url)
    {
        LastUrl = url;
        return Result;
    }
}

internal sealed class FakeSearchProfileRepository : ISearchProfileRepository
{
    private readonly Dictionary<SearchProfileId, SearchProfile> _profiles = [];

    public Task AddAsync(SearchProfile profile, CancellationToken cancellationToken)
    {
        _profiles.Add(profile.Id, profile);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(SearchProfile profile, CancellationToken cancellationToken)
    {
        _profiles[profile.Id] = profile;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(SearchProfileId id, UserId ownerId, CancellationToken cancellationToken)
    {
        if (_profiles.TryGetValue(id, out var profile) && profile.OwnerId == ownerId)
        {
            _profiles.Remove(id);
        }

        return Task.CompletedTask;
    }

    public Task<SearchProfile?> GetAsync(SearchProfileId id, CancellationToken cancellationToken) =>
        Task.FromResult(_profiles.TryGetValue(id, out var profile) ? profile : null);

    public Task<IReadOnlyList<SearchProfile>> ListAsync(UserId ownerId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SearchProfile>>(
            _profiles.Values.Where(profile => profile.OwnerId == ownerId).OrderBy(profile => profile.CreatedAtUtc).ToArray());

    public Task<bool> ExistsEquivalentAsync(
        UserId ownerId,
        SourceId sourceId,
        LeagueId leagueId,
        string queryJson,
        CancellationToken cancellationToken) =>
        Task.FromResult(_profiles.Values.Any(profile =>
            profile.OwnerId == ownerId &&
            profile.SourceId == sourceId &&
            profile.LeagueId == leagueId &&
            string.Equals(profile.QueryJson, queryJson, StringComparison.Ordinal)));

    public void Seed(SearchProfile profile) => _profiles[profile.Id] = profile;
}

internal sealed class FakePollingStore : IPollingStore
{
    private readonly Dictionary<SearchProfileId, PollingStateView> _states = [];
    private readonly Dictionary<SearchProfileId, HashSet<ListingId>> _seen = [];

    public List<(SearchProfileId ProfileId, IReadOnlyCollection<ListingId> Ids, DateTimeOffset Cutoff)> Baselines { get; } = [];
    public List<(OfferSnapshot Offer, DryRunDecision Decision, string RawJson)> Persisted { get; } = [];
    public List<(SearchProfileId Id, DateTimeOffset AttemptedAt, DateTimeOffset CompletedAt, int NewListings, string? Warning)> Successes { get; } = [];
    public List<(SearchProfileId Id, DateTimeOffset AttemptedAt, string Error)> Failures { get; } = [];

    public Task<PollingStateView> GetStateAsync(SearchProfileId id, CancellationToken cancellationToken) =>
        Task.FromResult(_states.TryGetValue(id, out var state) ? state : PollingStateView.Empty(id));

    public Task<IReadOnlyDictionary<SearchProfileId, PollingStateView>> GetStatesAsync(
        UserId ownerId,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<SearchProfileId, PollingStateView>>(_states);

    public Task<IReadOnlySet<ListingId>> GetSeenListingIdsAsync(
        SearchProfileId id,
        IReadOnlyCollection<ListingId> candidates,
        CancellationToken cancellationToken)
    {
        var known = _seen.TryGetValue(id, out var seen) ? seen : [];
        return Task.FromResult<IReadOnlySet<ListingId>>(candidates.Where(known.Contains).ToHashSet());
    }

    public void EstablishBaseline(SearchProfileId profileId, DateTimeOffset cutoff, params ListingId[] ids)
    {
        _states[profileId] = new PollingStateView(profileId, true, cutoff, cutoff, cutoff, null, null, 0);
        _seen[profileId] = ids.ToHashSet();
    }

    public Task RecordBaselineAsync(
        SearchProfile profile,
        IReadOnlyCollection<ListingId> listingIds,
        DateTimeOffset baselineCutoffUtc,
        DateTimeOffset completedAtUtc,
        CancellationToken cancellationToken)
    {
        Baselines.Add((profile.Id, listingIds, baselineCutoffUtc));
        _states[profile.Id] = new PollingStateView(
            profile.Id,
            true,
            baselineCutoffUtc,
            baselineCutoffUtc,
            completedAtUtc,
            null,
            null,
            0);
        _seen[profile.Id] = listingIds.ToHashSet();
        return Task.CompletedTask;
    }

    public Task PersistListingAsync(
        SearchProfile profile,
        OfferSnapshot offer,
        string rawJson,
        DryRunDecision decision,
        DateTimeOffset observedAtUtc,
        CancellationToken cancellationToken)
    {
        Persisted.Add((offer, decision, rawJson));
        _seen.TryAdd(profile.Id, []);
        _seen[profile.Id].Add(offer.ListingId);
        return Task.CompletedTask;
    }

    public Task RecordSuccessAsync(
        SearchProfileId id,
        DateTimeOffset attemptedAtUtc,
        DateTimeOffset completedAtUtc,
        int newListings,
        string? warning,
        CancellationToken cancellationToken)
    {
        Successes.Add((id, attemptedAtUtc, completedAtUtc, newListings, warning));
        var previous = _states.TryGetValue(id, out var state) ? state : PollingStateView.Empty(id);
        _states[id] = previous with
        {
            LastAttemptAtUtc = attemptedAtUtc,
            LastSuccessAtUtc = completedAtUtc,
            LastError = null,
            LastWarning = warning,
            LastNewListings = newListings,
        };
        return Task.CompletedTask;
    }

    public Task RecordFailureAsync(
        SearchProfileId id,
        DateTimeOffset attemptedAtUtc,
        string error,
        CancellationToken cancellationToken)
    {
        Failures.Add((id, attemptedAtUtc, error));
        var previous = _states.TryGetValue(id, out var state) ? state : PollingStateView.Empty(id);
        _states[id] = previous with
        {
            LastAttemptAtUtc = attemptedAtUtc,
            LastError = error,
        };
        return Task.CompletedTask;
    }
}

internal sealed class FakeTradeReadClient : ITradeReadClient
{
    public Func<TradeSearchRequest, TradeSearchResult> Search { get; set; } =
        _ => throw new InvalidOperationException("Search was not configured.");

    public Func<TradeFetchRequest, IReadOnlyList<TradeFetchedListing>> Fetch { get; set; } =
        _ => throw new InvalidOperationException("Fetch was not configured.");

    public int SearchCalls { get; private set; }
    public int FetchCalls { get; private set; }
    public TradeSearchRequest? LastSearchRequest { get; private set; }
    public TradeFetchRequest? LastFetchRequest { get; private set; }

    public Task<TradeSearchResult> SearchAsync(TradeSearchRequest request, CancellationToken cancellationToken)
    {
        SearchCalls++;
        LastSearchRequest = request;
        return Task.FromResult(Search(request));
    }

    public Task<IReadOnlyList<TradeFetchedListing>> FetchAsync(
        TradeFetchRequest request,
        CancellationToken cancellationToken)
    {
        FetchCalls++;
        LastFetchRequest = request;
        return Task.FromResult(Fetch(request));
    }
}

internal static class TestData
{
    public static readonly SourceId Source = new("pathofexile2");
    public static readonly LeagueId League = new("Standard");
    public const string QueryJson = """{"filters":{"trade_filters":{"filters":{"fee":{"max":100000}}}},"status":{"option":"securable"}}""";

    public static SearchProfile Profile(
        SearchProfileId? id = null,
        bool enabled = true,
        bool instantBuyoutOnly = true,
        string queryJson = QueryJson,
        decimal maxPrice = 5,
        long maxGoldFee = 1000) =>
        new(
            id ?? SearchProfileId.New(),
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            "Rings",
            Source,
            League,
            "https://pathofexile2.com/trade/search/poe2/Standard/state",
            queryJson,
            instantBuyoutOnly,
            new AcquisitionPolicy(new CurrencyId("greater-exalted-orb"), maxPrice, maxGoldFee),
            enabled,
            TimeSpan.FromSeconds(15),
            DateTimeOffset.Parse("2026-01-01T00:00:00Z"));

    public static OfferSnapshot Offer(
        SearchProfile profile,
        ListingId listingId,
        DateTimeOffset? indexedAt,
        decimal amount = 3,
        string currency = "greater-exalted-orb",
        long fee = 500) =>
        new()
        {
            SourceId = profile.SourceId,
            LeagueId = profile.LeagueId,
            ListingId = listingId,
            ItemName = "Test item",
            BaseType = "Test base",
            Price = new Money(amount, new CurrencyId(currency)),
            GoldFee = new GoldAmount(fee),
            IndexedAt = indexedAt,
            Seller = "seller",
            Method = "psapi",
        };
}
