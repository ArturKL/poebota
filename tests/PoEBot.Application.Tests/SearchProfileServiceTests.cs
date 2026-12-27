using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Application.Services;
using PoEBot.Domain;

namespace PoEBot.Application.Tests;

public sealed class SearchProfileServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-02T10:00:00Z");

    [Fact]
    public async Task Import_Creates_Profile_From_Valid_Link()
    {
        var repository = new FakeSearchProfileRepository();
        var store = new FakePollingStore();
        var importer = new FakeLinkImporter
        {
            Result = TradeLinkImportResult.Success(new ImportedTradeLink(
                TestData.Source,
                TestData.League,
                TestData.QueryJson,
                true)),
        };
        var service = new SearchProfileService(repository, store, importer, new FixedTimeProvider(Now));

        var result = await service.ImportAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            new ImportSearchProfileCommand(
                " https://pathofexile2.com/trade ",
                "  Rings  ",
                " Greater-Exalted-Orb ",
                2,
                900,
                15),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var profile = Assert.IsType<SearchProfile>(result.Profile);
        Assert.Equal("Rings", profile.Name);
        Assert.Equal("greater-exalted-orb", profile.Policy.AllowedCurrency.Value);
        Assert.Equal(2, profile.Policy.MaxPrice.Amount);
        Assert.Equal(900, profile.Policy.MaxGoldFee.Value);
        Assert.Equal(Now, profile.CreatedAtUtc);
        Assert.Equal(TimeSpan.FromSeconds(15), profile.PollInterval);
        Assert.Equal(TestData.QueryJson, profile.QueryJson);
        Assert.Equal("https://pathofexile2.com/trade", profile.SourceUrl);
        Assert.Single(await repository.ListAsync(LocalIdentity.LocalUserId, CancellationToken.None));
    }

    [Fact]
    public async Task Import_Propagates_Link_Error_Without_Saving()
    {
        var repository = new FakeSearchProfileRepository();
        var importer = new FakeLinkImporter
        {
            Result = TradeLinkImportResult.Failure(TradeLinkImportError.UnsupportedSite),
        };
        var service = new SearchProfileService(
            repository,
            new FakePollingStore(),
            importer,
            new FixedTimeProvider(Now));

        var result = await service.ImportAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            new ImportSearchProfileCommand("https://evil.invalid/x", "Rings", "exalted", 1, 0),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ProfileCommandError.InvalidLink, result.Error);
        Assert.Equal(TradeLinkImportError.UnsupportedSite, result.LinkError);
        Assert.Empty(await repository.ListAsync(LocalIdentity.LocalUserId, CancellationToken.None));
    }

    [Fact]
    public async Task Import_Rejects_Equivalent_Profile()
    {
        var repository = new FakeSearchProfileRepository();
        repository.Seed(TestData.Profile());
        var importer = new FakeLinkImporter
        {
            Result = TradeLinkImportResult.Success(new ImportedTradeLink(
                TestData.Source,
                TestData.League,
                TestData.QueryJson,
                true)),
        };
        var service = new SearchProfileService(repository, new FakePollingStore(), importer, new FixedTimeProvider(Now));

        var result = await service.ImportAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            new ImportSearchProfileCommand("https://pathofexile2.com/trade/x", "Rings again", "exalted", 1, 0),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(ProfileCommandError.DuplicateProfile, result.Error);
    }

    [Theory]
    [InlineData("", "exalted", 1, 0, 15, ProfileCommandError.InvalidName)]
    [InlineData("Rings", " ", 1, 0, 15, ProfileCommandError.InvalidCurrency)]
    [InlineData("Rings", "exalted", 0, 0, 15, ProfileCommandError.InvalidMaxPrice)]
    [InlineData("Rings", "exalted", 1, -1, 15, ProfileCommandError.InvalidMaxGoldFee)]
    [InlineData("Rings", "exalted", 1, 0, 4, ProfileCommandError.InvalidPollInterval)]
    public async Task Import_Validates_Simple_Fields(
        string name,
        string currency,
        decimal maxPrice,
        long maxFee,
        int interval,
        ProfileCommandError expected)
    {
        var importer = new FakeLinkImporter();
        var service = new SearchProfileService(
            new FakeSearchProfileRepository(),
            new FakePollingStore(),
            importer,
            new FixedTimeProvider(Now));

        var result = await service.ImportAsync(
            LocalIdentity.LocalUserId,
            LocalIdentity.LocalGameAccountId,
            new ImportSearchProfileCommand("https://valid.invalid", name, currency, maxPrice, maxFee, interval),
            CancellationToken.None);

        Assert.Equal(expected, result.Error);
        Assert.Null(importer.LastUrl);
    }

    [Fact]
    public async Task Update_Changes_Policy_And_Keeps_Identity_And_Query()
    {
        var profile = TestData.Profile();
        var repository = new FakeSearchProfileRepository();
        repository.Seed(profile);
        var service = new SearchProfileService(
            repository,
            new FakePollingStore(),
            new FakeLinkImporter(),
            new FixedTimeProvider(Now));

        var result = await service.UpdateAsync(
            LocalIdentity.LocalUserId,
            new UpdateSearchProfileCommand(profile.Id, "Renamed", "divine", 3, 100, 30),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        var updated = Assert.IsType<SearchProfile>(result.Profile);
        Assert.Equal(profile.Id, updated.Id);
        Assert.Equal("Renamed", updated.Name);
        Assert.Equal("divine", updated.Policy.AllowedCurrency.Value);
        Assert.Equal(profile.QueryJson, updated.QueryJson);
        Assert.Equal(profile.CreatedAtUtc, updated.CreatedAtUtc);
        Assert.Equal(TimeSpan.FromSeconds(30), updated.PollInterval);
    }

    [Fact]
    public async Task Update_Rejects_Profile_Of_Another_Owner()
    {
        var profile = TestData.Profile();
        var repository = new FakeSearchProfileRepository();
        repository.Seed(profile);
        var service = new SearchProfileService(
            repository,
            new FakePollingStore(),
            new FakeLinkImporter(),
            new FixedTimeProvider(Now));

        var result = await service.UpdateAsync(
            UserId.New(),
            new UpdateSearchProfileCommand(profile.Id, "Stolen", "exalted", 1, 0),
            CancellationToken.None);

        Assert.Equal(ProfileCommandError.NotFound, result.Error);
    }
}
