using System.Text.Json;
using PoEBot.Application.Ports;
using PoEBot.Domain;
using PoEBot.Trade.Http;

namespace PoEBot.Trade.Http.Tests;

public sealed class HttpTradeReadClientTests
{
    private static readonly SourceId Source = new(TradeSourceIds.PathOfExile2);
    private static readonly LeagueId League = new("Conquerors of Wraeclast");

    [Fact]
    public async Task Search_Posts_Securable_Query_Sorted_By_Indexed_Desc()
    {
        var handler = new StubHttpMessageHandler(_ => TestData.JsonResponse(
            """{"id":"state-1","total":10000,"result":["listing-a","listing-b"]}"""));
        var client = CreateClient(handler, TestData.Options());

        var result = await client.SearchAsync(
            new TradeSearchRequest(Source, League, TestData.SecureQueryCanonical),
            TestContext.Current.CancellationToken);

        Assert.Equal("state-1", result.SearchState);
        Assert.Equal(10000, result.Total);
        Assert.Equal([new ListingId("listing-a"), new ListingId("listing-b")], result.ListingIds);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(
            "https://pathofexile2.com/api/trade/search/poe2/Conquerors%20of%20Wraeclast",
            request.Uri.AbsoluteUri);
        Assert.Equal("https://pathofexile2.com", request.Headers["Origin"]);
        Assert.Equal("poebota-test/1.0", request.Headers["User-Agent"]);
        Assert.False(request.Headers.ContainsKey("Cookie"));
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("securable", body.RootElement.GetProperty("query").GetProperty("status").GetProperty("option").GetString());
        Assert.Equal("desc", body.RootElement.GetProperty("sort").GetProperty("indexed").GetString());
    }

    [Fact]
    public async Task Fetch_Maps_Dynamic_Currency_Fee_And_Item_Errors()
    {
        var handler = new StubHttpMessageHandler(_ => TestData.JsonResponse(
            """
            {
              "result": [
                {
                  "id": "good",
                  "item": { "name": "Test Unique", "baseType": "Sapphire Ring", "typeLine": "Test Unique Sapphire Ring" },
                  "listing": {
                    "method": "psapi",
                    "indexed": "2026-12-27T01:43:20Z",
                    "stash": { "name": "shop" },
                    "price": { "type": "~b/o", "amount": 5, "currency": "greater-exalted-orb" },
                    "fee": 9376,
                    "account": { "name": "seller#1" }
                  }
                },
                null,
                { "id": "incomplete", "item": { "baseType": "Ring" }, "listing": { "indexed": "2026-12-27T01:43:20Z" } }
              ]
            }
            """));
        var client = CreateClient(handler, TestData.Options(maxFetchBatchSize: 10));
        var ids = new[] { new ListingId("good"), new ListingId("missing"), new ListingId("incomplete") };

        var result = await client.FetchAsync(
            new TradeFetchRequest(Source, League, "state-id", ids),
            TestContext.Current.CancellationToken);

        Assert.Equal(3, result.Count);
        var good = result[0];
        Assert.Null(good.Error);
        var offer = Assert.IsType<OfferSnapshot>(good.Offer);
        Assert.Equal("Test Unique", offer.ItemName);
        Assert.Equal("Sapphire Ring", offer.BaseType);
        Assert.Equal(5, offer.Price!.Value.Amount);
        Assert.Equal("greater-exalted-orb", offer.Price.Value.Currency.Value);
        Assert.Equal(9376, offer.GoldFee!.Value.Value);
        Assert.Equal("psapi", offer.Method);
        Assert.Equal("seller#1", offer.Seller);
        Assert.Equal("shop", offer.StashName);
        Assert.Equal(DateTimeOffset.Parse("2026-12-27T01:43:20Z"), offer.IndexedAt);
        using var raw = JsonDocument.Parse(Assert.IsType<string>(good.RawJson));
        Assert.Equal(9376, raw.RootElement.GetProperty("listing").GetProperty("fee").GetInt64());
        Assert.NotNull(result.Single(item => item.ListingId == new ListingId("missing")).Error);
        var incomplete = result.Single(item => item.ListingId == new ListingId("incomplete"));
        Assert.Null(incomplete.Error);
        Assert.NotNull(incomplete.Offer);
        Assert.Null(incomplete.Offer.Price);
        Assert.Null(incomplete.Offer.GoldFee);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Contains("fetch/good,missing,incomplete?", request.Uri.AbsoluteUri);
        Assert.Contains("query=state-id", request.Uri.AbsoluteUri);
        Assert.Contains("realm=poe2", request.Uri.AbsoluteUri);
        Assert.False(request.Headers.ContainsKey("Cookie"));
    }

