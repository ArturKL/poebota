using PoEBot.Domain;
using PoEBot.Game.Windows;

namespace PoEBot.GameWindows.Tests;

public sealed class GameOfferTextParserTests
{
    private static readonly TravelExpectation Expected = new(
        new SourceId("pathofexile2"),
        new LeagueId("Standard"),
        new ListingId("listing-1"),
        "Test Item",
        "Test Base",
        new Money(3, new CurrencyId("greater-exalted-orb")),
        new GoldAmount(500),
        "seller#1",
        DateTimeOffset.Parse("2026-01-03T09:00:00Z"));

    [Fact]
    public void Parses_Merchant_Tooltip_With_Item_Price_Currency_And_Fee()
    {
        var catalog = CurrencyCatalog.LoadDefault();
        var observation = GameOfferTextParser.Parse(
            "MERCHANT\nTest Item\nTest Base\n3x Greater Exalted Orb\nFee: 500",
            Expected,
            purpleHighlightDetected: true,
            catalog);

        Assert.True(observation.MerchantDetected);
        Assert.True(observation.PurpleHighlightDetected);
        Assert.Equal("Test Item", observation.ItemName);
        Assert.Equal("Test Base", observation.BaseType);
        Assert.Equal(3m, observation.PriceAmount);
        Assert.Equal("greater-exalted-orb", observation.CurrencyId);
        Assert.Equal(500, observation.GoldFee);
    }

    [Fact]
    public void Unknown_Currency_Or_Ambiguous_Price_Is_Not_Guessed()
    {
        var catalog = CurrencyCatalog.LoadDefault();

        var unknownCurrency = GameOfferTextParser.Parse(
            "MERCHANT Test Item Test Base 3x Not A Currency Fee: 500",
            Expected,
            purpleHighlightDetected: true,
            catalog);
        Assert.Null(unknownCurrency.PriceAmount);
        Assert.Null(unknownCurrency.CurrencyId);

        var ambiguous = GameOfferTextParser.Parse(
            "MERCHANT Test Item Test Base 3x Greater Exalted Orb 4x Greater Exalted Orb Fee: 500",
            Expected,
            purpleHighlightDetected: true,
            catalog);
        Assert.Null(ambiguous.PriceAmount);
        Assert.Null(ambiguous.CurrencyId);
    }

    [Fact]
    public void Missing_Merchant_Or_Highlight_Remains_Visibly_False()
    {
        var catalog = CurrencyCatalog.LoadDefault();
        var observation = GameOfferTextParser.Parse(
            "Test Item Test Base 3x Greater Exalted Orb Fee: 500",
            Expected,
            purpleHighlightDetected: false,
            catalog);

        Assert.False(observation.MerchantDetected);
        Assert.False(observation.PurpleHighlightDetected);
        Assert.Equal(TravelStopCode.MerchantNotDetected,
            TravelOfferComparer.VerifyGame(Expected, observation).StopCode);
    }

    [Fact]
    public void Fee_With_Thousands_Separator_Parses_As_Integer()
    {
        var message = "MERCHANT Test Item Test Base 3x Greater Exalted Orb Fee: 16,043";
        var observation = GameOfferTextParser.Parse(
            message,
            Expected,
            purpleHighlightDetected: true,
            CurrencyCatalog.LoadDefault());

        Assert.Equal(16043, observation.GoldFee);
    }
}
