using PoEBot.Application.Ports;
using PoEBot.Domain;
using PoEBot.Trade.Browser;

namespace PoEBot.Trade.Browser.Tests;

public sealed class ChromeLiveTradeClientTests
{
    [Fact]
    public void BuildLiveUri_Uses_Authenticated_WebSocket_Endpoint_And_Escapes_League()
    {
        var options = new ChromeTravelBrowserOptions
        {
            SiteBaseUri = new Uri("https://pathofexile2.com/"),
        };
        var request = new TradeLiveWatchRequest(
            GameAccountId.New(),
            new SourceId("pathofexile2"),
            new LeagueId("Conquerors of Wraeclast"),
            "abc-DEF_123");

        var uri = ChromeLiveTradeClient.BuildLiveUri(options, request);

        Assert.Equal("wss", uri.Scheme);
        Assert.Equal("pathofexile2.com", uri.Host);
        Assert.Equal(443, uri.Port);
        Assert.Equal(
            "/api/trade/live/poe2/Conquerors%20of%20Wraeclast/abc-DEF_123",
            uri.AbsolutePath);
    }

    [Fact]
    public void BuildLiveUri_Uses_ws_For_Non_Tls_Site()
    {
        var options = new ChromeTravelBrowserOptions
        {
            SiteBaseUri = new Uri("http://localhost:8080/"),
        };
        var request = new TradeLiveWatchRequest(
            GameAccountId.New(),
            new SourceId("pathofexile2"),
            new LeagueId("Standard"),
            "state");

        var uri = ChromeLiveTradeClient.BuildLiveUri(options, request);

        Assert.Equal("ws", uri.Scheme);
        Assert.Equal("localhost:8080", uri.Authority);
        Assert.Equal(8080, uri.Port);
        Assert.Equal(
            "/api/trade/live/poe2/Standard/state",
            uri.AbsolutePath);
    }

    [Fact]
    public void BuildLiveUri_Rejects_Unsupported_Source()
    {
        var options = new ChromeTravelBrowserOptions();
        var request = new TradeLiveWatchRequest(
            GameAccountId.New(),
            new SourceId("pathofexile-legacy"),
            new LeagueId("Standard"),
            "state");

        var exception = Assert.Throws<TradeLiveClientException>(
            () => ChromeLiveTradeClient.BuildLiveUri(options, request));

        Assert.Equal(TradeLiveFailureKind.UnsupportedSource, exception.Kind);
    }

    [Fact]
    public void BuildLiveUri_Rejects_Empty_Search_State()
    {
        var options = new ChromeTravelBrowserOptions();
        var request = new TradeLiveWatchRequest(
            GameAccountId.New(),
            new SourceId("pathofexile2"),
            new LeagueId("Standard"),
            " ");

        var exception = Assert.Throws<TradeLiveClientException>(
            () => ChromeLiveTradeClient.BuildLiveUri(options, request));

        Assert.Equal(TradeLiveFailureKind.ProtocolError, exception.Kind);
    }
}