    [Fact]
    public async Task Http_Error_Becomes_TradeClientException_Without_Leaking_Body()
    {
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = TestData.JsonResponse("""{"message":"secret server detail"}""", 500);
            return response;
        });
        var client = CreateClient(handler, TestData.Options());

        var exception = await Assert.ThrowsAsync<TradeClientException>(() =>
            client.SearchAsync(
                new TradeSearchRequest(Source, League, TestData.SecureQueryCanonical),
                TestContext.Current.CancellationToken));

        Assert.Equal(500, exception.StatusCode);
        Assert.DoesNotContain("secret server detail", exception.Message);
    }

    [Fact]
    public async Task RateLimit_Rules_Throttle_Shared_Scope()
    {
        var limiter = new TradeRateLimiter(TimeProvider.System);
        using var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        response.Headers.TryAddWithoutValidation("X-Rate-Limit-Ip", "1:1:2");
        limiter.Observe("shared", response);

        await limiter.WaitAsync("shared", TestContext.Current.CancellationToken);
        var before = DateTimeOffset.UtcNow;
        await limiter.WaitAsync("shared", TestContext.Current.CancellationToken);
        var elapsed = DateTimeOffset.UtcNow - before;

        Assert.True(elapsed >= TimeSpan.FromMilliseconds(850), $"Expected throttling, elapsed {elapsed}.");
        await limiter.WaitAsync("different-scope", TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Fetch_HttpFailure_Returns_Failures_For_Current_And_Remaining_Batches()
    {
        var handler = new StubHttpMessageHandler(
            _ => TestData.JsonResponse(
                """{"result":[{"id":"good","item":{"baseType":"Ring"},"listing":{"indexed":"2026-12-27T01:43:20Z","price":{"amount":1,"currency":"exalted"},"fee":1}}]}"""),
            _ =>
            {
                var response = new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                return response;
            });
        var client = CreateClient(handler, TestData.Options(maxFetchBatchSize: 1));
        var ids = new[] { new ListingId("good"), new ListingId("limited"), new ListingId("also-limited") };

        var results = await client.FetchAsync(
            new TradeFetchRequest(Source, League, "state", ids),
            TestContext.Current.CancellationToken);

        Assert.Equal(3, results.Count);
        Assert.NotNull(results.Single(item => item.ListingId == new ListingId("good")).Offer);
        Assert.Contains(
            "429",
            results.Single(item => item.ListingId == new ListingId("limited")).Error);
        Assert.Contains(
            "429",
            results.Single(item => item.ListingId == new ListingId("also-limited")).Error);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task RetryAfter_On_429_Delays_Next_Request()
    {
        var handler = new StubHttpMessageHandler(
            _ =>
            {
                var response = new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
                return response;
            },
            _ => TestData.JsonResponse("""{"id":"state","total":1,"result":[]}"""));
        var client = CreateClient(handler, TestData.Options());
        var request = new TradeSearchRequest(Source, League, TestData.SecureQueryCanonical);

        var exception = await Assert.ThrowsAsync<TradeClientException>(() =>
            client.SearchAsync(request, TestContext.Current.CancellationToken));
        Assert.True(exception.IsRateLimited);
        var before = DateTimeOffset.UtcNow;
        await client.SearchAsync(request, TestContext.Current.CancellationToken);
        var elapsed = DateTimeOffset.UtcNow - before;

        Assert.True(elapsed >= TimeSpan.FromMilliseconds(850), $"Expected Retry-After wait, elapsed {elapsed}.");
        Assert.Equal(2, handler.Requests.Count);
    }

    private static HttpTradeReadClient CreateClient(StubHttpMessageHandler handler, TradeHttpOptions options)
    {
        var http = new HttpClient(handler);
        return new HttpTradeReadClient(http, options, new TradeRateLimiter(TimeProvider.System));
    }
}
