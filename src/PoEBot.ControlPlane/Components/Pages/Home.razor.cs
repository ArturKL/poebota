using Microsoft.AspNetCore.Components;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Application.Services;
using PoEBot.ControlPlane.Services;
using PoEBot.Domain;

namespace PoEBot.ControlPlane.Components.Pages;

public partial class Home : ComponentBase, IDisposable
{
    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    private CancellationTokenSource? _refreshCts;
    private IReadOnlyList<SearchProfileListItem> _profiles = [];
    private bool _disposed;
    private string? _loadError;
    private string? _actionMessage;
    private string? _travelError;
    private string? _travelMessage;
    private string? _liveMessage;
    private bool _hasActiveTravel;
    private bool _browserBusy;
    private bool _manualLoginBusy;
    private BrowserSessionState _browserState = BrowserSessionState.NotRunning;
    private DateTimeOffset _nextBrowserPollAtUtc = DateTimeOffset.MinValue;

    [Inject]
    public SearchProfileService ProfilesService { get; set; } = default!;

    [Inject]
    public PollingWorker Worker { get; set; } = default!;

    [Inject]
    public TravelActionService TravelActions { get; set; } = default!;

    [Inject]
    public ITravelBrowserSession BrowserSession { get; set; } = default!;

    [Inject]
    public ITravelBrowserManualLauncher ManualBrowserLauncher { get; set; } = default!;

    [Inject]
    public TravelWorker TravelWorker { get; set; } = default!;

    [Inject]
    public LiveSearchWorker LiveWorker { get; set; } = default!;

    private bool IsDevToolsBrowserOpen =>
        _browserState is BrowserSessionState.SignedIn
            or BrowserSessionState.LoginRequired
            or BrowserSessionState.ChallengeRequired;

    private string LiveStatusText =>
        !LiveWorker.Enabled
            ? "остановлен"
            : LiveWorker.WaitingForBrowser
                ? "ждёт профиль Chrome"
                : LiveWorker.ActiveSubscriptions > 0
                    ? $"активен: {LiveWorker.ActiveSubscriptions}"
                    : "включён";

    protected override async Task OnInitializedAsync()
    {
        await ReloadAsync();
        _refreshCts = new CancellationTokenSource();
        _ = RefreshLoopAsync(_refreshCts.Token);
    }

