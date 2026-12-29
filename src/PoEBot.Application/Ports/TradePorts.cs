using PoEBot.Domain;

namespace PoEBot.Application.Ports;

public enum TradeLinkImportError
{
    EmptyUrl,
    InvalidUrl,
    UnsupportedSite,
    InvalidPath,
    InvalidLeague,
    MalformedSearchState,
    QueryTooLarge,
    InvalidQuery,
    InstantBuyoutOnlyRequired,
    ConflictingQueries,
}

public sealed record ImportedTradeLink(
    SourceId SourceId,
    LeagueId LeagueId,
    string QueryJson,
    bool IsInstantBuyoutOnly);

public sealed record TradeLinkImportResult(
    bool IsSuccess,
    ImportedTradeLink? Link,
    TradeLinkImportError? Error)
{
    public static TradeLinkImportResult Success(ImportedTradeLink link) => new(true, link, null);

    public static TradeLinkImportResult Failure(TradeLinkImportError error) => new(false, null, error);
}

public interface ITradeLinkImporter
{
    TradeLinkImportResult Import(string url);
}

public sealed record TradeSearchRequest(SourceId SourceId, LeagueId LeagueId, string QueryJson);

public sealed record TradeSearchResult(
    string SearchState,
    IReadOnlyList<ListingId> ListingIds,
    int Total);

public sealed record TradeFetchRequest(
    SourceId SourceId,
    LeagueId LeagueId,
    string SearchState,
    IReadOnlyList<ListingId> ListingIds);

public sealed record TradeFetchedListing(
    ListingId ListingId,
    OfferSnapshot? Offer,
    string? RawJson,
    string? Error);

public sealed class TradeClientException : Exception
{
    public int? StatusCode { get; }
    public bool IsRateLimited { get; }

    public TradeClientException(
        string message,
        int? statusCode = null,
        bool isRateLimited = false,
        Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        IsRateLimited = isRateLimited;
    }
}

public interface ITradeReadClient
{
    Task<TradeSearchResult> SearchAsync(TradeSearchRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<TradeFetchedListing>> FetchAsync(
        TradeFetchRequest request,
        CancellationToken cancellationToken);
}

public sealed record TradeLiveWatchRequest(
    GameAccountId AccountId,
    SourceId SourceId,
    LeagueId LeagueId,
    string SearchState);

public sealed record TradeLiveSignal(int NewListings);

public enum TradeLiveFailureKind
{
    BrowserUnavailable,
    LoginRequired,
    ChallengeRequired,
    UnsupportedSource,
    RateLimited,
    ConnectionClosed,
    ProtocolError,
}

public sealed class TradeLiveClientException : Exception
{
    public TradeLiveFailureKind Kind { get; }
    public int? CloseCode { get; }

    public TradeLiveClientException(
        string message,
        TradeLiveFailureKind kind,
        int? closeCode = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        CloseCode = closeCode;
    }
}

public interface ITradeLiveClient
{
    IAsyncEnumerable<TradeLiveSignal> WatchAsync(
        TradeLiveWatchRequest request,
        CancellationToken cancellationToken);
}
