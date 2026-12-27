using Microsoft.Extensions.Logging;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Application.Services;

public sealed class PollingCoordinator
{
    private readonly ISearchProfileRepository _profiles;
    private readonly IPollingStore _store;
    private readonly ITradeReadClient _trade;
    private readonly TimeProvider _time;
    private readonly ILogger<PollingCoordinator> _logger;

    public PollingCoordinator(
        ISearchProfileRepository profiles,
        IPollingStore store,
        ITradeReadClient trade,
        TimeProvider time,
        ILogger<PollingCoordinator> logger)
    {
        _profiles = profiles;
        _store = store;
        _trade = trade;
        _time = time;
        _logger = logger;
    }

    public async Task<PollingSyncSummary> SyncProfileAsync(
        SearchProfileId profileId,
        CancellationToken cancellationToken)
    {
        var profile = await _profiles.GetAsync(profileId, cancellationToken);
        if (profile is null)
        {
            return Summary(profileId, PollingSyncKind.NotFound, error: "Профиль поиска не найден.");
        }

        if (!profile.Enabled)
        {
            return Summary(profileId, PollingSyncKind.Skipped);
        }

        var attemptAtUtc = _time.GetUtcNow();

        try
        {
            var state = await _store.GetStateAsync(profile.Id, cancellationToken);
            var search = await _trade.SearchAsync(
                new TradeSearchRequest(profile.SourceId, profile.LeagueId, profile.QueryJson),
                cancellationToken);

            if (!state.BaselineEstablished)
            {
                await _store.RecordBaselineAsync(
                    profile,
                    search.ListingIds,
                    attemptAtUtc,
                    _time.GetUtcNow(),
                    cancellationToken);

                _logger.LogInformation(
                    "Baseline established for profile {ProfileId} with {Count} listings.",
                    profile.Id.Value,
                    search.ListingIds.Count);

                return Summary(profile.Id, PollingSyncKind.Baseline);
            }

            if (state.BaselineCutoffUtc is null)
            {
                throw new InvalidOperationException("Polling baseline has no cutoff timestamp.");
            }

            var candidateIds = search.ListingIds.Distinct().ToArray();
            var seen = await _store.GetSeenListingIdsAsync(profile.Id, candidateIds, cancellationToken);
            var newIds = candidateIds.Where(id => !seen.Contains(id)).ToArray();

            if (newIds.Length == 0)
            {
                await _store.RecordSuccessAsync(
                    profile.Id,
                    attemptAtUtc,
                    _time.GetUtcNow(),
                    newListings: 0,
                    warning: null,
                    cancellationToken);

                return Summary(profile.Id, PollingSyncKind.Success);
            }

            var fetched = await _trade.FetchAsync(
                new TradeFetchRequest(profile.SourceId, profile.LeagueId, search.SearchState, newIds),
                cancellationToken);

            var fetchedById = new Dictionary<ListingId, TradeFetchedListing>();
            foreach (var item in fetched)
            {
                fetchedById.TryAdd(item.ListingId, item);
            }

            var persisted = 0;
            var failed = 0;
            string? firstFetchError = null;

            foreach (var listingId in newIds)
            {
                if (!fetchedById.TryGetValue(listingId, out var item) ||
                    item.Offer is null ||
                    item.Offer.Key != new ListingKey(profile.SourceId, profile.LeagueId, listingId))
                {
                    failed++;
                    firstFetchError ??= item?.Error;
                    _logger.LogWarning(
                        "Listing details were not available for profile {ProfileId}, listing {ListingId}.",
                        profile.Id.Value,
                        listingId.Value);
                    continue;
                }

                var evaluation = DryRunEvaluator.Evaluate(profile, item.Offer, state.BaselineCutoffUtc.Value);
                var evaluatedAtUtc = _time.GetUtcNow();
                var decision = new DryRunDecision(
                    DryRunDecisionId.New(),
                    profile.Id,
                    item.Offer.Key,
                    profile.Policy,
                    evaluation.Outcome,
                    evaluation.Reasons,
                    evaluatedAtUtc);

                await _store.PersistListingAsync(
                    profile,
                    item.Offer,
                    string.IsNullOrWhiteSpace(item.RawJson) ? "{}" : item.RawJson,
                    decision,
                    evaluatedAtUtc,
                    cancellationToken);
                persisted++;
            }

            var warning = failed > 0
                ? $"Не удалось загрузить детали {failed} из {newIds.Length} новых лотов." +
                  (string.IsNullOrWhiteSpace(firstFetchError) ? string.Empty : $" {firstFetchError}")
                : null;

            await _store.RecordSuccessAsync(
                profile.Id,
                attemptAtUtc,
                _time.GetUtcNow(),
                persisted,
                warning,
                cancellationToken);

            _logger.LogInformation(
                "Profile {ProfileId} sync completed: new={New}, persisted={Persisted}, failed={Failed}.",
                profile.Id.Value,
                newIds.Length,
                persisted,
                failed);

            return Summary(
                profile.Id,
                PollingSyncKind.Success,
                persisted,
                failed,
                warning);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TradeClientException exception)
        {
            _logger.LogWarning(
                exception,
                "Trade client failure while syncing profile {ProfileId}.",
                profile.Id.Value);
            await TryRecordFailureAsync(profile.Id, attemptAtUtc, exception.Message);
            return Summary(profile.Id, PollingSyncKind.Failed, error: exception.Message);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Unexpected failure while syncing profile {ProfileId}.",
                profile.Id.Value);
            const string safeError = "Внутренняя ошибка синхронизации. Подробности в логах.";
            await TryRecordFailureAsync(profile.Id, attemptAtUtc, safeError);
            return Summary(profile.Id, PollingSyncKind.Failed, error: safeError);
        }
    }

    private async Task TryRecordFailureAsync(
        SearchProfileId profileId,
        DateTimeOffset attemptedAtUtc,
        string error)
    {
        try
        {
            await _store.RecordFailureAsync(profileId, attemptedAtUtc, error, CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Could not record polling failure for profile {ProfileId}.", profileId.Value);
        }
    }

    private static PollingSyncSummary Summary(
        SearchProfileId profileId,
        PollingSyncKind kind,
        int newListings = 0,
        int failedFetches = 0,
        string? warning = null,
        string? error = null) =>
        new(profileId, kind, newListings, failedFetches, warning, error);
}
