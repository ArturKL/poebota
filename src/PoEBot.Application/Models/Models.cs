using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Application.Models;

public sealed record SearchProfileListItem(SearchProfile Profile, PollingStateView State);

public sealed record FeedProfileDecision(
    SearchProfileId SearchProfileId,
    string ProfileName,
    DryRunOutcome Outcome,
    IReadOnlyList<DryRunRejectionReason> Reasons,
    DateTimeOffset EvaluatedAtUtc);

public sealed record FeedOffer(
    OfferListingId Id,
    OfferSnapshot Offer,
    DateTimeOffset FirstObservedAtUtc,
    IReadOnlyList<FeedProfileDecision> Decisions);

public sealed record ImportSearchProfileCommand(
    string SourceUrl,
    string Name,
    string AllowedCurrency,
    decimal MaxPrice,
    long MaxGoldFee,
    int PollIntervalSeconds = 15);

public sealed record UpdateSearchProfileCommand(
    SearchProfileId Id,
    string Name,
    string AllowedCurrency,
    decimal MaxPrice,
    long MaxGoldFee,
    int PollIntervalSeconds = 15);

public enum ProfileCommandError
{
    InvalidName,
    InvalidCurrency,
    InvalidMaxPrice,
    InvalidMaxGoldFee,
    InvalidPollInterval,
    InvalidLink,
    DuplicateProfile,
    NotFound,
}

public sealed record ProfileCommandResult(
    bool IsSuccess,
    SearchProfile? Profile,
    ProfileCommandError? Error,
    TradeLinkImportError? LinkError = null)
{
    public static ProfileCommandResult Success(SearchProfile profile) => new(true, profile, null);

    public static ProfileCommandResult Failure(
        ProfileCommandError error,
        TradeLinkImportError? linkError = null) => new(false, null, error, linkError);
}

public enum PollingSyncKind
{
    Baseline,
    Success,
    Skipped,
    NotFound,
    Failed,
}

public sealed record PollingSyncSummary(
    SearchProfileId SearchProfileId,
    PollingSyncKind Kind,
    int NewListings,
    int FailedFetches,
    string? Warning,
    string? Error);
