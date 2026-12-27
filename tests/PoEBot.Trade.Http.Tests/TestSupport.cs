using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PoEBot.Trade.Http;

namespace PoEBot.Trade.Http.Tests;

internal static class TestData
{
    public const string SecureQuery = """{"status":{"option":"securable"},"filters":{"trade_filters":{"filters":{"fee":{"max":100000}}}}}""";
    public const string SecureQueryCanonical = """{"filters":{"trade_filters":{"filters":{"fee":{"max":100000}}}},"status":{"option":"securable"}}""";

    public static TradeHttpOptions Options(int maxFetchBatchSize = 1, int maxQueryBytes = 262_144) =>
        new()
        {
            MaxFetchBatchSize = maxFetchBatchSize,
            MaxQueryBytes = maxQueryBytes,
            UserAgent = "poebota-test/1.0",
            Sources =
            {
                [TradeSourceIds.Legacy] = new TradeSourceEndpoint
                {
                    Hosts = ["www.pathofexile.com", "pathofexile.com"],
                    PathPrefix = "/trade2",
                    PageBaseUri = new Uri("https://www.pathofexile.com/trade2/"),
                    ApiBaseUri = new Uri("https://www.pathofexile.com/api/trade2/"),
                    Origin = "https://www.pathofexile.com",
                },
                [TradeSourceIds.PathOfExile2] = new TradeSourceEndpoint
                {
                    Hosts = ["pathofexile2.com", "www.pathofexile2.com"],
                    PathPrefix = "/trade",
                    PageBaseUri = new Uri("https://pathofexile2.com/trade/"),
                    ApiBaseUri = new Uri("https://pathofexile2.com/api/trade/"),
                    Origin = "https://pathofexile2.com",
                },
            },
        };

    public static string EncodeState(string queryJson)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(queryJson);
            gzip.Write(bytes, 0, bytes.Length);
        }

        return Convert.ToBase64String(output.ToArray())
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static HttpResponseMessage JsonResponse(string json, int statusCode = 200)
    {
        var response = new HttpResponseMessage((System.Net.HttpStatusCode)statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        response.Headers.TryAddWithoutValidation("X-Rate-Limit-Ip", "1000:60:10");
        return response;
    }

    public static string LinkFor(string host, string prefix, string state, string league = "Conquerors%20of%20Wraeclast") =>
        $"https://{host}{prefix}/search/poe2/{league}/{state}";
}

internal sealed record CapturedRequest(
    HttpMethod Method,
    Uri Uri,
    string Body,
    IReadOnlyDictionary<string, string> Headers);

internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responses;

    public StubHttpMessageHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] responses)
    {
        _responses = new Queue<Func<HttpRequestMessage, HttpResponseMessage>>(responses);
    }

    public List<CapturedRequest> Requests { get; } = [];
    public List<DateTimeOffset> RequestTimes { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        RequestTimes.Add(DateTimeOffset.UtcNow);
        var body = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in request.Headers)
        {
            headers[header.Key] = string.Join(' ', header.Value);
        }

        Requests.Add(new CapturedRequest(
            request.Method,
            request.RequestUri ?? throw new InvalidOperationException("Request URI is missing."),
            body,
            headers));

        if (_responses.Count == 0)
        {
            throw new InvalidOperationException("No HTTP response was configured.");
        }

        return _responses.Dequeue()(request);
    }
}
