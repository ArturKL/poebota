using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Trade.Browser;

public sealed class ChromeTravelBrowserOptions
{
    public string ProfileRoot { get; set; } = string.Empty;
    public Uri SiteBaseUri { get; set; } = new("https://pathofexile2.com/");
    public string ChromeExecutablePath { get; set; } = string.Empty;
    public int RequestTimeoutSeconds { get; set; } = 20;
    public int NavigationTimeoutSeconds { get; set; } = 30;
}

public sealed class ChromeTravelBrowser : ITravelBrowserSession, ITravelRequestExecutor, IAsyncDisposable
{
    private static readonly TimeSpan SessionReadyTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SessionReadyPollInterval = TimeSpan.FromMilliseconds(200);

    private const string SearchScript = """
        async (arg) => {
          const search = await fetch('/api/trade/search/poe2/' + encodeURIComponent(arg.league), {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
              'Content-Type': 'application/json',
              'Accept': 'application/json',
              'X-Requested-With': 'XMLHttpRequest'
            },
            body: JSON.stringify(arg.body),
            signal: AbortSignal.timeout(arg.timeoutMs)
          });
          const searchText = await search.text();
          if (!search.ok) return JSON.stringify({ stage: 'search', status: search.status, body: searchText, url: search.url });
          let searchJson;
          try { searchJson = JSON.parse(searchText); } catch { return JSON.stringify({ stage: 'search', status: search.status, body: searchText, url: search.url }); }
          if (!searchJson || typeof searchJson.id !== 'string' || !Array.isArray(searchJson.result)) {
            return JSON.stringify({ stage: 'search', status: search.status, body: searchText, url: search.url });
          }
          const fetchUrl = '/api/trade/fetch/' + encodeURIComponent(arg.listingId) + '?query=' + encodeURIComponent(searchJson.id) + '&realm=poe2';
          const item = await fetch(fetchUrl, {
            method: 'GET',
            credentials: 'same-origin',
            headers: {
              'Accept': 'application/json',
              'X-Requested-With': 'XMLHttpRequest'
            },
            signal: AbortSignal.timeout(arg.timeoutMs)
          });
          const itemText = await item.text();
          return JSON.stringify({ stage: 'fetch', status: item.status, body: itemText, url: item.url });
        }
        """;

    private const string SessionScript = """
        () => {
          const text = (document.body && document.body.innerText) ? document.body.innerText : '';
          const links = Array.from(document.querySelectorAll('a'));
          const hasLogin = links.some(a => /log\s*in|sign\s*in/i.test((a.innerText || '') + ' ' + (a.getAttribute('href') || '')));
          const hasLogout = links.some(a => /log\s*out|sign\s*out/i.test((a.innerText || '') + ' ' + (a.getAttribute('href') || '')));
          const hasProfileLink = links.some(a => /view-profile|account\//i.test(a.getAttribute('href') || ''));
          const hasAccountBar = Array.from(document.querySelectorAll('.account-bar__title-style[data-text]'))
            .some(el => /#\d{3,5}$/.test((el.getAttribute('data-text') || '').trim()));
          return JSON.stringify({
            title: document.title || '',
            text: text.slice(0, 6000),
            hasLogin,
            hasLogout,
            hasProfileLink,
            hasAccountBar
          });
        }
        """;

    private const string TravelRequestScript = """
        async (arg) => {
          const payload = arg.withContinue
            ? { token: arg.token, continue: arg.continueToken }
            : { token: arg.token };
          const response = await fetch('/api/trade/whisper', {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
              'Content-Type': 'application/json',
              'Accept': 'application/json',
              'X-Requested-With': 'XMLHttpRequest'
            },
            body: JSON.stringify(payload),
            signal: AbortSignal.timeout(arg.timeoutMs)
          });
          const text = await response.text();
          return JSON.stringify({ status: response.status, body: text, url: response.url });
        }
        """;

