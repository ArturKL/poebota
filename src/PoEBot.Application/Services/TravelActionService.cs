using Microsoft.Extensions.Logging;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Application.Services;

public sealed class TravelActionService
{
    public const string SupportedSourceId = "pathofexile2";

    private readonly ITravelActionStore _store;
    private readonly IFeedQueryRepository _feed;
    private readonly ISearchProfileRepository _profiles;
    private readonly TimeProvider _time;
    private readonly ILogger<TravelActionService> _logger;

    public TravelActionService(
        ITravelActionStore store,
        IFeedQueryRepository feed,
        ISearchProfileRepository profiles,
        TimeProvider time,
        ILogger<TravelActionService> logger)
    {
        _store = store;
        _feed = feed;
        _profiles = profiles;
        _time = time;
        _logger = logger;
    }

    public async Task<TravelActionCreateResult> CreateAsync(
        UserId ownerId,
        GameAccountId accountId,
        CreateTravelActionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var offer = await _feed.GetOfferAsync(ownerId, command.OfferListingId, cancellationToken);
        if (offer is null)
        {
            return TravelActionCreateResult.Failure(TravelActionCreateError.OfferNotFound);
        }

        var profile = await _profiles.GetAsync(command.SearchProfileId, cancellationToken);
        if (profile is null || profile.OwnerId != ownerId)
        {
            return TravelActionCreateResult.Failure(TravelActionCreateError.ProfileNotFound);
        }

        if (profile.AccountId != accountId)
        {
            return TravelActionCreateResult.Failure(TravelActionCreateError.ProfileAccountMismatch);
        }

        var decision = offer.Decisions.FirstOrDefault(x => x.DecisionId == command.DecisionId);
        if (decision is null)
        {
            return TravelActionCreateResult.Failure(TravelActionCreateError.DecisionNotFound);
        }

        if (decision.Outcome != DryRunOutcome.WouldPass)
        {
            return TravelActionCreateResult.Failure(TravelActionCreateError.DecisionIsNotWouldPass);
        }

        if (offer.Offer.SourceId.Value != SupportedSourceId)
        {
            return TravelActionCreateResult.Failure(TravelActionCreateError.UnsupportedSource);
        }

        if (offer.Offer.Price is null ||
            offer.Offer.GoldFee is null ||
            (string.IsNullOrWhiteSpace(offer.Offer.ItemName) && string.IsNullOrWhiteSpace(offer.Offer.BaseType)))
        {
            return TravelActionCreateResult.Failure(TravelActionCreateError.MissingExecutionData);
        }

        var active = await _store.GetActiveAsync(ownerId, accountId, cancellationToken);
        if (active is not null)
        {
            return TravelActionCreateResult.Failure(TravelActionCreateError.ActiveActionExists);
        }

        var expected = new TravelExpectation(
            offer.Offer.SourceId,
            offer.Offer.LeagueId,
            offer.Offer.ListingId,
            offer.Offer.ItemName,
            offer.Offer.BaseType,
            offer.Offer.Price.Value,
            offer.Offer.GoldFee.Value,
            offer.Offer.Seller,
            offer.Offer.IndexedAt);

        var action = TravelAction.Create(
            TravelActionId.New(),
            ownerId,
            accountId,
            offer.Id,
            profile.Id,
            decision.DecisionId,
            expected,
            profile.QueryJson,
            _time.GetUtcNow(),
            command.AllowReadOnlyHover);

        try
        {
            await _store.AddAsync(action, cancellationToken);
        }
        catch (DuplicateTravelActionException)
        {
            return TravelActionCreateResult.Failure(TravelActionCreateError.ActiveActionExists);
        }

        _logger.LogInformation(
            "Travel action {TravelActionId} created for listing {ListingId}, account {AccountId}, hover={AllowHover}.",
            action.Id.Value,
            action.ExpectedOffer.ListingId.Value,
            accountId.Value,
            action.AllowReadOnlyHover);
        return TravelActionCreateResult.Success(action);
    }

    public async Task<IReadOnlyList<TravelAction>> ListRecentAsync(
        UserId ownerId,
        int limit,
        CancellationToken cancellationToken) =>
        await _store.ListRecentAsync(ownerId, Math.Clamp(limit, 1, 200), cancellationToken);

    public async Task<TravelAction?> GetAsync(
        TravelActionId id,
        CancellationToken cancellationToken) =>
        await _store.GetAsync(id, cancellationToken);

    public async Task<TravelAction?> GetActiveAsync(
        UserId ownerId,
        GameAccountId accountId,
        CancellationToken cancellationToken) =>
        await _store.GetActiveAsync(ownerId, accountId, cancellationToken);

    public async Task RecoverInterruptedAsync(
        UserId ownerId,
        GameAccountId accountId,
        CancellationToken cancellationToken)
    {
        var incomplete = await _store.ListIncompleteAsync(ownerId, accountId, cancellationToken);
        foreach (var action in incomplete)
        {
            if (action.IsTerminal)
            {
                continue;
            }

            if (action.Status is TravelActionStatus.InitialRequestInFlight
                or TravelActionStatus.ContinueRequestInFlight)
            {
                action.MarkUnknown(TravelStopCode.Interrupted, _time.GetUtcNow());
            }
            else
            {
                action.Stop(TravelStopCode.Interrupted, _time.GetUtcNow());
            }

            await _store.SaveAsync(action, null, cancellationToken);
            _logger.LogWarning(
                "Interrupted travel action {TravelActionId} was closed as {Status}.",
                action.Id.Value,
                action.Status);
        }
    }
}
