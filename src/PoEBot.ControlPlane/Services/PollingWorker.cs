using System.Threading.Channels;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Application.Services;
using PoEBot.Domain;

namespace PoEBot.ControlPlane.Services;

public sealed class PollingWorker : BackgroundService
{
    private static readonly TimeSpan LoopInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FailureBackoff = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _time;
    private readonly ILogger<PollingWorker> _logger;
    private readonly Channel<SearchProfileId> _manualQueue = Channel.CreateUnbounded<SearchProfileId>();
    private readonly Channel<SearchProfileId> _liveSyncQueue = Channel.CreateUnbounded<SearchProfileId>();
    private readonly object _statusGate = new();
    private readonly object _liveSyncGate = new();
    private readonly Dictionary<SearchProfileId, LiveSyncState> _liveSyncStates = [];

    private bool _autoPollingEnabled = false;
    private DateTimeOffset? _lastLoopAtUtc;
    private SearchProfileId? _activeProfileId;

    public PollingWorker(
        IServiceScopeFactory scopeFactory,
        TimeProvider time,
        ILogger<PollingWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _time = time;
        _logger = logger;
    }

    public bool AutoPollingEnabled
    {
        get
        {
            lock (_statusGate)
            {
                return _autoPollingEnabled;
            }
        }
    }

    public DateTimeOffset? LastLoopAtUtc
    {
        get
        {
            lock (_statusGate)
            {
                return _lastLoopAtUtc;
            }
        }
    }

    public SearchProfileId? ActiveProfileId
    {
        get
        {
            lock (_statusGate)
            {
                return _activeProfileId;
            }
        }
    }

    public int PendingManualCount => _manualQueue.Reader.Count;

    public void SetAutoPolling(bool enabled)
    {
        lock (_statusGate)
        {
            if (_autoPollingEnabled == enabled)
            {
                return;
            }

            _autoPollingEnabled = enabled;
        }

        _logger.LogInformation("Automatic polling was {State}.", enabled ? "enabled" : "disabled");
    }

    public bool RequestManualSync(SearchProfileId profileId)
    {
        var written = _manualQueue.Writer.TryWrite(profileId);
        if (written)
        {
            _logger.LogInformation("Manual polling was requested for profile {ProfileId}.", profileId.Value);
        }

        return written;
    }

    public bool RequestLiveSync(SearchProfileId profileId)
    {
        lock (_liveSyncGate)
        {
            if (_liveSyncStates.TryGetValue(profileId, out var state))
            {
                state.Dirty = true;
                return false;
            }

            _liveSyncStates[profileId] = new LiveSyncState();
        }

        if (_liveSyncQueue.Writer.TryWrite(profileId))
        {
            _logger.LogDebug(
                "Live-triggered polling was requested for profile {ProfileId}.",
                profileId.Value);
            return true;
        }

        lock (_liveSyncGate)
        {
            _liveSyncStates.Remove(profileId);
        }

        return false;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Polling worker started.");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                await ProcessManualQueueAsync(scope.ServiceProvider, stoppingToken);
                await ProcessLiveQueueAsync(scope.ServiceProvider, stoppingToken);
                if (AutoPollingEnabled)
                {
                    await PollDueProfilesAsync(scope.ServiceProvider, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Polling loop iteration failed.");
            }

            lock (_statusGate)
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

        _logger.LogInformation("Polling worker stopped.");
    }

    private async Task ProcessManualQueueAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var coordinator = services.GetRequiredService<PollingCoordinator>();
        while (_manualQueue.Reader.TryRead(out var profileId))
        {
            await SyncProfileAsync(coordinator, profileId, cancellationToken);
        }
    }

    private async Task ProcessLiveQueueAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var coordinator = services.GetRequiredService<PollingCoordinator>();
        while (_liveSyncQueue.Reader.TryRead(out var profileId))
        {
            await SyncProfileAsync(coordinator, profileId, cancellationToken);

            var requeue = false;
            lock (_liveSyncGate)
            {
                if (_liveSyncStates.TryGetValue(profileId, out var state))
                {
                    if (state.Dirty)
                    {
                        state.Dirty = false;
                        requeue = true;
                    }
                    else
                    {
                        _liveSyncStates.Remove(profileId);
                    }
                }
            }

            if (requeue)
            {
                _liveSyncQueue.Writer.TryWrite(profileId);
            }
        }
    }

    private async Task PollDueProfilesAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var repository = services.GetRequiredService<ISearchProfileRepository>();
        var store = services.GetRequiredService<IPollingStore>();
        var coordinator = services.GetRequiredService<PollingCoordinator>();
        var profiles = await repository.ListAsync(LocalIdentity.LocalUserId, cancellationToken);
        var states = await store.GetStatesAsync(LocalIdentity.LocalUserId, cancellationToken);

        foreach (var profile in profiles.Where(profile => profile.Enabled))
        {
            cancellationToken.ThrowIfCancellationRequested();
            states.TryGetValue(profile.Id, out var state);
            state ??= PollingStateView.Empty(profile.Id);

            if (!IsDue(profile, state, _time.GetUtcNow()))
            {
                continue;
            }

            await SyncProfileAsync(coordinator, profile.Id, cancellationToken);
        }
    }

    private static bool IsDue(SearchProfile profile, PollingStateView state, DateTimeOffset now)
    {
        if (state.LastAttemptAtUtc is null)
        {
            return true;
        }

        var interval = profile.PollInterval;
        if (state.LastError is not null && interval < FailureBackoff)
        {
            interval = FailureBackoff;
        }

        return now - state.LastAttemptAtUtc.Value >= interval;
    }

    private async Task SyncProfileAsync(
        PollingCoordinator coordinator,
        SearchProfileId profileId,
        CancellationToken cancellationToken)
    {
        lock (_statusGate)
        {
            _activeProfileId = profileId;
        }

        try
        {
            var summary = await coordinator.SyncProfileAsync(profileId, cancellationToken);
            LogSummary(summary);
        }
        finally
        {
            lock (_statusGate)
            {
                _activeProfileId = null;
            }
        }
    }

    private void LogSummary(PollingSyncSummary summary)
    {
        switch (summary.Kind)
        {
            case PollingSyncKind.Failed:
                _logger.LogWarning(
                    "Polling failed for profile {ProfileId}: {Error}",
                    summary.SearchProfileId.Value,
                    summary.Error);
                break;
            case PollingSyncKind.Baseline:
                _logger.LogInformation(
                    "Polling baseline completed for profile {ProfileId}.",
                    summary.SearchProfileId.Value);
                break;
            case PollingSyncKind.Success when summary.Warning is not null:
                _logger.LogWarning(
                    "Polling completed with warning for profile {ProfileId}: {Warning}",
                    summary.SearchProfileId.Value,
                    summary.Warning);
                break;
            case PollingSyncKind.Success:
                _logger.LogInformation(
                    "Polling completed for profile {ProfileId}: new={NewListings}.",
                    summary.SearchProfileId.Value,
                    summary.NewListings);
                break;
        }
    }

    private sealed class LiveSyncState
    {
        public bool Dirty { get; set; }
    }
}
