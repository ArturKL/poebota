using Microsoft.Extensions.Logging;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Application.Services;

public sealed class TravelExecutionOptions
{
    public int GameWaitTimeoutSeconds { get; set; } = 45;
}

public sealed class TravelActionProcessor
{
    private readonly ITravelActionStore _store;
    private readonly ITravelBrowserSession _browserSession;
    private readonly ITravelRequestExecutor _executor;
    private readonly IGameScreenReader _game;
    private readonly TimeProvider _time;
    private readonly TravelExecutionOptions _options;
    private readonly ILogger<TravelActionProcessor> _logger;

    public TravelActionProcessor(
        ITravelActionStore store,
        ITravelBrowserSession browserSession,
        ITravelRequestExecutor executor,
        IGameScreenReader game,
        TimeProvider time,
        TravelExecutionOptions options,
        ILogger<TravelActionProcessor> logger)
    {
        _store = store;
        _browserSession = browserSession;
        _executor = executor;
        _game = game;
        _time = time;
        _options = options;
        _logger = logger;
    }

    public async Task<bool> ProcessNextAsync(
        UserId ownerId,
        GameAccountId accountId,
        CancellationToken cancellationToken)
    {
        var next = await _store.GetNextPendingAsync(ownerId, accountId, cancellationToken);
        if (next is null)
        {
            return false;
        }

        await ProcessAsync(next, cancellationToken);
        return true;
    }

