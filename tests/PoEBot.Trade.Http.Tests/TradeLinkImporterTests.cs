using System.Text.Json;
using PoEBot.Application.Ports;
using PoEBot.Trade.Http;

namespace PoEBot.Trade.Http.Tests;

public sealed class TradeLinkImporterTests
{
    [Fact]
    public void Imports_New_Site_State_Without_Q_And_Canonicalizes_Query()
    {
        var importer = new TradeLinkImporter(TestData.Options());
        var state = TestData.EncodeState(TestData.SecureQuery);

        var result = importer.Import(TestData.LinkFor("pathofexile2.com", "/trade", state));

        Assert.True(result.IsSuccess);
        var link = Assert.IsType<ImportedTradeLink>(result.Link);
        Assert.Equal("pathofexile2", link.SourceId.Value);
        Assert.Equal("Conquerors of Wraeclast", link.LeagueId.Value);
        Assert.Equal(TestData.SecureQueryCanonical, link.QueryJson);
        Assert.True(link.IsInstantBuyoutOnly);
    }

    [Fact]
    public void Imports_Legacy_Live_Suffix_And_Unwraps_Query_Object()
    {
        var importer = new TradeLinkImporter(TestData.Options());
        var state = TestData.EncodeState("""{"status":{"option":"securable"}}""");
        var q = Uri.EscapeDataString("""{"query":{"status":{"option":"securable"}}}""");

        var result = importer.Import(
            $"{TestData.LinkFor("www.pathofexile.com", "/trade2", state, "Standard")}/live?q={q}");

        Assert.True(result.IsSuccess);
        var link = Assert.IsType<ImportedTradeLink>(result.Link);
        Assert.Equal("pathofexile-legacy", link.SourceId.Value);
        Assert.Equal("Standard", link.LeagueId.Value);
        Assert.Equal("""{"status":{"option":"securable"}}""", link.QueryJson);
    }

    [Fact]
    public void Rejects_Conflicting_Q_And_State()
    {
        var importer = new TradeLinkImporter(TestData.Options());
        var state = TestData.EncodeState("""{"status":{"option":"securable"}}""");
        var q = Uri.EscapeDataString("""{"status":{"option":"securable"},"filters":{"misc_filters":{"filters":{"corrupted":{"option":"true"}}}}}""");

        var result = importer.Import($"{TestData.LinkFor("pathofexile2.com", "/trade", state)}?q={q}");

        Assert.False(result.IsSuccess);
        Assert.Equal(TradeLinkImportError.ConflictingQueries, result.Error);
    }

    [Theory]
    [InlineData("", TradeLinkImportError.EmptyUrl)]
    [InlineData("http://pathofexile2.com/trade/search/poe2/Standard/abcdefghijklmnop", TradeLinkImportError.InvalidUrl)]
    public void Rejects_Empty_Or_NonHttps_Url(string url, TradeLinkImportError expected)
    {
        var result = new TradeLinkImporter(TestData.Options()).Import(url);
        Assert.False(result.IsSuccess);
        Assert.Equal(expected, result.Error);
    }

    [Fact]
    public void Rejects_Unknown_Site()
    {
        var state = TestData.EncodeState("""{"status":{"option":"securable"}}""");
        var result = new TradeLinkImporter(TestData.Options())
            .Import(TestData.LinkFor("evil.invalid", "/trade", state));

        Assert.Equal(TradeLinkImportError.UnsupportedSite, result.Error);
    }

    [Fact]
    public void Rejects_Malformed_State_And_Wrong_Status()
    {
        var importer = new TradeLinkImporter(TestData.Options());
        var malformed = importer.Import(TestData.LinkFor("pathofexile2.com", "/trade", "abcdefghijklmnopqrstuv"));
        var onlineState = TestData.EncodeState("""{"status":{"option":"online"}}""");
        var online = importer.Import(TestData.LinkFor("pathofexile2.com", "/trade", onlineState));

        Assert.Equal(TradeLinkImportError.MalformedSearchState, malformed.Error);
        Assert.Equal(TradeLinkImportError.InstantBuyoutOnlyRequired, online.Error);
    }

    [Fact]
    public void Rejects_Oversized_Decoded_Query()
    {
        var huge = JsonSerializer.Serialize(new
        {
            status = new { option = "securable" },
            filters = new { note = new string('x', 500) },
        });
        var state = TestData.EncodeState(huge);
        var result = new TradeLinkImporter(TestData.Options(maxQueryBytes: 64))
            .Import(TestData.LinkFor("pathofexile2.com", "/trade", state));

        Assert.Equal(TradeLinkImportError.QueryTooLarge, result.Error);
    }

    [Fact]
    public void Imports_Primary_Test_Search_Fixture()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "primary-test-search.txt");
        var url = File.ReadAllText(path).Trim();

        var result = new TradeLinkImporter(TestData.Options()).Import(url);

        Assert.True(result.IsSuccess);
        var link = Assert.IsType<ImportedTradeLink>(result.Link);
        Assert.Equal("pathofexile2", link.SourceId.Value);
        Assert.Equal("Conquerors of Wraeclast", link.LeagueId.Value);
        Assert.True(link.IsInstantBuyoutOnly);

        using var document = JsonDocument.Parse(link.QueryJson);
        var filters = document.RootElement.GetProperty("filters");
        var typeFilters = filters.GetProperty("type_filters").GetProperty("filters");
        Assert.Equal("currency", typeFilters.GetProperty("category").GetProperty("option").GetString());
        Assert.Equal("nonunique", typeFilters.GetProperty("rarity").GetProperty("option").GetString());
        var tradeFilters = filters.GetProperty("trade_filters").GetProperty("filters");
        Assert.Equal("chaos", tradeFilters.GetProperty("price").GetProperty("option").GetString());
        Assert.Equal(5m, tradeFilters.GetProperty("price").GetProperty("max").GetDecimal());
        Assert.Equal(10000m, tradeFilters.GetProperty("fee").GetProperty("max").GetDecimal());
        Assert.Equal("1hour", tradeFilters.GetProperty("indexed").GetProperty("option").GetString());
    }
}