    private readonly ChromeTravelBrowserOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<ChromeTravelBrowser> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<TravelActionId, PreparedTravelContext> _prepared = [];
    private IPlaywright? _playwright;
    private IBrowserContext? _context;
    private IPage? _page;
    private GameAccountId? _accountId;

    public ChromeTravelBrowser(
        ChromeTravelBrowserOptions options,
        TimeProvider time,
        ILogger<ChromeTravelBrowser> logger)
    {
        _options = options;
        _time = time;
        _logger = logger;
    }

    public async Task<BrowserSessionState> GetStateAsync(
        GameAccountId accountId,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_context is null || _context.IsClosed || _accountId != accountId)
            {
                return _context is not null && _accountId != accountId
                    ? BrowserSessionState.Unavailable
                    : BrowserSessionState.NotRunning;
            }

            return await ReadSessionStateAsync(cancellationToken);
        }
        catch (PlaywrightException exception)
        {
            _logger.LogWarning(
                "Browser state check failed with {ExceptionType}: {Message}",
                exception.GetType().Name,
                exception.Message);
            return BrowserSessionState.Unavailable;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<BrowserSessionState> OpenAsync(
        GameAccountId accountId,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_accountId is not null && _accountId != accountId)
            {
                return BrowserSessionState.Unavailable;
            }

            if (_context is null || _context.IsClosed)
            {
                await LaunchAsync(accountId, cancellationToken);
            }

            return await ReadSessionStateAsync(cancellationToken);
        }
        catch (PlaywrightException exception) when (IsProfileLock(exception))
        {
            return BrowserSessionState.ProfileLocked;
        }
        catch (PlaywrightException exception)
        {
            _logger.LogWarning(
                "Managed Chrome profile open failed with {ExceptionType}: {Message}",
                exception.GetType().Name,
                exception.Message);
            return BrowserSessionState.Unavailable;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(
                "Managed Chrome profile open failed with {ExceptionType}: {Message}",
                exception.GetType().Name,
                exception.Message);
            return BrowserSessionState.Unavailable;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<TravelPreparationResult> PrepareAsync(
        TravelAction action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_prepared.ContainsKey(action.Id))
            {
                return Stopped(TravelStopCode.ProtocolError);
            }

            if (_context is null || _context.IsClosed || _accountId != action.AccountId)
            {
                return Stopped(TravelStopCode.BrowserUnavailable);
            }

            var session = await ReadSessionStateAsync(cancellationToken);
            if (session != BrowserSessionState.SignedIn)
            {
                return Stopped(MapSessionStopCode(session));
            }

            JsonDocument queryDocument;
            try
            {
                queryDocument = JsonDocument.Parse(action.QueryJson);
            }
            catch (JsonException)
            {
                return Stopped(TravelStopCode.ProtocolError);
            }

            using (queryDocument)
            {
                if (queryDocument.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Stopped(TravelStopCode.ProtocolError);
                }

                var body = JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    ["query"] = queryDocument.RootElement,
                    ["sort"] = new Dictionary<string, string> { ["indexed"] = "desc" },
                });
                var page = await EnsurePageAsync(cancellationToken);
                var timeoutMs = TimeoutMs();
                var raw = await page.EvaluateAsync<string>(
                    SearchScript,
                    new
                    {
                        league = action.ExpectedOffer.LeagueId.Value,
                        listingId = action.ExpectedOffer.ListingId.Value,
                        body = JsonSerializer.Deserialize<JsonElement>(body),
                        timeoutMs,
                    });
                var result = Deserialize<PageFetchResult>(raw);
                if (result is null)
                {
                    return Stopped(TravelStopCode.ProtocolError);
                }

                if (result.Stage == "search")
                {
                    return Stopped(MapReadFailure(result.Status, result.Url, result.Body));
                }

                if (result.Stage != "fetch")
                {
                    return Stopped(TravelStopCode.ProtocolError);
                }

                if (result.Status != 200)
                {
                    return Stopped(MapReadFailure(result.Status, result.Url, result.Body));
                }

                if (IsLoginRedirect(result.Url) || LooksLikeChallenge(result.Body))
                {
                    return Stopped(IsLoginRedirect(result.Url)
                        ? TravelStopCode.LoginRequired
                        : TravelStopCode.ChallengeRequired);
                }

                JsonDocument fetchDocument;
                try
                {
                    fetchDocument = JsonDocument.Parse(result.Body);
                }
                catch (JsonException)
                {
                    return Stopped(TravelStopCode.ProtocolError);
                }

                using (fetchDocument)
                {
                    if (!TryParseFetchedListing(fetchDocument.RootElement, action, out var freshOffer, out var token))
                    {
                        return Stopped(TravelStopCode.OfferMissing);
                    }

                    if (string.IsNullOrWhiteSpace(token))
                    {
                        return Stopped(TravelStopCode.TokenMissing);
                    }

                    var expiresAt = TryReadJwtExpiry(token);
                    if (expiresAt is null)
                    {
                        return Stopped(TravelStopCode.TokenInvalid);
                    }

                    if (expiresAt.Value <= _time.GetUtcNow())
                    {
                        return Stopped(TravelStopCode.TokenExpired);
                    }

                    _prepared[action.Id] = new PreparedTravelContext(
                        action.Id,
                        token,
                        expiresAt.Value,
                        continueToken: null);
                    return new TravelPreparationResult(
                        TravelPreparationOutcome.Ready,
                        new PreparedTravelListing(freshOffer, expiresAt.Value),
                        TravelStopCode.None);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (PlaywrightException)
        {
            return Stopped(TravelStopCode.BrowserUnavailable);
        }
        catch (JsonException)
        {
            return Stopped(TravelStopCode.ProtocolError);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<InitialTravelRequestResult> SendInitialAsync(
        TravelActionId actionId,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_prepared.TryGetValue(actionId, out var prepared))
            {
                return new InitialTravelRequestResult(
                    InitialTravelRequestKind.NotSent,
                    TravelStopCode.BrowserUnavailable);
            }

            if (prepared.InitialAttempted)
            {
                return new InitialTravelRequestResult(
                    InitialTravelRequestKind.Unknown,
                    TravelStopCode.ProtocolError);
            }

            if (prepared.ExpiresAtUtc <= _time.GetUtcNow())
            {
                _prepared.Remove(actionId);
                return new InitialTravelRequestResult(
                    InitialTravelRequestKind.NotSent,
                    TravelStopCode.TokenExpired);
            }

            prepared.InitialAttempted = true;
            if (_context is null || _context.IsClosed)
            {
                _prepared.Remove(actionId);
                return new InitialTravelRequestResult(
                    InitialTravelRequestKind.Unknown,
                    TravelStopCode.BrowserUnavailable);
            }

            PageFetchResult? result;
            try
            {
                var page = await EnsurePageAsync(cancellationToken);
                var raw = await page.EvaluateAsync<string>(
                    TravelRequestScript,
                    new
                    {
                        token = prepared.HideoutToken,
                        withContinue = false,
                        continueToken = (string?)null,
                        timeoutMs = TimeoutMs(),
                    });
                result = Deserialize<PageFetchResult>(raw);
            }
            catch (PlaywrightException)
            {
                result = null;
            }

            if (result is null)
            {
                _prepared.Remove(actionId);
                return new InitialTravelRequestResult(
                    InitialTravelRequestKind.Unknown,
                    TravelStopCode.ProtocolError);
            }

            var classification = ClassifyTravelResponse(result);
            if (classification.Kind == TravelResponseKind.Accepted)
            {
                _prepared.Remove(actionId);
                return new InitialTravelRequestResult(
                    InitialTravelRequestKind.Accepted,
                    TravelStopCode.None);
            }

            if (classification.Kind == TravelResponseKind.InDemand &&
                !string.IsNullOrWhiteSpace(classification.ContinueToken))
            {
                prepared.ContinueToken = classification.ContinueToken;
                return new InitialTravelRequestResult(
                    InitialTravelRequestKind.InDemand,
                    TravelStopCode.None);
            }

            _prepared.Remove(actionId);
            return classification.Kind switch
            {
                TravelResponseKind.NotSent => new InitialTravelRequestResult(
                    InitialTravelRequestKind.NotSent,
                    classification.StopCode),
                TravelResponseKind.DefiniteRejection => new InitialTravelRequestResult(
                    InitialTravelRequestKind.Rejected,
                    classification.StopCode),
                _ => new InitialTravelRequestResult(
                    InitialTravelRequestKind.Unknown,
                    classification.StopCode),
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ContinueTravelRequestResult> SendContinueAsync(
        TravelActionId actionId,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!_prepared.TryGetValue(actionId, out var prepared) ||
                string.IsNullOrWhiteSpace(prepared.ContinueToken))
            {
                return new ContinueTravelRequestResult(
                    ContinueTravelRequestKind.NotSent,
                    TravelStopCode.BrowserUnavailable);
            }

            if (prepared.ContinueAttempted)
            {
                return new ContinueTravelRequestResult(
                    ContinueTravelRequestKind.Unknown,
                    TravelStopCode.ProtocolError);
            }

            if (prepared.ExpiresAtUtc <= _time.GetUtcNow())
            {
                _prepared.Remove(actionId);
                return new ContinueTravelRequestResult(
                    ContinueTravelRequestKind.NotSent,
                    TravelStopCode.TokenExpired);
            }

            prepared.ContinueAttempted = true;
            PageFetchResult? result;
            try
            {
                var page = await EnsurePageAsync(cancellationToken);
                var raw = await page.EvaluateAsync<string>(
                    TravelRequestScript,
                    new
                    {
                        token = prepared.HideoutToken,
                        withContinue = true,
                        continueToken = prepared.ContinueToken,
                        timeoutMs = TimeoutMs(),
                    });
                result = Deserialize<PageFetchResult>(raw);
            }
            catch (PlaywrightException)
            {
                result = null;
            }

            _prepared.Remove(actionId);
            if (result is null)
            {
                return new ContinueTravelRequestResult(
                    ContinueTravelRequestKind.Unknown,
                    TravelStopCode.ProtocolError);
            }

            var classification = ClassifyTravelResponse(result);
            return classification.Kind switch
            {
                TravelResponseKind.Accepted => new ContinueTravelRequestResult(
                    ContinueTravelRequestKind.Accepted,
                    TravelStopCode.None),
                TravelResponseKind.InDemand => new ContinueTravelRequestResult(
                    ContinueTravelRequestKind.InDemandAgain,
                    TravelStopCode.InDemandAgain),
                TravelResponseKind.NotSent => new ContinueTravelRequestResult(
                    ContinueTravelRequestKind.NotSent,
                    classification.StopCode),
                TravelResponseKind.DefiniteRejection => new ContinueTravelRequestResult(
                    ContinueTravelRequestKind.Rejected,
                    classification.StopCode),
                _ => new ContinueTravelRequestResult(
                    ContinueTravelRequestKind.Unknown,
                    classification.StopCode),
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AbandonAsync(TravelActionId actionId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _prepared.Remove(actionId);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _prepared.Clear();
            if (_context is not null)
            {
                await _context.CloseAsync();
            }

            _playwright?.Dispose();
            _context = null;
            _page = null;
            _playwright = null;
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    internal async Task<T> ExecuteWithOpenPageAsync<T>(
        GameAccountId accountId,
        Func<IPage, Task<T>> action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_context is null || _context.IsClosed)
            {
                throw new PlaywrightException("The managed Chrome profile is not running.");
            }

            if (_accountId != accountId)
            {
                throw new InvalidOperationException("The managed Chrome profile belongs to another game account.");
            }

            var page = await EnsurePageAsync(cancellationToken);
            return await action(page);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task LaunchAsync(GameAccountId accountId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(_options.ProfileRoot))
        {
            throw new InvalidOperationException("Travel browser profile root is not configured.");
        }

        var profileDirectory = Path.Combine(_options.ProfileRoot, accountId.Value.ToString("N"));
        Directory.CreateDirectory(profileDirectory);
        _playwright ??= await Playwright.CreateAsync();
        var launch = new BrowserTypeLaunchPersistentContextOptions
        {
            Headless = false,
            ViewportSize = null,
            ChromiumSandbox = true,
            Args = ["--no-first-run", "--no-default-browser-check"],
        };
        if (!string.IsNullOrWhiteSpace(_options.ChromeExecutablePath))
        {
            launch.ExecutablePath = _options.ChromeExecutablePath;
        }
        else
        {
            launch.Channel = "chrome";
        }

        _context = await _playwright.Chromium.LaunchPersistentContextAsync(profileDirectory, launch);
        _page = _context.Pages.FirstOrDefault();
        _accountId = accountId;
        await EnsurePageAsync(cancellationToken);
    }

    private async Task<IPage> EnsurePageAsync(CancellationToken cancellationToken)
    {
        if (_context is null || _context.IsClosed)
        {
            throw new PlaywrightException("The managed browser profile is not running.");
        }

        _page ??= _context.Pages.FirstOrDefault() ?? await _context.NewPageAsync();
        if (_page.IsClosed)
        {
            _page = await _context.NewPageAsync();
        }

        var tradeUri = new Uri(_options.SiteBaseUri, "trade/").ToString();
        if (!_page.Url.StartsWith(tradeUri.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) &&
            !_page.Url.StartsWith(_options.SiteBaseUri.ToString().TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
        {
            await _page.GotoAsync(
                tradeUri,
                new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded,
                    Timeout = checked(Math.Max(1, _options.NavigationTimeoutSeconds) * 1000),
                });
        }

        return _page;
    }

    private async Task<BrowserSessionState> ReadSessionStateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = await EnsurePageAsync(cancellationToken);
        var snapshot = await ReadSessionSnapshotAsync(page, cancellationToken);
        if (snapshot is null)
        {
            return BrowserSessionState.Unavailable;
        }

        if (LooksLikeChallenge(snapshot.Title) || LooksLikeChallenge(snapshot.Text))
        {
            return BrowserSessionState.ChallengeRequired;
        }

        if (snapshot.HasLogout || snapshot.HasProfileLink || snapshot.HasAccountBar)
        {
            return BrowserSessionState.SignedIn;
        }

        if (snapshot.HasLogin || string.IsNullOrWhiteSpace(snapshot.Text))
        {
            return BrowserSessionState.LoginRequired;
        }

        return BrowserSessionState.LoginRequired;
    }

    private async Task<SessionSnapshot?> ReadSessionSnapshotAsync(
        IPage page,
        CancellationToken cancellationToken)
    {
        var deadline = _time.GetUtcNow() + SessionReadyTimeout;
        while (true)
        {
            var raw = await page.EvaluateAsync<string>(SessionScript);
            var snapshot = Deserialize<SessionSnapshot>(raw);
            if (snapshot is null || IsSessionReady(snapshot) || _time.GetUtcNow() >= deadline)
            {
                return snapshot;
            }

            await Task.Delay(SessionReadyPollInterval, _time, cancellationToken);
        }
    }

    private static bool IsSessionReady(SessionSnapshot snapshot) =>
        snapshot.HasLogin ||
        snapshot.HasLogout ||
        snapshot.HasProfileLink ||
        snapshot.HasAccountBar ||
        LooksLikeChallenge(snapshot.Title) ||
        LooksLikeChallenge(snapshot.Text);

    private static bool TryParseFetchedListing(
        JsonElement root,
        TravelAction action,
        out OfferSnapshot offer,
        out string? token)
    {
        offer = default!;
        token = null;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("result", out var result) ||
            result.ValueKind != JsonValueKind.Array ||
            result.GetArrayLength() == 0)
        {
            return false;
        }

        var element = result[0];
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty("item", out var item) ||
            item.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty("listing", out var listing) ||
            listing.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        Money? price = null;
        if (listing.TryGetProperty("price", out var priceElement) &&
            priceElement.ValueKind == JsonValueKind.Object &&
            priceElement.TryGetProperty("amount", out var amountElement) &&
            amountElement.TryGetDecimal(out var amount) &&
            amount > 0 &&
            priceElement.TryGetProperty("currency", out var currencyElement) &&
            currencyElement.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(currencyElement.GetString()))
        {
            price = new Money(amount, new CurrencyId(currencyElement.GetString()!));
        }

        GoldAmount? fee = null;
        if (listing.TryGetProperty("fee", out var feeElement) &&
            feeElement.TryGetInt64(out var feeValue) &&
            feeValue >= 0)
        {
            fee = new GoldAmount(feeValue);
        }

        DateTimeOffset? indexedAt = null;
        if (listing.TryGetProperty("indexed", out var indexedElement) &&
            indexedElement.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(
                indexedElement.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var indexed))
        {
            indexedAt = indexed;
        }

        var seller = listing.TryGetProperty("account", out var account) && account.ValueKind == JsonValueKind.Object
            ? GetString(account, "name")
            : null;
        var listingId = GetString(element, "id");
        if (string.IsNullOrWhiteSpace(listingId))
        {
            return false;
        }

        offer = new OfferSnapshot
        {
            SourceId = action.ExpectedOffer.SourceId,
            LeagueId = action.ExpectedOffer.LeagueId,
            ListingId = new ListingId(listingId),
            ItemName = GetString(item, "name"),
            BaseType = GetString(item, "baseType") ?? GetString(item, "typeLine"),
            Price = price,
            GoldFee = fee,
            Seller = seller,
            Method = GetString(listing, "method"),
            IndexedAt = indexedAt,
        };
        token = GetString(listing, "hideout_token");
        return true;
    }

    private TravelResponseClassification ClassifyTravelResponse(PageFetchResult result)
    {
        if (result.Status == 200 && !LooksLikeChallenge(result.Body) && !IsLoginRedirect(result.Url))
        {
            try
            {
                using var document = JsonDocument.Parse(result.Body);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return Unknown();
                }

                if (document.RootElement.TryGetProperty("success", out var success) &&
                    success.ValueKind == JsonValueKind.True)
                {
                    return new TravelResponseClassification(TravelResponseKind.Accepted, TravelStopCode.None, null);
                }

                if (document.RootElement.TryGetProperty("continue", out var continueElement) &&
                    continueElement.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(continueElement.GetString()))
                {
                    return new TravelResponseClassification(
                        TravelResponseKind.InDemand,
                        TravelStopCode.None,
                        continueElement.GetString());
                }

                return Unknown();
            }
            catch (JsonException)
            {
                return Unknown();
            }
        }

        if (IsLoginRedirect(result.Url))
        {
            return new TravelResponseClassification(
                TravelResponseKind.DefiniteRejection,
                TravelStopCode.LoginRequired,
                null);
        }

        if (result.Status == 401)
        {
            return new TravelResponseClassification(
                TravelResponseKind.DefiniteRejection,
                TravelStopCode.SessionUnavailable,
                null);
        }

        if (result.Status == 403)
        {
            return new TravelResponseClassification(
                TravelResponseKind.DefiniteRejection,
                TravelStopCode.ChallengeRequired,
                null);
        }

        if (result.Status == 429)
        {
            return new TravelResponseClassification(
                TravelResponseKind.DefiniteRejection,
                TravelStopCode.RateLimited,
                null);
        }

        if (result.Status == 400)
        {
            var code = result.Body.Contains("must be in game", StringComparison.OrdinalIgnoreCase)
                ? TravelStopCode.AccountMismatch
                : TravelStopCode.ServerRejected;
            return new TravelResponseClassification(
                TravelResponseKind.DefiniteRejection,
                code,
                null);
        }

        if (result.Status is >= 400 and < 500)
        {
            return new TravelResponseClassification(
                TravelResponseKind.DefiniteRejection,
                TravelStopCode.ServerRejected,
                null);
        }

        return Unknown();
    }

    private TravelStopCode MapReadFailure(int status, string? url, string body)
    {
        if (IsLoginRedirect(url))
        {
            return TravelStopCode.LoginRequired;
        }

        return status switch
        {
            401 => TravelStopCode.SessionUnavailable,
            403 => LooksLikeChallenge(body) ? TravelStopCode.ChallengeRequired : TravelStopCode.SessionUnavailable,
            429 => TravelStopCode.RateLimited,
            400 => body.Contains("Invalid Query", StringComparison.OrdinalIgnoreCase)
                ? TravelStopCode.OfferMissing
                : TravelStopCode.ServerRejected,
            _ => TravelStopCode.ProtocolError,
        };
    }

    private static TravelStopCode MapSessionStopCode(BrowserSessionState state) =>
        state switch
        {
            BrowserSessionState.LoginRequired => TravelStopCode.LoginRequired,
            BrowserSessionState.ChallengeRequired => TravelStopCode.ChallengeRequired,
            BrowserSessionState.ProfileLocked => TravelStopCode.ProfileLocked,
            BrowserSessionState.NotRunning => TravelStopCode.BrowserUnavailable,
            _ => TravelStopCode.BrowserUnavailable,
        };

    private static TravelPreparationResult Stopped(TravelStopCode code) =>
        new(TravelPreparationOutcome.Stopped, null, code);

    private static TravelResponseClassification Unknown() =>
        new(TravelResponseKind.Unknown, TravelStopCode.ProtocolError, null);

    private static T? Deserialize<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
            });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? GetString(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static DateTimeOffset? TryReadJwtExpiry(string token)
    {
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3 || parts[1].Length == 0)
            {
                return null;
            }

            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + ((4 - payload.Length % 4) % 4), '=');
            var json = Convert.FromBase64String(payload);
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("exp", out var exp) ||
                !exp.TryGetInt64(out var seconds))
            {
                return null;
            }

            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static bool IsLoginRedirect(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        (url.Contains("/login", StringComparison.OrdinalIgnoreCase) ||
         url.Contains("/sign-in", StringComparison.OrdinalIgnoreCase));

    private static bool LooksLikeChallenge(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return text.Contains("just a moment", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("verify you are human", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("checking your browser", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("attention required", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProfileLock(PlaywrightException exception) =>
        exception.Message.Contains("SingletonLock", StringComparison.OrdinalIgnoreCase) ||
        exception.Message.Contains("ProcessSingleton", StringComparison.OrdinalIgnoreCase) ||
        exception.Message.Contains("user data directory is already in use", StringComparison.OrdinalIgnoreCase);

    private int TimeoutMs() => checked(Math.Max(1, _options.RequestTimeoutSeconds) * 1000);

    private enum TravelResponseKind
    {
        Accepted,
        InDemand,
        DefiniteRejection,
        NotSent,
        Unknown,
    }

    private sealed record TravelResponseClassification(
        TravelResponseKind Kind,
        TravelStopCode StopCode,
        string? ContinueToken);

    private sealed class PreparedTravelContext
    {
        public PreparedTravelContext(
            TravelActionId actionId,
            string hideoutToken,
            DateTimeOffset expiresAtUtc,
            string? continueToken)
        {
            ActionId = actionId;
            HideoutToken = hideoutToken;
            ExpiresAtUtc = expiresAtUtc;
            ContinueToken = continueToken;
        }

        public TravelActionId ActionId { get; }
        public string HideoutToken { get; }
        public DateTimeOffset ExpiresAtUtc { get; }
        public string? ContinueToken { get; set; }
        public bool InitialAttempted { get; set; }
        public bool ContinueAttempted { get; set; }
    }

    private sealed class PageFetchResult
    {
        public string Stage { get; set; } = string.Empty;
        public int Status { get; set; }
        public string Body { get; set; } = string.Empty;
        public string? Url { get; set; }
    }

    private sealed class SessionSnapshot
    {
        public string Title { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public bool HasLogin { get; set; }
        public bool HasLogout { get; set; }
        public bool HasProfileLink { get; set; }
        public bool HasAccountBar { get; set; }
    }
}
