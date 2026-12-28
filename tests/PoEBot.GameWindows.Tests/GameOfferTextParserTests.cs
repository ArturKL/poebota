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

    [Fact]
    public void Live_Tooltip_Ocr_Verifies_Expected_Legacy_Rune()
    {
        var expected = LegacyExpectation();
        var tooltip = string.Join(
            "\n",
            "LEGACY OF SHIVERSTING",
            "RUNE",
            "LIMITED TO: 1 ALDUR'S LEGACY",
            "REQUIRES: LEVEL 65",
            "SOCKET-BOUND",
            "TWO HAND SWORDS: CANNOT BE FROZEN",
            "4x W CHAOS ORrB",
            "W2 o 750");

        var observation = GameOfferTextParser.Parse(
            "MERCHANT",
            tooltip,
            expected,
            merchantDetected: true,
            purpleHighlightDetected: true,
            CurrencyCatalog.LoadDefault());

        Assert.Equal("Legacy of Shiversting", observation.BaseType);
        Assert.Null(observation.ItemName);
        Assert.Equal(4m, observation.PriceAmount);
        Assert.Equal("chaos", observation.CurrencyId);
        Assert.Equal(750, observation.GoldFee);
        Assert.Equal(
            TravelGameVerificationOutcome.Verified,
            TravelOfferComparer.VerifyGame(expected, observation).Outcome);
    }

    [Fact]
    public void Live_Full_Frame_Ocr_With_Ocr_Errors_Is_Matched_Tolerantly()
    {
        var expected = LegacyExpectation();
        var screen = string.Join(
            "\n",
            "ERCHANT",
            "LECACV OF SHIVERSTI NG",
            "RUNE",
            "LIMITED TO: 1 ALDUR'S LEGACY",
            "4x T chaos ors",
            "EAY",
            "why do we have",
            "& 750");

        Assert.True(GameOfferTextParser.ContainsMerchant(screen));
        var observation = GameOfferTextParser.Parse(
            screen,
            string.Empty,
            expected,
            merchantDetected: true,
            purpleHighlightDetected: true,
            CurrencyCatalog.LoadDefault());

        Assert.Equal("Legacy of Shiversting", observation.BaseType);
        Assert.Equal(4m, observation.PriceAmount);
        Assert.Equal("chaos", observation.CurrencyId);
        Assert.Equal(750, observation.GoldFee);
        Assert.Equal(
            TravelGameVerificationOutcome.Verified,
            TravelOfferComparer.VerifyGame(expected, observation).Outcome);
    }

    [Theory]
    [InlineData("MERCHANT", true)]
    [InlineData("ERCHANT", true)]
    [InlineData("MERCHANDISE", false)]
    [InlineData("RUNE", false)]
    public void Merchant_Title_Detection_Handles_Missing_M_Only(string value, bool expected)
    {
        Assert.Equal(expected, GameOfferTextParser.ContainsMerchant(value));
    }

    [Fact]
    public void Missing_Fee_After_Price_Is_Not_Guessed_From_Numbers_Before_Price()
    {
        var observation = GameOfferTextParser.Parse(
            "MERCHANT\nLEGACY OF SHIVERSTING\nLIMITED TO: 1 ALDUR'S LEGACY\nREQUIRES: LEVEL 65\n4x Chaos Orb",
            LegacyExpectation(),
            purpleHighlightDetected: true,
            CurrencyCatalog.LoadDefault());

        Assert.Equal(4m, observation.PriceAmount);
        Assert.Equal("chaos", observation.CurrencyId);
        Assert.Null(observation.GoldFee);
        Assert.Equal(
            TravelStopCode.FeeUnreadable,
            TravelOfferComparer.VerifyGame(LegacyExpectation(), observation).StopCode);
    }

    [Fact]
    public void Tooltip_Fee_Is_Preferred_Over_Noisy_Full_Frame_Fee()
    {
        var observation = GameOfferTextParser.Parse(
            "MERCHANT\n4x Chaos Orb\n& 750",
            "LEGACY OF SHIVERSTING\n4x W CHAOS ORrB\nW2 o 900",
            LegacyExpectation(),
            merchantDetected: true,
            purpleHighlightDetected: true,
            CurrencyCatalog.LoadDefault());

        Assert.Equal(900, observation.GoldFee);
    }

    [Fact]
    public void Live_Tyranny_Frame_Uses_Screen_Price_And_Tooltip_Fee()
    {
        var expected = TyrannyExpectation();
        var screen = string.Join(
            "\n",
            "LEGACY OF TYRANNY'S GRIP",
            "RUNE",
            "2X ﬂ CHAOS OrB.",
            "ﬂ",
            ")\"'%",
            "}%r;(",
            "10",
            "% 750");
        var tooltip = string.Join(
            "\n",
            "LEGACY OF TYRANNY'S GRIP",
            "RUNE",
            "ZX/W CHAOS ORB ol",
            "R 750",
            "| & 2T Chaos Ors",
            "I y “% 750");

        var observation = GameOfferTextParser.Parse(
            screen,
            tooltip,
            expected,
            merchantDetected: true,
            purpleHighlightDetected: true,
            CurrencyCatalog.LoadDefault());

        Assert.Equal("Legacy of Tyranny's Grip", observation.BaseType);
        Assert.Equal(2m, observation.PriceAmount);
        Assert.Equal("chaos", observation.CurrencyId);
        Assert.Equal(750, observation.GoldFee);
        Assert.Equal(
            TravelGameVerificationOutcome.Verified,
            TravelOfferComparer.VerifyGame(expected, observation).Outcome);
    }

    [Fact]
    public void Ambiguous_Fee_Candidates_Inside_Tooltip_Are_Not_Guessed()
    {
        var observation = GameOfferTextParser.Parse(
            "MERCHANT",
            "LEGACY OF SHIVERSTING\n4x Chaos Orb\nR 750\n4x Chaos Orb\nW 900",
            LegacyExpectation(),
            merchantDetected: true,
            purpleHighlightDetected: true,
            CurrencyCatalog.LoadDefault());

        Assert.Equal(4m, observation.PriceAmount);
        Assert.Null(observation.GoldFee);
    }

    private static TravelExpectation LegacyExpectation() => new(
        new SourceId("pathofexile2"),
        new LeagueId("Conquerors of Wraeclast"),
        new ListingId("listing-live"),
        null,
        "Legacy of Shiversting",
        new Money(4, new CurrencyId("chaos")),
        new GoldAmount(750),
        "sayannek#6792",
        null);

    private static TravelExpectation TyrannyExpectation() => new(
        new SourceId("pathofexile2"),
        new LeagueId("Conquerors of Wraeclast"),
        new ListingId("listing-live-tyranny"),
        null,
        "Legacy of Tyranny's Grip",
        new Money(2, new CurrencyId("chaos")),
        new GoldAmount(750),
        "Marrionette#9956",
        null);
}