    private async Task RefreshLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await ReloadAsync();
                await InvokeAsync(StateHasChanged);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Component disposed or circuit closed.
        }
    }

    private async Task ReloadAsync()
    {
        await _reloadGate.WaitAsync();
        try
        {
            _profiles = await ProfilesService.ListAsync(
                LocalIdentity.LocalUserId,
                CancellationToken.None);
            _hasActiveTravel = await TravelActions.GetActiveAsync(
                LocalIdentity.LocalUserId,
                LocalIdentity.LocalGameAccountId,
                CancellationToken.None) is not null;
            if (!_hasActiveTravel &&
                DateTimeOffset.UtcNow >= _nextBrowserPollAtUtc)
            {
                _nextBrowserPollAtUtc = DateTimeOffset.UtcNow.AddSeconds(2);
                try
                {
                    _browserState = await BrowserSession.GetStateAsync(
                        LocalIdentity.LocalGameAccountId,
                        CancellationToken.None);
                }
                catch (Exception)
                {
                    _browserState = BrowserSessionState.Unavailable;
                }
            }

            _loadError = null;
        }
        catch (Exception)
        {
            _loadError = "Не удалось загрузить состояние панели. Проверьте логи приложения и доступность локальной БД.";
        }
        finally
        {
            _reloadGate.Release();
        }
    }

    private async Task OpenManualLoginChromeAsync()
    {
        if (_manualLoginBusy || _browserBusy)
        {
            return;
        }

        _manualLoginBusy = true;
        _travelError = null;
        _travelMessage = null;
        try
        {
            var result = await ManualBrowserLauncher.OpenWithoutDevToolsAsync(
                LocalIdentity.LocalGameAccountId,
                CancellationToken.None);
            switch (result)
            {
                case ManualBrowserLaunchResult.Started:
                    _travelMessage =
                        "Chrome открыт без DevTools. Пройдите Cloudflare и войдите вручную. Затем полностью закройте окно Chrome и нажмите «Открыть профиль Chrome с DevTools».";
                    break;
                case ManualBrowserLaunchResult.ChromeNotFound:
                    _travelError =
                        "Chrome не найден. Установите Google Chrome или укажите путь в Travel:Browser:ChromeExecutablePath.";
                    break;
                case ManualBrowserLaunchResult.ProfileRootNotConfigured:
                    _travelError = "Не настроен каталог управляемого профиля Chrome.";
                    break;
                default:
                    _travelError = "Не удалось открыть Chrome без DevTools. Подробности — в локальных логах.";
                    break;
            }
        }
        catch (Exception)
        {
            _travelError = "Не удалось открыть Chrome без DevTools. Подробности — в локальных логах.";
        }
        finally
        {
            _manualLoginBusy = false;
        }
    }

    private async Task OpenBrowserProfileAsync()
    {
        if (_browserBusy)
        {
            return;
        }

        _browserBusy = true;
        _travelError = null;
        _travelMessage = null;
        try
        {
            _browserState = await BrowserSession.OpenAsync(
                LocalIdentity.LocalGameAccountId,
                CancellationToken.None);
            _nextBrowserPollAtUtc = DateTimeOffset.UtcNow.AddSeconds(2);
            _travelMessage = _browserState switch
            {
                BrowserSessionState.LoginRequired =>
                    "Профиль Chrome с DevTools открыт, но вход не найден. Закройте это окно, нажмите «Открыть Chrome без DevTools для входа», войдите вручную, полностью закройте окно и повторите запуск с DevTools.",
                BrowserSessionState.ChallengeRequired =>
                    "Cloudflare требует проверку. Закройте окно с DevTools, нажмите «Открыть Chrome без DevTools для входа», пройдите проверку и войдите вручную, затем закройте окно и повторите запуск с DevTools.",
                BrowserSessionState.SignedIn =>
                    "Профиль Chrome с DevTools открыт, вход выполнен. Можно запускать проверку перехода.",
                BrowserSessionState.ProfileLocked =>
                    "Профиль Chrome уже открыт другим процессом. Если открыт Chrome без DevTools, полностью закройте его окна и повторите запуск с DevTools.",
                _ => "Профиль Chrome с DevTools не удалось открыть. Если открыт Chrome без DevTools с этим профилем, закройте все его окна; подробности — в локальных логах.",
            };
            await ReloadAsync();
        }
        catch (Exception)
        {
            _browserState = BrowserSessionState.Unavailable;
            _travelError = "Не удалось открыть отдельный профиль Chrome. Подробности — в локальных логах.";
        }
        finally
        {
            _browserBusy = false;
        }
    }

    private async Task StopTravelAsync()
    {
        _travelError = null;
        _travelMessage = TravelWorker.RequestStop()
            ? "Запрошена остановка текущего действия. Если запрос уже отправлен, его результат может остаться неопределённым."
            : "Сейчас нет выполняемого действия для остановки.";
        await ReloadAsync();
    }

    private async Task SetAutoPollingAsync(bool enabled)
    {
        Worker.SetAutoPolling(enabled);
        _actionMessage = enabled
            ? "Автоопрос включён."
            : "Автоопрос остановлен. Ручная синхронизация остаётся доступна.";
        await ReloadAsync();
    }

    private async Task SetLiveSearchAsync(bool enabled)
    {
        LiveWorker.SetEnabled(enabled);
        _liveMessage = enabled
            ? "Live search включён. Для подключения нужен открытый авторизованный профиль Chrome с DevTools."
            : "Live search остановлен.";
        await ReloadAsync();
    }

    private string ProfileLabel(SearchProfileId id)
    {
        var profile = _profiles.FirstOrDefault(item => item.Profile.Id == id);
        return profile is null ? id.Value.ToString()[..8] : $"«{profile.Profile.Name}»";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        _reloadGate.Dispose();
        GC.SuppressFinalize(this);
    }
}
