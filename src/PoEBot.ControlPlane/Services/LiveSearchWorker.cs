using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;
using PoEBot.Trade.Http;

namespace PoEBot.ControlPlane.Services;

public sealed class LiveSearchWorker : BackgroundService
{
    private static readonly TimeSpan LoopInterval = TimeSpan.FromSeconds(1);
    private const string SupportedSourceId = TradeSourceIds.PathOfExile2;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ITravelBrowserSession _browserSession;
    private readonly ITradeLiveClient _liveClient;
    private readonly PollingWorker _pollingWorker;
    private readonly TimeProvider _time;
    private readonly ILogger<LiveSearchWorker> _logger;
    private readonly object _gate = new();
    private readonly Dictionary<SearchProfileId, LiveSubscription> _subscriptions = [];
    private readonly Dictionary<SearchProfileId, FailureState> _failures = [];

    private bool _enabled;
    private bool _waitingForBrowser;
    private string? _lastError;
    private SearchProfileId? _lastErrorProfileId;
    private DateTimeOffset? _lastEventAtUtc;
    private DateTimeOffset? _lastLoopAtUtc;

    public LiveSearchWorker(
        IServiceScopeFactory scopeFactory,
        ITravelBrowserSession browserSession,
        ITradeLiveClient liveClient,
        PollingWorker pollingWorker,
        TimeProvider time,
        ILogger<LiveSearchWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _browserSession = browserSession;
        _liveClient = liveClient;
        _pollingWorker = pollingWorker;
        _time = time;
        _logger = logger;
    }

    public bool Enabled
    {
        get
        {
            lock (_gate)
            {
                return _enabled;
            }
        }
    }

    public bool WaitingForBrowser
    {
        get
        {
            lock (_gate)
            {
                return _waitingForBrowser;
            }
        }
    }

    public int ActiveSubscriptions
    {
        get
        {
            lock (_gate)
            {
                return _subscriptions.Values.Count(subscription => !subscription.Task.IsCompleted);
            }
        }
    }

    public string? LastError
    {
        get
        {
            lock (_gate)
            {
                return _lastError;
            }
        }
    }

    public DateTimeOffset? LastEventAtUtc
    {
        get
        {
            lock (_gate)
            {
                return _lastEventAtUtc;
            }
        }
    }