    private async Task ProcessAsync(TravelAction action, CancellationToken cancellationToken)
    {
        try
        {
            await ProcessCoreAsync(action, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await CloseInterruptedAsync(action.Id, TravelStopCode.OperatorStopped, cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                "Travel action {TravelActionId} stopped by {ExceptionType}.",
                action.Id.Value,
                exception.GetType().Name);
            await CloseInterruptedAsync(action.Id, TravelStopCode.ProtocolError, cancellationToken);
        }
    }

    private async Task ProcessCoreAsync(TravelAction action, CancellationToken cancellationToken)
    {
        await BeginAsync(action, cancellationToken);

        var browserState = await _browserSession.OpenAsync(action.AccountId, cancellationToken);
        if (browserState != BrowserSessionState.SignedIn)
        {
            await StopAsync(
                action,
                browserState switch
                {
                    BrowserSessionState.LoginRequired => TravelStopCode.LoginRequired,
                    BrowserSessionState.ChallengeRequired => TravelStopCode.ChallengeRequired,
                    BrowserSessionState.ProfileLocked => TravelStopCode.ProfileLocked,
                    _ => TravelStopCode.BrowserUnavailable,
                },
                cancellationToken);
            return;
        }

        var host = await _game.CheckHostAsync(cancellationToken);
        if (host.State != GameHostState.Ready)
        {
            await StopAsync(action, host.StopCode, cancellationToken);
            return;
        }

        var preparation = await _executor.PrepareAsync(action, cancellationToken);
        if (preparation.Outcome != TravelPreparationOutcome.Ready || preparation.Listing is null)
        {
            await ExecutorAbandonAsync(action.Id, cancellationToken);
            await StopAsync(
                action,
                preparation.StopCode == TravelStopCode.None ? TravelStopCode.ProtocolError : preparation.StopCode,
                cancellationToken);
            return;
        }

        var comparison = TravelOfferComparer.CompareFresh(action.ExpectedOffer, preparation.Listing.FreshOffer);
        if (comparison is not null)
        {
            await ExecutorAbandonAsync(action.Id, cancellationToken);
            await StopAsync(action, comparison.Value, cancellationToken);
            return;
        }

        action.MarkInitialAttempt(_time.GetUtcNow());
        await _store.SaveAsync(action, null, cancellationToken);

        var initial = await _executor.SendInitialAsync(action.Id, cancellationToken);
        switch (initial.Kind)
        {
            case InitialTravelRequestKind.Accepted:
                action.AcceptInitialTeleport(_time.GetUtcNow());
                await _store.SaveAsync(action, null, cancellationToken);
                break;
            case InitialTravelRequestKind.InDemand:
                await HandleInDemandAsync(action, cancellationToken);
                return;
            case InitialTravelRequestKind.NotSent:
            case InitialTravelRequestKind.Rejected:
                await ExecutorAbandonAsync(action.Id, cancellationToken);
                await StopAsync(
                    action,
                    initial.StopCode == TravelStopCode.None ? TravelStopCode.ServerRejected : initial.StopCode,
                    cancellationToken);
                return;
            case InitialTravelRequestKind.Unknown:
                await ExecutorAbandonAsync(action.Id, cancellationToken);
                await UnknownAsync(
                    action,
                    initial.StopCode == TravelStopCode.None ? TravelStopCode.ProtocolError : initial.StopCode,
                    cancellationToken);
                return;
            default:
                throw new InvalidOperationException($"Unsupported initial request result: {initial.Kind}.");
        }

        await VerifyAsync(action, cancellationToken);
    }

    private async Task HandleInDemandAsync(TravelAction action, CancellationToken cancellationToken)
    {
        var observedAt = _time.GetUtcNow();
        action.MarkInDemand(observedAt);
        var observation = new InDemandObservation(
            InDemandObservationId.New(),
            action.Id,
            action.OfferListingId,
            action.OwnerId,
            action.AccountId,
            observedAt,
            InDemandObservationKind.InitialRequest);
        await _store.SaveAsync(action, observation, cancellationToken);

        action.MarkContinueAttempt(_time.GetUtcNow());
        await _store.SaveAsync(action, null, cancellationToken);
        var continuation = await _executor.SendContinueAsync(action.Id, cancellationToken);
        switch (continuation.Kind)
        {
            case ContinueTravelRequestKind.Accepted:
                action.AcceptContinueTeleport(_time.GetUtcNow());
                await _store.SaveAsync(action, null, cancellationToken);
                break;
            case ContinueTravelRequestKind.InDemandAgain:
                var secondObservation = new InDemandObservation(
                    InDemandObservationId.New(),
                    action.Id,
                    action.OfferListingId,
                    action.OwnerId,
                    action.AccountId,
                    _time.GetUtcNow(),
                    InDemandObservationKind.AfterContinue);
                action.Stop(TravelStopCode.InDemandAgain, _time.GetUtcNow());
                await _store.SaveAsync(action, secondObservation, cancellationToken);
                await ExecutorAbandonAsync(action.Id, cancellationToken);
                return;
            case ContinueTravelRequestKind.NotSent:
            case ContinueTravelRequestKind.Rejected:
                await ExecutorAbandonAsync(action.Id, cancellationToken);
                await StopAsync(
                    action,
                    continuation.StopCode == TravelStopCode.None ? TravelStopCode.ContinueRejected : continuation.StopCode,
                    cancellationToken);
                return;
            case ContinueTravelRequestKind.Unknown:
                await ExecutorAbandonAsync(action.Id, cancellationToken);
                await UnknownAsync(
                    action,
                    continuation.StopCode == TravelStopCode.None ? TravelStopCode.ProtocolError : continuation.StopCode,
                    cancellationToken);
                return;
            default:
                throw new InvalidOperationException($"Unsupported continue request result: {continuation.Kind}.");
        }

        await VerifyAsync(action, cancellationToken);
    }

    private async Task VerifyAsync(TravelAction action, CancellationToken cancellationToken)
    {
        action.BeginVerification(_time.GetUtcNow());
        await _store.SaveAsync(action, null, cancellationToken);

        var timeout = TimeSpan.FromSeconds(Math.Clamp(_options.GameWaitTimeoutSeconds, 1, 300));
        var observation = await _game.WaitForOfferAsync(
            action.ExpectedOffer,
            action.AllowReadOnlyHover,
            timeout,
            cancellationToken);
        if (observation.FailureCode != TravelStopCode.None)
        {
            await StopAsync(action, observation.FailureCode, cancellationToken);
            return;
        }

        var verification = TravelOfferComparer.VerifyGame(action.ExpectedOffer, observation.Observation);
        if (verification.Outcome == TravelGameVerificationOutcome.Verified)
        {
            action.MarkVerified(_time.GetUtcNow());
            await _store.SaveAsync(action, null, cancellationToken);
            _logger.LogInformation(
                "Travel action {TravelActionId} verified the merchant window for listing {ListingId}.",
                action.Id.Value,
                action.ExpectedOffer.ListingId.Value);
            return;
        }

        await StopAsync(action, verification.StopCode, cancellationToken);
    }

    private async Task BeginAsync(TravelAction action, CancellationToken cancellationToken)
    {
        action.BeginPreparation(_time.GetUtcNow());
        await _store.SaveAsync(action, null, cancellationToken);
        _logger.LogInformation(
            "Travel action {TravelActionId} preparation started for listing {ListingId}.",
            action.Id.Value,
            action.ExpectedOffer.ListingId.Value);
    }

    private async Task StopAsync(
        TravelAction action,
        TravelStopCode code,
        CancellationToken cancellationToken)
    {
        action.Stop(code, _time.GetUtcNow());
        await _store.SaveAsync(action, null, cancellationToken);
        _logger.LogInformation(
            "Travel action {TravelActionId} stopped with {StopCode} in status {Status}.",
            action.Id.Value,
            code,
            action.Status);
    }

    private async Task UnknownAsync(
        TravelAction action,
        TravelStopCode code,
        CancellationToken cancellationToken)
    {
        action.MarkUnknown(code, _time.GetUtcNow());
        await _store.SaveAsync(action, null, cancellationToken);
        _logger.LogWarning(
            "Travel action {TravelActionId} result is unknown with {StopCode}.",
            action.Id.Value,
            code);
    }

    private async Task CloseInterruptedAsync(
        TravelActionId actionId,
        TravelStopCode code,
        CancellationToken cancellationToken)
    {
        try
        {
            var persisted = await _store.GetAsync(actionId, CancellationToken.None);
            if (persisted is null || persisted.IsTerminal)
            {
                return;
            }

            if (persisted.Status is TravelActionStatus.InitialRequestInFlight
                or TravelActionStatus.ContinueRequestInFlight)
            {
                persisted.MarkUnknown(code, _time.GetUtcNow());
            }
            else
            {
                persisted.Stop(code, _time.GetUtcNow());
            }

            await _store.SaveAsync(persisted, null, CancellationToken.None);
            await ExecutorAbandonAsync(persisted.Id, CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                "Could not close travel action {TravelActionId} after {ExceptionType}.",
                actionId.Value,
                exception.GetType().Name);
        }
    }

    private async Task ExecutorAbandonAsync(TravelActionId actionId, CancellationToken cancellationToken)
    {
        try
        {
            await _executor.AbandonAsync(actionId, cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                "Could not abandon prepared context for action {TravelActionId}: {ExceptionType}.",
                actionId.Value,
                exception.GetType().Name);
        }
    }
}
