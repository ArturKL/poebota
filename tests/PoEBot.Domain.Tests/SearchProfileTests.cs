using PoEBot.Domain;

namespace PoEBot.Domain.Tests;

public sealed class SearchProfileTests
{
    [Fact]
    public void Constructor_Trims_Name_And_Requires_Interval_Range()
    {
        var profile = Profile("  Rings  ", TimeSpan.FromSeconds(15));
        Assert.Equal("Rings", profile.Name);

        Assert.Throws<ArgumentException>(() => Profile(" ", TimeSpan.FromSeconds(15)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Profile("Rings", TimeSpan.FromSeconds(4)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Profile("Rings", TimeSpan.FromSeconds(3601)));
    }

    private static SearchProfile Profile(string name, TimeSpan interval) =>
        new(
            SearchProfileId.New(),
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            name,
            new SourceId("pathofexile2"),
            new LeagueId("Standard"),
            "https://pathofexile2.com/trade/search/poe2/Standard/abc",
            """{"status":{"option":"securable"}}""",
            isInstantBuyoutOnly: true,
            new AcquisitionPolicy(new CurrencyId("exalted"), 1, 1000),
            enabled: true,
            interval,
            DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
}
