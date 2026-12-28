using PoEBot.Application.Services;
using PoEBot.Domain;

namespace PoEBot.ControlPlane.Services;

public sealed class TravelWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TravelWorker> _logger;
    private readonly object _gate = new();
    private CancellationTokenSource? _currentAction;

    public TravelWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<TravelWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public bool RequestStop()
    {
        lock (_gate)
        {
            if (_currentAction is null || _currentAction.IsCancellationRequested)
            {
                return false;
            }

            _currentAction.Cancel();
            return true;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Travel worker started.");
        try
        {
            await using (var scope = _scopeFactory.CreateAsyncScope())
            {
                var actions = scope.ServiceProvider.GetRequiredService<TravelActionService>();
                await actions.RecoverInterruptedAsync(
                    LocalIdentity.LocalUserId,
                    LocalIdentity.LocalGameAccountId,
                    stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            _logger.LogError(
                "Travel startup recovery failed with {ExceptionType}.",
                exception.GetType().Name);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                lock (_gate)
                {
                    _currentAction = linked;
                }

                await using var scope = _scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<TravelActionProcessor>();
                var processed = await processor.ProcessNextAsync(
                    LocalIdentity.LocalUserId,
                    LocalIdentity.LocalGameAccountId,
                    linked.Token);
                if (!processed)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    "Travel worker iteration failed with {ExceptionType}.",
                    exception.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
            finally
            {
                lock (_gate)
                {
                    _currentAction = null;
                }
            }
        }

        _logger.LogInformation("Travel worker stopped.");
    }
}
