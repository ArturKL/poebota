using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Application.Services;

public sealed class SearchProfileService
{
    private readonly ISearchProfileRepository _profiles;
    private readonly IPollingStore _polling;
    private readonly ITradeLinkImporter _linkImporter;
    private readonly TimeProvider _time;

    public SearchProfileService(
        ISearchProfileRepository profiles,
        IPollingStore polling,
        ITradeLinkImporter linkImporter,
        TimeProvider time)
    {
        _profiles = profiles;
        _polling = polling;
        _linkImporter = linkImporter;
        _time = time;
    }

    public async Task<ProfileCommandResult> ImportAsync(
        UserId ownerId,
        GameAccountId accountId,
        ImportSearchProfileCommand command,
        CancellationToken cancellationToken)
    {
        var validation = ValidateProfileFields(
            command.Name,
            command.AllowedCurrency,
            command.MaxPrice,
            command.MaxGoldFee,
            command.PollIntervalSeconds);
        if (validation is not null)
        {
            return ProfileCommandResult.Failure(validation.Value);
        }

        var link = _linkImporter.Import(command.SourceUrl);
        if (!link.IsSuccess || link.Link is null)
        {
            return ProfileCommandResult.Failure(
                ProfileCommandError.InvalidLink,
                link.Error ?? TradeLinkImportError.InvalidUrl);
        }

        var imported = link.Link;
        if (await _profiles.ExistsEquivalentAsync(
                ownerId,
                imported.SourceId,
                imported.LeagueId,
                imported.QueryJson,
                cancellationToken))
        {
            return ProfileCommandResult.Failure(ProfileCommandError.DuplicateProfile);
        }

        var policy = new AcquisitionPolicy(
            new CurrencyId(command.AllowedCurrency),
            command.MaxPrice,
            command.MaxGoldFee);
        var profile = new SearchProfile(
            SearchProfileId.New(),
            ownerId,
            accountId,
            command.Name,
            imported.SourceId,
            imported.LeagueId,
            command.SourceUrl.Trim(),
            imported.QueryJson,
            imported.IsInstantBuyoutOnly,
            policy,
            enabled: true,
            TimeSpan.FromSeconds(command.PollIntervalSeconds),
            _time.GetUtcNow());

        await _profiles.AddAsync(profile, cancellationToken);
        return ProfileCommandResult.Success(profile);
    }

    public async Task<IReadOnlyList<SearchProfileListItem>> ListAsync(
        UserId ownerId,
        CancellationToken cancellationToken)
    {
        var profiles = await _profiles.ListAsync(ownerId, cancellationToken);
        var states = await _polling.GetStatesAsync(ownerId, cancellationToken);

        return profiles
            .Select(profile => new SearchProfileListItem(
                profile,
                states.TryGetValue(profile.Id, out var state)
                    ? state
                    : PollingStateView.Empty(profile.Id)))
            .ToArray();
    }

    public async Task<ProfileCommandResult> UpdateAsync(
        UserId ownerId,
        UpdateSearchProfileCommand command,
        CancellationToken cancellationToken)
    {
        var validation = ValidateProfileFields(
            command.Name,
            command.AllowedCurrency,
            command.MaxPrice,
            command.MaxGoldFee,
            command.PollIntervalSeconds);
        if (validation is not null)
        {
            return ProfileCommandResult.Failure(validation.Value);
        }

        var existing = await _profiles.GetAsync(command.Id, cancellationToken);
        if (existing is null || existing.OwnerId != ownerId)
        {
            return ProfileCommandResult.Failure(ProfileCommandError.NotFound);
        }

        var updated = new SearchProfile(
            existing.Id,
            existing.OwnerId,
            existing.AccountId,
            command.Name,
            existing.SourceId,
            existing.LeagueId,
            existing.SourceUrl,
            existing.QueryJson,
            existing.IsInstantBuyoutOnly,
            new AcquisitionPolicy(
                new CurrencyId(command.AllowedCurrency),
                command.MaxPrice,
                command.MaxGoldFee),
            existing.Enabled,
            TimeSpan.FromSeconds(command.PollIntervalSeconds),
            existing.CreatedAtUtc);

        await _profiles.UpdateAsync(updated, cancellationToken);
        return ProfileCommandResult.Success(updated);
    }

    public async Task<ProfileCommandResult> SetEnabledAsync(
        UserId ownerId,
        SearchProfileId id,
        bool enabled,
        CancellationToken cancellationToken)
    {
        var existing = await _profiles.GetAsync(id, cancellationToken);
        if (existing is null || existing.OwnerId != ownerId)
        {
            return ProfileCommandResult.Failure(ProfileCommandError.NotFound);
        }

        var updated = new SearchProfile(
            existing.Id,
            existing.OwnerId,
            existing.AccountId,
            existing.Name,
            existing.SourceId,
            existing.LeagueId,
            existing.SourceUrl,
            existing.QueryJson,
            existing.IsInstantBuyoutOnly,
            existing.Policy,
            enabled,
            existing.PollInterval,
            existing.CreatedAtUtc);

        await _profiles.UpdateAsync(updated, cancellationToken);
        return ProfileCommandResult.Success(updated);
    }

    public async Task<bool> DeleteAsync(
        UserId ownerId,
        SearchProfileId id,
        CancellationToken cancellationToken)
    {
        var existing = await _profiles.GetAsync(id, cancellationToken);
        if (existing is null || existing.OwnerId != ownerId)
        {
            return false;
        }

        await _profiles.DeleteAsync(id, ownerId, cancellationToken);
        return true;
    }

    private static ProfileCommandError? ValidateProfileFields(
        string name,
        string currency,
        decimal maxPrice,
        long maxGoldFee,
        int pollIntervalSeconds)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return ProfileCommandError.InvalidName;
        }

        if (string.IsNullOrWhiteSpace(currency))
        {
            return ProfileCommandError.InvalidCurrency;
        }

        if (maxPrice <= 0)
        {
            return ProfileCommandError.InvalidMaxPrice;
        }

        if (maxGoldFee < 0)
        {
            return ProfileCommandError.InvalidMaxGoldFee;
        }

        if (pollIntervalSeconds < SearchProfile.MinPollIntervalSeconds ||
            pollIntervalSeconds > SearchProfile.MaxPollIntervalSeconds)
        {
            return ProfileCommandError.InvalidPollInterval;
        }

        return null;
    }
}