    public DateTimeOffset? LastLoopAtUtc
    {
        get
        {
            lock (_gate)
            {
                return _lastLoopAtUtc;
            }
        }
    }

    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_enabled == enabled)
            {
                return;
            }

            _enabled = enabled;
            _waitingForBrowser = false;
            _lastError = null;
            _lastErrorProfileId = null;
            _lastEventAtUtc = null;
            _failures.Clear();
        }

        _logger.LogInformation("Live search was {State}.", enabled ? "enabled" : "disabled");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Live search worker started.");
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ReconcileAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    _logger.LogError(exception, "Live search reconciliation failed.");
                }

                lock (_gate)
                {
                    _lastLoopAtUtc = _time.GetUtcNow();
                }

                try
                {
                    await Task.Delay(LoopInterval, _time, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
        finally
        {
            await CancelAllAsync();
            _logger.LogInformation("Live search worker stopped.");
        }
    }

    private async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        if (!Enabled)
        {
            await CancelAllAsync();
            lock (_gate)
            {
                _waitingForBrowser = false;
            }
            return;
        }

        using var scope = _scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<ISearchProfileRepository>();
        var profiles = await repository.ListAsync(LocalIdentity.LocalUserId, cancellationToken);
        var desired = profiles
            .Where(profile =>
                profile.Enabled &&
                profile.AccountId == LocalIdentity.LocalGameAccountId &&
                string.Equals(profile.SourceId.Value, SupportedSourceId, StringComparison.Ordinal))
            .Select(profile => new DesiredSubscription(profile, BuildSignature(profile)))
            .ToArray();
        var desiredById = desired.ToDictionary(item => item.Profile.Id);

        var browserState = await _browserSession.GetStateAsync(
            LocalIdentity.LocalGameAccountId,
            cancellationToken);
        if (browserState != BrowserSessionState.SignedIn)
        {
            await CancelAllAsync();
            lock (_gate)
            {
                _waitingForBrowser = desired.Length > 0;
            }
            return;
        }

        lock (_gate)
        {
            _waitingForBrowser = false;
        }

        var subscriptionsToCancel = new List<LiveSubscription>();
        lock (_gate)
        {
            foreach (var pair in _subscriptions.ToArray())
            {
                if (!desiredById.TryGetValue(pair.Key, out var item) ||
                    pair.Value.Signature != item.Signature ||
                    pair.Value.Task.IsCompleted)
                {
                    subscriptionsToCancel.Add(pair.Value);
                    _subscriptions.Remove(pair.Key);
                }
            }

            foreach (var id in _failures.Keys.ToArray())
            {
                if (!desiredById.TryGetValue(id, out var item) ||
                    _failures[id].Signature != item.Signature)
                {
                    _failures.Remove(id);
                }
            }
        }

        foreach (var subscription in subscriptionsToCancel)
        {
            subscription.Cancellation.Cancel();
            try
            {
                await subscription.Task;
            }
            catch (OperationCanceledException)
            {
                // Expected when a subscription is stopped or reconfigured.
            }
            catch (Exception exception)
            {
                _logger.LogDebug(
                    exception,
                    "Live search subscription cleanup completed with an error.");
            }
            finally
            {
                subscription.Cancellation.Dispose();
            }
        }

        var now = _time.GetUtcNow();
        foreach (var item in desired)
        {
            var shouldStart = false;
            lock (_gate)
            {
                if (!_subscriptions.ContainsKey(item.Profile.Id) &&
                    (!_failures.TryGetValue(item.Profile.Id, out var failure) ||
                     now >= failure.NextAttemptAtUtc))
                {
                    shouldStart = true;
                }
            }

            if (shouldStart)
            {
                StartSubscription(item, cancellationToken);
            }
        }
    }

    private void StartSubscription(DesiredSubscription item, CancellationToken stoppingToken)
    {
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var task = RunSubscriptionAsync(item, cancellation.Token);
        lock (_gate)
        {
            _subscriptions[item.Profile.Id] = new LiveSubscription(item.Signature, cancellation, task);
        }
    }

    private async Task RunSubscriptionAsync(
        DesiredSubscription item,
        CancellationToken cancellationToken)
    {
        var profile = item.Profile;
        try
        {
            using var scope = _scopeFactory.CreateAsyncScope();
            var trade = scope.ServiceProvider.GetRequiredService<ITradeReadClient>();
            var search = await trade.SearchAsync(
                new TradeSearchRequest(profile.SourceId, profile.LeagueId, profile.QueryJson),
                cancellationToken);
            var request = new TradeLiveWatchRequest(
                profile.AccountId,
                profile.SourceId,
                profile.LeagueId,
                search.SearchState);

            _logger.LogInformation(
                "Live search connecting for profile {ProfileId}.",
                profile.Id.Value);

            await foreach (var signal in _liveClient
                               .WatchAsync(request, cancellationToken)
                               .WithCancellation(cancellationToken))
            {
                _pollingWorker.RequestLiveSync(profile.Id);
                lock (_gate)
                {
                    _failures.Remove(profile.Id);
                    _lastEventAtUtc = _time.GetUtcNow();
                    if (_lastErrorProfileId == profile.Id)
                    {
                        _lastError = null;
                        _lastErrorProfileId = null;
                    }
                }

                _logger.LogInformation(
                    "Live search signal for profile {ProfileId}: new={Count}.",
                    profile.Id.Value,
                    signal.NewListings);
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                RecordFailure(
                    item,
                    new TradeLiveClientException(
                        "Live-подписка завершилась без ошибки.",
                        TradeLiveFailureKind.ConnectionClosed));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Subscription is stopping.
        }
        catch (TradeLiveClientException exception)
        {
            RecordFailure(item, exception);
        }
        catch (TradeClientException exception) when (exception.IsRateLimited)
        {
            RecordFailure(
                item,
                new TradeLiveClientException(
                    "Live search: торговый API ограничил запросы (HTTP 429).",
                    TradeLiveFailureKind.RateLimited,
                    innerException: exception));
        }
        catch (TradeClientException exception)
        {
            RecordFailure(
                item,
                new TradeLiveClientException(
                    "Live search: не удалось получить состояние поиска.",
                    TradeLiveFailureKind.ProtocolError,
                    innerException: exception));
        }
        catch (Exception exception)
        {
            RecordFailure(
                item,
                new TradeLiveClientException(
                    "Live search завершился внутренней ошибкой. Подробности — в логах.",
                    TradeLiveFailureKind.ProtocolError,
                    innerException: exception));
        }
    }

    private void RecordFailure(DesiredSubscription item, TradeLiveClientException exception)
    {
        var now = _time.GetUtcNow();
        var delay = TimeSpan.Zero;
        lock (_gate)
        {
            var failures = 1;
            if (_failures.TryGetValue(item.Profile.Id, out var previous) &&
                previous.Signature == item.Signature)
            {
                failures = previous.ConsecutiveFailures + 1;
            }

            delay = exception.Kind switch
            {
                TradeLiveFailureKind.RateLimited =>
                    TimeSpan.FromMinutes(Math.Min(60, failures * 5)),
                TradeLiveFailureKind.LoginRequired or
                TradeLiveFailureKind.ChallengeRequired or
                TradeLiveFailureKind.BrowserUnavailable =>
                    TimeSpan.FromSeconds(5),
                _ => TimeSpan.FromSeconds(Math.Min(10 + (failures - 1) * 5, 60)),
            };

            _failures[item.Profile.Id] = new FailureState(
                item.Signature,
                failures,
                now + delay);
            _lastError = exception.Message;
            _lastErrorProfileId = item.Profile.Id;
        }

        _logger.LogWarning(
            exception,
            "Live search for profile {ProfileId} ended with {Kind}; next attempt in {DelaySeconds}s.",
            item.Profile.Id.Value,
            exception.Kind,
            (int)delay.TotalSeconds);
    }

    private async Task CancelAllAsync()
    {
        List<LiveSubscription> subscriptions;
        lock (_gate)
        {
            subscriptions = _subscriptions.Values.ToList();
            _subscriptions.Clear();
        }

        foreach (var subscription in subscriptions)
        {
            subscription.Cancellation.Cancel();
        }

        foreach (var subscription in subscriptions)
        {
            try
            {
                await subscription.Task;
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown or disable.
            }
            catch (Exception exception)
            {
                _logger.LogDebug(
                    exception,
                    "Live search subscription shutdown completed with an error.");
            }
            finally
            {
                subscription.Cancellation.Dispose();
            }
        }
    }

    private static string BuildSignature(SearchProfile profile) =>
        $"{profile.AccountId.Value:N}\n{profile.SourceId.Value}\n{profile.LeagueId.Value}\n{profile.QueryJson}";

    private sealed record DesiredSubscription(SearchProfile Profile, string Signature);

    private sealed record FailureState(
        string Signature,
        int ConsecutiveFailures,
        DateTimeOffset NextAttemptAtUtc);

    private sealed record LiveSubscription(
        string Signature,
        CancellationTokenSource Cancellation,
        Task Task);
}
