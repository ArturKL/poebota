using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Trade.Browser;

public sealed class ChromeLiveTradeClient : ITradeLiveClient
{
    private const string NewSiteSourceId = "pathofexile2";
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly ChromeTravelBrowser _browser;
    private readonly ChromeTravelBrowserOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<ChromeLiveTradeClient> _logger;

    public ChromeLiveTradeClient(
        ChromeTravelBrowser browser,
        ChromeTravelBrowserOptions options,
        TimeProvider time,
        ILogger<ChromeLiveTradeClient> logger)
    {
        _browser = browser;
        _options = options;
        _time = time;
        _logger = logger;
    }

    public async IAsyncEnumerable<TradeLiveSignal> WatchAsync(
        TradeLiveWatchRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var liveUri = BuildLiveUri(_options, request);

        var state = await _browser.GetStateAsync(request.AccountId, cancellationToken);
        if (state != BrowserSessionState.SignedIn)
        {
            throw MapUnavailable(state);
        }

        var key = "live-" + Guid.NewGuid().ToString("N");
        var authenticatedLogged = false;
        string? lastWarning = null;
        try
        {
            try
            {
                await _browser.ExecuteWithOpenPageAsync(
                    request.AccountId,
                    page => page.EvaluateAsync<string>(
                        StartLiveScript,
                        new { key, url = liveUri.AbsoluteUri }),
                    cancellationToken);
            }
            catch (PlaywrightException exception)
            {
                throw new TradeLiveClientException(
                    "Не удалось открыть live-подписку в управляемом Chrome.",
                    TradeLiveFailureKind.BrowserUnavailable,
                    innerException: exception);
            }

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(PollInterval, _time, cancellationToken);

                LivePollSnapshot? snapshot;
                try
                {
                    var raw = await _browser.ExecuteWithOpenPageAsync(
                        request.AccountId,
                        page => page.EvaluateAsync<string>(PollLiveScript, new { key }),
                        cancellationToken);
                    snapshot = JsonSerializer.Deserialize<LivePollSnapshot>(raw, JsonOptions);
                }
                catch (PlaywrightException exception)
                {
                    throw new TradeLiveClientException(
                        "Окно управляемого Chrome стало недоступно.",
                        TradeLiveFailureKind.ConnectionClosed,
                        innerException: exception);
                }
                catch (JsonException exception)
                {
                    throw new TradeLiveClientException(
                        "Live search вернул некорректное состояние.",
                        TradeLiveFailureKind.ProtocolError,
                        innerException: exception);
                }

                if (snapshot is null || !snapshot.Exists)
                {
                    throw new TradeLiveClientException(
                        "Live-подписка потеряна после перезагрузки или закрытия страницы.",
                        TradeLiveFailureKind.ConnectionClosed);
                }

                if (!string.IsNullOrWhiteSpace(snapshot.LastError) &&
                    !string.Equals(snapshot.LastError, lastWarning, StringComparison.Ordinal))
                {
                    lastWarning = snapshot.LastError;
                    _logger.LogWarning(
                        "Live search for source {SourceId} reported an error: {Error}",
                        request.SourceId.Value,
                        snapshot.LastError);
                }

                if (snapshot.Authenticated && !authenticatedLogged)
                {
                    authenticatedLogged = true;
                    _logger.LogInformation(
                        "Live search WebSocket authenticated for source {SourceId}, league {LeagueId}.",
                        request.SourceId.Value,
                        request.LeagueId.Value);
                }

                if (snapshot.NewListings > 0)
                {
                    yield return new TradeLiveSignal(snapshot.NewListings);
                }

                if (snapshot.Status == "rate-limited" || snapshot.CloseCode == 1013)
                {
                    throw new TradeLiveClientException(
                        "Live search ограничен сервером из-за rate limit.",
                        TradeLiveFailureKind.RateLimited,
                        snapshot.CloseCode);
                }

                if (snapshot.Status == "auth-timeout")
                {
                    throw new TradeLiveClientException(
                        "Live search не подтвердил авторизацию.",
                        TradeLiveFailureKind.LoginRequired,
                        snapshot.CloseCode);
                }

                if (snapshot.Closed || snapshot.Status == "closed")
                {
                    throw new TradeLiveClientException(
                        "Соединение live search закрыто.",
                        TradeLiveFailureKind.ConnectionClosed,
                        snapshot.CloseCode);
                }
            }
        }
        finally
        {
            await TryStopAsync(request.AccountId, key);
        }
    }

    internal static Uri BuildLiveUri(
        ChromeTravelBrowserOptions options,
        TradeLiveWatchRequest request)
    {
        if (!string.Equals(request.SourceId.Value, NewSiteSourceId, StringComparison.Ordinal))
        {
            throw new TradeLiveClientException(
                "Live search пока поддерживается только для source pathofexile2.",
                TradeLiveFailureKind.UnsupportedSource);
        }

        if (string.IsNullOrWhiteSpace(request.SearchState))
        {
            throw new TradeLiveClientException(
                "Для live search нужен непустой идентификатор поиска.",
                TradeLiveFailureKind.ProtocolError);
        }

        var site = options.SiteBaseUri;
        if (site is null || !site.IsAbsoluteUri)
        {
            throw new TradeLiveClientException(
                "Адрес торгового сайта для live search не настроен.",
                TradeLiveFailureKind.ProtocolError);
        }

        var scheme = site.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? "wss"
            : "ws";
        var builder = new UriBuilder(site)
        {
            Scheme = scheme,
            Path = $"/api/trade/live/poe2/{Uri.EscapeDataString(request.LeagueId.Value)}/{Uri.EscapeDataString(request.SearchState)}",
            Query = string.Empty,
            Fragment = string.Empty,
        };
        if (site.IsDefaultPort)
        {
            builder.Port = -1;
        }

        return builder.Uri;
    }

    private async Task TryStopAsync(GameAccountId accountId, string key)
    {
        try
        {
            using var timeout = new CancellationTokenSource(StopTimeout);
            await _browser.ExecuteWithOpenPageAsync(
                accountId,
                page => page.EvaluateAsync<bool>(StopLiveScript, new { key }),
                timeout.Token);
        }
        catch (Exception)
        {
            // The page or browser may already be closed during shutdown.
        }
    }

    private static TradeLiveClientException MapUnavailable(BrowserSessionState state) =>
        state switch
        {
            BrowserSessionState.LoginRequired => new TradeLiveClientException(
                "Для live search требуется вход в управляемый профиль Chrome.",
                TradeLiveFailureKind.LoginRequired),
            BrowserSessionState.ChallengeRequired => new TradeLiveClientException(
                "В управляемом Chrome требуется вручную пройти Cloudflare.",
                TradeLiveFailureKind.ChallengeRequired),
            BrowserSessionState.NotRunning => new TradeLiveClientException(
                "Профиль Chrome не запущен; live search не может подключиться.",
                TradeLiveFailureKind.BrowserUnavailable),
            BrowserSessionState.ProfileLocked => new TradeLiveClientException(
                "Профиль Chrome занят другим процессом.",
                TradeLiveFailureKind.BrowserUnavailable),
            _ => new TradeLiveClientException(
                "Управляемый Chrome недоступен для live search.",
                TradeLiveFailureKind.BrowserUnavailable),
        };

    private const string StartLiveScript = """
        async (arg) => {
          const registry = window.__poebotaLive || (window.__poebotaLive = {});
          const previous = registry[arg.key];
          if (previous) {
            try { previous.socket?.close(); } catch {}
            delete registry[arg.key];
          }

          const controller = {
            status: 'connecting',
            authenticated: false,
            finished: false,
            closed: false,
            closeCode: null,
            lastError: null,
            pendingNewListings: 0,
            socket: null
          };

          const fail = (message) => {
            if (!controller.lastError) controller.lastError = String(message).slice(0, 300);
          };

          const stop = (status, message) => {
            if (controller.finished) return;
            controller.finished = true;
            controller.closed = true;
            controller.status = status;
            if (message) fail(message);
            try { controller.socket?.close(); } catch {}
          };

          const socket = new WebSocket(arg.url);
          controller.socket = socket;
          let authTimer = setTimeout(() => {
            if (!controller.authenticated) {
              stop('auth-timeout', 'Live search did not authenticate within 20 seconds.');
            }
          }, 20000);

          socket.onopen = () => {
            if (!controller.finished) controller.status = 'connected';
          };

          socket.onmessage = (event) => {
            if (controller.finished || typeof event.data !== 'string') return;
            let message;
            try {
              message = JSON.parse(event.data);
            } catch {
              fail('Некорректный кадр live search.');
              return;
            }

            if (message.auth) {
              controller.authenticated = true;
              controller.status = 'searching';
              if (authTimer) {
                clearTimeout(authTimer);
                authTimer = null;
              }
              return;
            }

            if (message.debug) return;

            if (message.count && typeof message.result === 'string') {
              controller.pendingNewListings += message.count;
            }
          };

          socket.onerror = () => fail('Ошибка WebSocket live search.');

          socket.onclose = (event) => {
            if (authTimer) {
              clearTimeout(authTimer);
              authTimer = null;
            }
            controller.closeCode = event.code;
            if (controller.finished) return;
            controller.finished = true;
            controller.closed = true;
            controller.status = event.code === 1013 ? 'rate-limited' : 'closed';
            if (event.code === 1013) fail('Rate limiting is active for your account.');
          };

          registry[arg.key] = controller;
          return JSON.stringify({ started: true });
        }
        """;

    private const string PollLiveScript = """
        (arg) => {
          const registry = window.__poebotaLive;
          const controller = registry && registry[arg.key];
          if (!controller) return JSON.stringify({ exists: false });

          const newListings = controller.pendingNewListings;
          controller.pendingNewListings = 0;
          return JSON.stringify({
            exists: true,
            status: controller.status,
            authenticated: controller.authenticated,
            closed: controller.closed,
            closeCode: controller.closeCode,
            lastError: controller.lastError,
            newListings
          });
        }
        """;

    private const string StopLiveScript = """
        (arg) => {
          const registry = window.__poebotaLive;
          const controller = registry && registry[arg.key];
          if (!controller) return false;

          controller.finished = true;
          controller.closed = true;
          controller.pendingNewListings = 0;
          try { controller.socket?.close(); } catch {}
          delete registry[arg.key];
          if (Object.keys(registry).length === 0) delete window.__poebotaLive;
          return true;
        }
        """;

    private sealed class LivePollSnapshot
    {
        public bool Exists { get; set; }
        public string Status { get; set; } = string.Empty;
        public bool Authenticated { get; set; }
        public bool Closed { get; set; }
        public int? CloseCode { get; set; }
        public string? LastError { get; set; }
        public int NewListings { get; set; }
    }
}
