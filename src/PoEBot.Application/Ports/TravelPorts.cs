using PoEBot.Application.Models;
using PoEBot.Domain;

namespace PoEBot.Application.Ports;

public interface ITravelActionStore
{
    Task AddAsync(TravelAction action, CancellationToken cancellationToken);

    Task<TravelAction?> GetAsync(TravelActionId id, CancellationToken cancellationToken);

    Task<TravelAction?> GetActiveAsync(
        UserId ownerId,
        GameAccountId accountId,
        CancellationToken cancellationToken);

    Task<TravelAction?> GetNextPendingAsync(
        UserId ownerId,
        GameAccountId accountId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TravelAction>> ListIncompleteAsync(
        UserId ownerId,
        GameAccountId accountId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TravelAction>> ListRecentAsync(
        UserId ownerId,
        int limit,
        CancellationToken cancellationToken);

    Task SaveAsync(
        TravelAction action,
        InDemandObservation? observation,
        CancellationToken cancellationToken);
}

public interface ITravelBrowserSession
{
    Task<BrowserSessionState> GetStateAsync(
        GameAccountId accountId,
        CancellationToken cancellationToken);

    Task<BrowserSessionState> OpenAsync(
        GameAccountId accountId,
        CancellationToken cancellationToken);
}

public interface ITravelBrowserManualLauncher
{
    Task<ManualBrowserLaunchResult> OpenWithoutDevToolsAsync(
        GameAccountId accountId,
        CancellationToken cancellationToken);
}

public interface ITravelRequestExecutor
{
    Task<TravelPreparationResult> PrepareAsync(
        TravelAction action,
        CancellationToken cancellationToken);

    Task<InitialTravelRequestResult> SendInitialAsync(
        TravelActionId actionId,
        CancellationToken cancellationToken);

    Task<ContinueTravelRequestResult> SendContinueAsync(
        TravelActionId actionId,
        CancellationToken cancellationToken);

    Task AbandonAsync(TravelActionId actionId, CancellationToken cancellationToken);
}

public interface IGameScreenReader
{
    Task<GameHostCheck> CheckHostAsync(CancellationToken cancellationToken);

    Task<GameObservationResult> WaitForOfferAsync(
        TravelExpectation expectedOffer,
        bool allowReadOnlyHover,
        TimeSpan timeout,
        CancellationToken cancellationToken);
}

public sealed class DuplicateTravelActionException : Exception
{
    public DuplicateTravelActionException()
        : base("An active travel action already exists for this account.")
    {
    }
}
