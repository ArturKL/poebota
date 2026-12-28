using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Application.Models;

public sealed record SearchProfileListItem(SearchProfile Profile, PollingStateView State);

public sealed record FeedProfileDecision(
    DryRunDecisionId DecisionId,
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

public enum BrowserSessionState
{
    NotRunning,
    SignedIn,
    LoginRequired,
    ChallengeRequired,
    ProfileLocked,
    Unavailable,
}

public enum ManualBrowserLaunchResult
{
    Started,
    ChromeNotFound,
    ProfileRootNotConfigured,
    Failed,
}

public enum TravelActionCreateError
{
    InvalidSelection,
    OfferNotFound,
    ProfileNotFound,
    ProfileAccountMismatch,
    DecisionNotFound,
    DecisionIsNotWouldPass,
    MissingExecutionData,
    UnsupportedSource,
    ActiveActionExists,
}

public sealed record CreateTravelActionCommand(
    OfferListingId OfferListingId,
    SearchProfileId SearchProfileId,
    DryRunDecisionId DecisionId,
    bool AllowReadOnlyHover = false);

public sealed record TravelActionCreateResult(
    bool IsSuccess,
    TravelAction? Action,
    TravelActionCreateError? Error)
{
    public static TravelActionCreateResult Success(TravelAction action) => new(true, action, null);

    public static TravelActionCreateResult Failure(TravelActionCreateError error) => new(false, null, error);
}

public enum TravelPreparationOutcome
{
    Ready,
    Stopped,
}

public sealed record PreparedTravelListing(
    OfferSnapshot FreshOffer,
    DateTimeOffset TokenExpiresAtUtc);

public sealed record TravelPreparationResult(
    TravelPreparationOutcome Outcome,
    PreparedTravelListing? Listing,
    TravelStopCode StopCode);

public enum InitialTravelRequestKind
{
    Accepted,
    InDemand,
    NotSent,
    Rejected,
    Unknown,
}

public sealed record InitialTravelRequestResult(
    InitialTravelRequestKind Kind,
    TravelStopCode StopCode);

public enum ContinueTravelRequestKind
{
    Accepted,
    InDemandAgain,
    NotSent,
    Rejected,
    Unknown,
}

public sealed record ContinueTravelRequestResult(
    ContinueTravelRequestKind Kind,
    TravelStopCode StopCode);

public enum GameHostState
{
    Ready,
    WindowMissing,
    DesktopUnavailable,
    UnsupportedDisplay,
    CalibrationMissing,
}

public sealed record GameHostCheck(GameHostState State, TravelStopCode StopCode);

public sealed record GameObservationResult(
    GameOfferObservation Observation,
    TravelStopCode FailureCode);

public sealed record TravelGameReadResult(
    TravelGameVerificationOutcome Outcome,
    TravelStopCode StopCode,
    GameOfferObservation Observation);
