using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Trade.Http;

public sealed class HttpTradeReadClient : ITradeReadClient
{
    private readonly HttpClient _httpClient;
    private readonly TradeHttpOptions _options;
    private readonly TradeRateLimiter _rateLimiter;

    public HttpTradeReadClient(
        HttpClient httpClient,
        TradeHttpOptions options,
        TradeRateLimiter rateLimiter)
    {
        _httpClient = httpClient;
        _options = options;
        _rateLimiter = rateLimiter;
    }

    public async Task<TradeSearchResult> SearchAsync(
        TradeSearchRequest request,
        CancellationToken cancellationToken)
    {
        var endpoint = GetEndpoint(request.SourceId);
        var body = BuildSearchBody(request.QueryJson);
        var uri = new Uri(
            endpoint.ApiBaseUri,
            $"search/poe2/{Uri.EscapeDataString(request.LeagueId.Value)}");
        var scope = $"{request.SourceId.Value}:search";

        using var httpRequest = CreateRequest(HttpMethod.Post, uri, endpoint, includeOrigin: true);
        httpRequest.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await SendAsync(httpRequest, scope, cancellationToken);
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                stream,
                new JsonDocumentOptions { MaxDepth = Math.Max(1, _options.MaxJsonDepth) },
                cancellationToken);
            return ParseSearchResult(document.RootElement);
        }
        catch (JsonException exception)
        {
            throw new TradeClientException("Торговый API вернул некорректный JSON поиска.", innerException: exception);
        }
    }

    public async Task<IReadOnlyList<TradeFetchedListing>> FetchAsync(
        TradeFetchRequest request,
        CancellationToken cancellationToken)
    {
        var endpoint = GetEndpoint(request.SourceId);
        var requestedIds = request.ListingIds.Distinct().ToArray();
        if (requestedIds.Length == 0)
        {
            return [];
        }

        var results = new List<TradeFetchedListing>(requestedIds.Length);
        var batchSize = Math.Max(1, _options.MaxFetchBatchSize);
        var batches = requestedIds.Chunk(batchSize).ToArray();
        for (var batchIndex = 0; batchIndex < batches.Length; batchIndex++)
        {
            try
            {
                var batch = batches[batchIndex];
                var uri = BuildFetchUri(endpoint, request.LeagueId, request.SearchState, batch);
                var scope = $"{request.SourceId.Value}:fetch";
                using var httpRequest = CreateRequest(HttpMethod.Get, uri, endpoint, includeOrigin: false);
                using var response = await SendAsync(httpRequest, scope, cancellationToken);
                try
                {
                    await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                    using var document = await JsonDocument.ParseAsync(
                        stream,
                        new JsonDocumentOptions { MaxDepth = Math.Max(1, _options.MaxJsonDepth) },
                        cancellationToken);
                    results.AddRange(ParseFetchResult(document.RootElement, batch, request));
                }
                catch (JsonException exception)
                {
                    throw new TradeClientException("Торговый API вернул некорректный JSON лотов.", innerException: exception);
                }
            }
            catch (TradeClientException exception)
            {
                // Preserve successful batches and failed IDs. The coordinator retries failures on the next sync.
                for (var remaining = batchIndex; remaining < batches.Length; remaining++)
                {
                    foreach (var listingId in batches[remaining])
                    {
                        results.Add(new TradeFetchedListing(listingId, null, null, exception.Message));
                    }
                }

                break;
            }
        }

        return results;
    }

    private string BuildSearchBody(string queryJson)
    {
        try
        {
            var query = JsonNode.Parse(queryJson)
                ?? throw new TradeClientException("Нормализованный запрос поиска пуст.");
            var body = new JsonObject
            {
                ["query"] = query,
                ["sort"] = new JsonObject
                {
                    ["indexed"] = "desc",
                },
            };
            return body.ToJsonString();
        }
        catch (JsonException exception)
        {
            throw new TradeClientException("Нормализованный запрос поиска имеет неверный формат.", innerException: exception);
        }
    }

    private static TradeSearchResult ParseSearchResult(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("id", out var idElement) ||
            idElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(idElement.GetString()) ||
            !root.TryGetProperty("result", out var resultElement) ||
            resultElement.ValueKind != JsonValueKind.Array)
        {
            throw new TradeClientException("Торговый API вернул неполный ответ поиска.");
        }

        var ids = new List<ListingId>();
        foreach (var item in resultElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
            {
                throw new TradeClientException("Торговый API вернул некорректный идентификатор лота.");
            }

            ids.Add(new ListingId(item.GetString()!));
        }

        var total = 0;
        if (root.TryGetProperty("total", out var totalElement) && totalElement.TryGetInt32(out var parsedTotal))
        {
            total = parsedTotal;
        }

        return new TradeSearchResult(idElement.GetString()!, ids, total);
    }

    private static IReadOnlyList<TradeFetchedListing> ParseFetchResult(
        JsonElement root,
        IReadOnlyList<ListingId> batch,
        TradeFetchRequest request)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("result", out var resultElement) ||
            resultElement.ValueKind != JsonValueKind.Array)
        {
            throw new TradeClientException("Торговый API вернул неполный ответ fetch.");
        }

        var byId = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var item in resultElement.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Null ||
                !item.TryGetProperty("id", out var idElement) ||
                idElement.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var id = idElement.GetString();
            if (!string.IsNullOrWhiteSpace(id))
            {
                byId[id] = item;
            }
        }

        var parsed = new List<TradeFetchedListing>(batch.Count);
        foreach (var listingId in batch)
        {
            if (!byId.TryGetValue(listingId.Value, out var element))
            {
                parsed.Add(new TradeFetchedListing(listingId, null, null, "Лот не найден в ответе торгового API."));
                continue;
            }

            try
            {
                parsed.Add(ParseListing(listingId, element, request.SourceId, request.LeagueId));
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or FormatException)
            {
                parsed.Add(new TradeFetchedListing(listingId, null, null, "Не удалось разобрать данные лота."));
            }
        }

        return parsed;
    }

    private static TradeFetchedListing ParseListing(
        ListingId listingId,
        JsonElement element,
        SourceId sourceId,
        LeagueId leagueId)
    {
        if (!element.TryGetProperty("item", out var item) ||
            item.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty("listing", out var listing) ||
            listing.ValueKind != JsonValueKind.Object)
        {
            return new TradeFetchedListing(listingId, null, null, "В ответе отсутствует item/listing.");
        }

        Money? price = null;
        if (listing.TryGetProperty("price", out var priceElement) &&
            priceElement.ValueKind == JsonValueKind.Object &&
            priceElement.TryGetProperty("amount", out var amountElement) &&
            amountElement.ValueKind == JsonValueKind.Number &&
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
            feeElement.ValueKind == JsonValueKind.Number &&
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

        var itemName = GetString(item, "name");
        var baseType = GetString(item, "baseType") ?? GetString(item, "typeLine");
        var seller = listing.TryGetProperty("account", out var account) && account.ValueKind == JsonValueKind.Object
            ? GetString(account, "name")
            : null;
        var stashName = listing.TryGetProperty("stash", out var stash) && stash.ValueKind == JsonValueKind.Object
            ? GetString(stash, "name")
            : null;

        var snapshot = new OfferSnapshot
        {
            SourceId = sourceId,
            LeagueId = leagueId,
            ListingId = listingId,
            ItemName = itemName,
            BaseType = baseType,
            Price = price,
            GoldFee = fee,
            Seller = seller,
            Method = GetString(listing, "method"),
            IndexedAt = indexedAt,
            StashName = stashName,
        };

        return new TradeFetchedListing(listingId, snapshot, element.GetRawText(), null);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        string scope,
        CancellationToken cancellationToken)
    {
        await _rateLimiter.WaitAsync(scope, cancellationToken);
        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TradeClientException("Превышено время ожидания ответа торгового API.");
        }
        catch (HttpRequestException exception)
        {
            throw new TradeClientException("Не удалось подключиться к торговому API.", innerException: exception);
        }

        _rateLimiter.Observe(scope, response);
        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        var statusCode = (int)response.StatusCode;
        response.Dispose();
        throw new TradeClientException(
            statusCode == 429
                ? "Торговый API временно ограничил запросы (HTTP 429)."
                : $"Торговый API вернул HTTP {statusCode}.",
            statusCode,
            isRateLimited: statusCode == 429);
    }

    private HttpRequestMessage CreateRequest(
        HttpMethod method,
        Uri uri,
        TradeSourceEndpoint endpoint,
        bool includeOrigin)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (includeOrigin && !string.IsNullOrWhiteSpace(endpoint.Origin))
        {
            request.Headers.TryAddWithoutValidation("Origin", endpoint.Origin);
        }

        return request;
    }

    private TradeSourceEndpoint GetEndpoint(SourceId sourceId) =>
        _options.Sources.TryGetValue(sourceId.Value, out var endpoint)
            ? endpoint
            : throw new TradeClientException($"Неизвестный торговый источник: {sourceId.Value}.");

    private static Uri BuildFetchUri(
        TradeSourceEndpoint endpoint,
        LeagueId leagueId,
        string searchState,
        IReadOnlyList<ListingId> batch)
    {
        var ids = string.Join(',', batch.Select(id => Uri.EscapeDataString(id.Value)));
        return new Uri(
            endpoint.ApiBaseUri,
            $"fetch/{ids}?query={Uri.EscapeDataString(searchState)}&realm=poe2");
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
}
