namespace PoEBot.Trade.Http;

public static class TradeSourceIds
{
    public const string Legacy = "pathofexile-legacy";
    public const string PathOfExile2 = "pathofexile2";
}

public sealed class TradeHttpOptions
{
    public int RequestTimeoutSeconds { get; set; } = 20;
    public string UserAgent { get; set; } = "poebota/0.1 (local read-only trade monitor)";
    public int MaxFetchBatchSize { get; set; } = 10;
    public int MaxEncodedStateLength { get; set; } = 16_384;
    public int MaxQueryBytes { get; set; } = 262_144;
    public int MaxJsonDepth { get; set; } = 64;
    public Dictionary<string, TradeSourceEndpoint> Sources { get; set; } = new(StringComparer.Ordinal);
}

public sealed class TradeSourceEndpoint
{
    public string[] Hosts { get; set; } = [];
    public string PathPrefix { get; set; } = string.Empty;
    public Uri PageBaseUri { get; set; } = new("https://localhost/");
    public Uri ApiBaseUri { get; set; } = new("https://localhost/");
    public string Origin { get; set; } = string.Empty;
}
