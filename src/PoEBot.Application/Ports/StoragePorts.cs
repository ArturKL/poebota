using PoEBot.Application.Models;
using PoEBot.Domain;

namespace PoEBot.Application.Ports;

public interface ISearchProfileRepository
{
    Task AddAsync(SearchProfile profile, CancellationToken cancellationToken);

    Task UpdateAsync(SearchProfile profile, CancellationToken cancellationToken);

    Task DeleteAsync(SearchProfileId id, UserId ownerId, CancellationToken cancellationToken);

    Task<SearchProfile?> GetAsync(SearchProfileId id, CancellationToken cancellationToken);

    Task<IReadOnlyList<SearchProfile>> ListAsync(UserId ownerId, CancellationToken cancellationToken);

    Task<bool> ExistsEquivalentAsync(
        UserId ownerId,
        SourceId sourceId,
        LeagueId leagueId,
        string queryJson,
        CancellationToken cancellationToken);
}

public sealed record PollingStateView(
    SearchProfileId SearchProfileId,
    bool BaselineEstablished,
    DateTimeOffset? BaselineCutoffUtc,
    DateTimeOffset? LastAttemptAtUtc,
    DateTimeOffset? LastSuccessAtUtc,
    string? LastError,
    string? LastWarning,
    int LastNewListings)
{
    public static PollingStateView Empty(SearchProfileId searchProfileId) =>
        new(searchProfileId, false, null, null, null, null, null, 0);
}

public interface IPollingStore
{
    Task<PollingStateView> GetStateAsync(SearchProfileId id, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<SearchProfileId, PollingStateView>> GetStatesAsync(
        UserId ownerId,
        CancellationToken cancellationToken);

    Task<IReadOnlySet<ListingId>> GetSeenListingIdsAsync(
        SearchProfileId id,
        IReadOnlyCollection<ListingId> candidates,
        CancellationToken cancellationToken);

    Task RecordBaselineAsync(
        SearchProfile profile,
        IReadOnlyCollection<ListingId> listingIds,
        DateTimeOffset baselineCutoffUtc,
        DateTimeOffset completedAtUtc,
        CancellationToken cancellationToken);

    Task PersistListingAsync(
        SearchProfile profile,
        OfferSnapshot offer,
        string rawJson,
        DryRunDecision decision,
        DateTimeOffset observedAtUtc,
        CancellationToken cancellationToken);

    Task RecordSuccessAsync(
        SearchProfileId id,
        DateTimeOffset attemptedAtUtc,
        DateTimeOffset completedAtUtc,
        int newListings,
        string? warning,
        CancellationToken cancellationToken);

    Task RecordFailureAsync(
        SearchProfileId id,
        DateTimeOffset attemptedAtUtc,
        string error,
        CancellationToken cancellationToken);
}

public interface IFeedQueryRepository
{
    Task<IReadOnlyList<FeedOffer>> GetFeedAsync(
        UserId ownerId,
        int limit,
        CancellationToken cancellationToken);

    Task<FeedOffer?> GetOfferAsync(
        UserId ownerId,
        OfferListingId offerListingId,
        CancellationToken cancellationToken);
}
