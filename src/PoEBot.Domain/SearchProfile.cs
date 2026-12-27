namespace PoEBot.Domain;

public sealed class SearchProfile
{
    public const int MinPollIntervalSeconds = 5;
    public const int MaxPollIntervalSeconds = 3600;

    public SearchProfileId Id { get; }
    public UserId OwnerId { get; }
    public GameAccountId AccountId { get; }
    public string Name { get; }
    public SourceId SourceId { get; }
    public LeagueId LeagueId { get; }
    public string SourceUrl { get; }
    public string QueryJson { get; }
    public bool IsInstantBuyoutOnly { get; }
    public AcquisitionPolicy Policy { get; }
    public bool Enabled { get; }
    public TimeSpan PollInterval { get; }
    public DateTimeOffset CreatedAtUtc { get; }

    public SearchProfile(
        SearchProfileId id,
        UserId ownerId,
        GameAccountId accountId,
        string name,
        SourceId sourceId,
        LeagueId leagueId,
        string sourceUrl,
        string queryJson,
        bool isInstantBuyoutOnly,
        AcquisitionPolicy policy,
        bool enabled,
        TimeSpan pollInterval,
        DateTimeOffset createdAtUtc)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Profile name is required.", nameof(name));
        }

        if (string.IsNullOrWhiteSpace(sourceUrl))
        {
            throw new ArgumentException("Source URL is required.", nameof(sourceUrl));
        }

        if (string.IsNullOrWhiteSpace(queryJson))
        {
            throw new ArgumentException("Canonical query is required.", nameof(queryJson));
        }

        if (pollInterval < TimeSpan.FromSeconds(MinPollIntervalSeconds) ||
            pollInterval > TimeSpan.FromSeconds(MaxPollIntervalSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(pollInterval), "Polling interval is outside the allowed range.");
        }

        Id = id;
        OwnerId = ownerId;
        AccountId = accountId;
        Name = name.Trim();
        SourceId = sourceId;
        LeagueId = leagueId;
        SourceUrl = sourceUrl.Trim();
        QueryJson = queryJson;
        IsInstantBuyoutOnly = isInstantBuyoutOnly;
        Policy = policy ?? throw new ArgumentNullException(nameof(policy));
        Enabled = enabled;
        PollInterval = pollInterval;
        CreatedAtUtc = createdAtUtc;
    }
}
