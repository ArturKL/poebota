using PoEBot.Domain;

namespace PoEBot.Application.Models;

public enum LotJourneyStepKind
{
    Published,
    Received,
    DryRun,
    TravelRequested,
    TravelPreparation,
    TravelInitialRequest,
    TravelInDemand,
    TravelContinueRequest,
    TravelTeleportAccepted,
    TravelVerified,
    TravelStopped,
    TravelUnknown,
    Purchase,
}

public enum LotJourneyStepStatus
{
    Completed,
    InProgress,
    Waiting,
    Stopped,
    Unknown,
    Unavailable,
}

public enum LotJourneyOutcome
{
    DryRunRejected,
    AwaitingTravel,
    TravelInProgress,
    TravelVerified,
    TravelStopped,
    TravelUnknown,
}

public sealed record ItemCharacteristicSection(
    string Title,
    IReadOnlyList<string> Lines);

public sealed record ItemCharacteristics(
    string? Name,
    string? BaseType,
    int? ItemLevel,
    IReadOnlyList<string> Flags,
    IReadOnlyList<ItemCharacteristicSection> Sections);

public sealed record LotJourneyStep(
    LotJourneyStepKind Kind,
    string Title,
    LotJourneyStepStatus Status,
    DateTimeOffset? AtUtc,
    long? DurationMs,
    string? Reason);

public sealed record LotTravelSnapshot(
    TravelActionId Id,
    TravelActionStatus Status,
    TravelStopCode StopCode,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? StartedAtUtc,
    DateTimeOffset? InitialAttemptStartedAtUtc,
    DateTimeOffset? InDemandObservedAtUtc,
    DateTimeOffset? ContinueAttemptStartedAtUtc,
    DateTimeOffset? TeleportAcceptedAtUtc,
    DateTimeOffset? CompletedAtUtc);

public sealed record LotJourneyFacts(
    OfferListingId OfferListingId,
    SearchProfileId SearchProfileId,
    DryRunDecisionId DecisionId,
    string ProfileName,
    OfferSnapshot Offer,
    DateTimeOffset FirstObservedAtUtc,
    DryRunOutcome DryRunOutcome,
    IReadOnlyList<DryRunRejectionReason> DryRunReasons,
    DateTimeOffset DryRunEvaluatedAtUtc,
    LotTravelSnapshot? LatestTravel,
    int TravelActionCount,
    ItemCharacteristics? Characteristics = null);

public sealed record LotJourney(
    OfferListingId OfferListingId,
    SearchProfileId SearchProfileId,
    DryRunDecisionId DecisionId,
    string ProfileName,
    OfferSnapshot Offer,
    DateTimeOffset FirstObservedAtUtc,
    DryRunOutcome DryRunOutcome,
    IReadOnlyList<DryRunRejectionReason> DryRunReasons,
    DateTimeOffset DryRunEvaluatedAtUtc,
    LotJourneyOutcome Outcome,
    DateTimeOffset? LastEventAtUtc,
    long? TotalDurationMs,
    TravelActionId? LatestTravelActionId,
    TravelActionStatus? TravelStatus,
    TravelStopCode? StopCode,
    int TravelActionCount,
    IReadOnlyList<LotJourneyStep> Steps,
    ItemCharacteristics? Characteristics = null);
