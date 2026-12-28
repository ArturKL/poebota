namespace PoEBot.Domain;

public enum TravelActionStatus
{
    Pending,
    Preparing,
    InitialRequestInFlight,
    InDemand,
    ContinueRequestInFlight,
    TeleportAccepted,
    Verifying,
    Verified,
    Stopped,
    Unknown,
}

public enum TravelTeleportSource
{
    None,
    InitialRequest,
    ContinueRequest,
}

public enum TravelStopCode
{
    None,
    InvalidSelection,
    ActiveActionExists,
    SessionUnavailable,
    LoginRequired,
    ChallengeRequired,
    AccountMismatch,
    BrowserUnavailable,
    ProfileLocked,
    OfferMissing,
    OfferChanged,
    CurrencyMismatch,
    PriceMismatch,
    FeeMismatch,
    TokenMissing,
    TokenExpired,
    TokenInvalid,
    RateLimited,
    ServerRejected,
    InDemandAgain,
    ContinueRejected,
    GameUnavailable,
    GameWindowNotForeground,
    FocusLost,
    DesktopUnavailable,
    CalibrationMissing,
    UnsupportedDisplay,
    ScreenUnknown,
    MerchantNotDetected,
    HighlightMissing,
    ItemUnreadable,
    ItemMismatch,
    PriceUnreadable,
    CurrencyUnreadable,
    FeeUnreadable,
    VerificationUnavailable,
    OperationTimedOut,
    ProtocolError,
    Interrupted,
    OperatorStopped,
}

public enum InDemandObservationKind
{
    InitialRequest,
    AfterContinue,
}

public enum TravelGameVerificationOutcome
{
    Verified,
    Mismatch,
    Unavailable,
}

public sealed record TravelExpectation
{
    public SourceId SourceId { get; }
    public LeagueId LeagueId { get; }
    public ListingId ListingId { get; }
    public string? ItemName { get; }
    public string? BaseType { get; }
    public Money Price { get; }
    public GoldAmount GoldFee { get; }
    public string? Seller { get; }
    public DateTimeOffset? IndexedAt { get; }

    public TravelExpectation(
        SourceId sourceId,
        LeagueId leagueId,
        ListingId listingId,
        string? itemName,
        string? baseType,
        Money price,
        GoldAmount goldFee,
        string? seller,
        DateTimeOffset? indexedAt)
    {
        if (string.IsNullOrWhiteSpace(itemName) && string.IsNullOrWhiteSpace(baseType))
        {
            throw new ArgumentException("Travel expectation requires an item name or base type.");
        }

        SourceId = sourceId;
        LeagueId = leagueId;
        ListingId = listingId;
        ItemName = TravelText.CleanOptional(itemName);
        BaseType = TravelText.CleanOptional(baseType);
        Price = price;
        GoldFee = goldFee;
        Seller = TravelText.CleanOptional(seller);
        IndexedAt = indexedAt;
    }

    public string DisplayName =>
        !string.IsNullOrWhiteSpace(ItemName)
            ? ItemName!
            : BaseType ?? "Предмет без названия";
}

public sealed record GameOfferObservation(
    bool MerchantDetected,
    bool PurpleHighlightDetected,
    string? ItemName,
    string? BaseType,
    decimal? PriceAmount,
    string? CurrencyId,
    long? GoldFee);

public sealed record TravelGameVerificationResult(
    TravelGameVerificationOutcome Outcome,
    TravelStopCode StopCode);

public sealed record InDemandObservation
{
    public InDemandObservationId Id { get; }
    public TravelActionId TravelActionId { get; }
    public OfferListingId OfferListingId { get; }
    public UserId OwnerId { get; }
    public GameAccountId AccountId { get; }
    public DateTimeOffset ObservedAtUtc { get; }
    public InDemandObservationKind Kind { get; }

    public InDemandObservation(
        InDemandObservationId id,
        TravelActionId travelActionId,
        OfferListingId offerListingId,
        UserId ownerId,
        GameAccountId accountId,
        DateTimeOffset observedAtUtc,
        InDemandObservationKind kind)
    {
        Id = id;
        TravelActionId = travelActionId;
        OfferListingId = offerListingId;
        OwnerId = ownerId;
        AccountId = accountId;
        ObservedAtUtc = observedAtUtc;
        Kind = kind;
    }
}

public sealed class TravelAction
{
    public TravelActionId Id { get; }
    public UserId OwnerId { get; }
    public GameAccountId AccountId { get; }
    public OfferListingId OfferListingId { get; }
    public SearchProfileId SearchProfileId { get; }
    public DryRunDecisionId DecisionId { get; }
    public TravelExpectation ExpectedOffer { get; }
    public string QueryJson { get; }
    public bool AllowReadOnlyHover { get; }
    public TravelActionStatus Status { get; private set; }
    public TravelStopCode StopCode { get; private set; }
    public TravelTeleportSource TeleportAcceptedBy { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; }
    public DateTimeOffset? StartedAtUtc { get; private set; }
    public DateTimeOffset? CompletedAtUtc { get; private set; }
    public DateTimeOffset? InitialAttemptStartedAtUtc { get; private set; }
    public DateTimeOffset? InDemandObservedAtUtc { get; private set; }
    public DateTimeOffset? ContinueAttemptStartedAtUtc { get; private set; }
    public DateTimeOffset? TeleportAcceptedAtUtc { get; private set; }

    public bool IsTerminal => Status is TravelActionStatus.Verified
        or TravelActionStatus.Stopped
        or TravelActionStatus.Unknown;

    public bool IsActive => !IsTerminal;

    private TravelAction(
        TravelActionId id,
        UserId ownerId,
        GameAccountId accountId,
        OfferListingId offerListingId,
        SearchProfileId searchProfileId,
        DryRunDecisionId decisionId,
        TravelExpectation expectedOffer,
        string queryJson,
        bool allowReadOnlyHover,
        DateTimeOffset createdAtUtc)
    {
        if (string.IsNullOrWhiteSpace(queryJson))
        {
            throw new ArgumentException("Search query is required.", nameof(queryJson));
        }

        Id = id;
        OwnerId = ownerId;
        AccountId = accountId;
        OfferListingId = offerListingId;
        SearchProfileId = searchProfileId;
        DecisionId = decisionId;
        ExpectedOffer = expectedOffer ?? throw new ArgumentNullException(nameof(expectedOffer));
        QueryJson = queryJson;
        AllowReadOnlyHover = allowReadOnlyHover;
        CreatedAtUtc = createdAtUtc;
        Status = TravelActionStatus.Pending;
        StopCode = TravelStopCode.None;
        TeleportAcceptedBy = TravelTeleportSource.None;
    }

    public static TravelAction Create(
        TravelActionId id,
        UserId ownerId,
        GameAccountId accountId,
        OfferListingId offerListingId,
        SearchProfileId searchProfileId,
        DryRunDecisionId decisionId,
        TravelExpectation expectedOffer,
        string queryJson,
        DateTimeOffset createdAtUtc,
        bool allowReadOnlyHover = false) =>
        new(
            id,
            ownerId,
            accountId,
            offerListingId,
            searchProfileId,
            decisionId,
            expectedOffer,
            queryJson,
            allowReadOnlyHover,
            createdAtUtc);

    public static TravelAction Restore(
        TravelActionId id,
        UserId ownerId,
        GameAccountId accountId,
        OfferListingId offerListingId,
        SearchProfileId searchProfileId,
        DryRunDecisionId decisionId,
        TravelExpectation expectedOffer,
        string queryJson,
        bool allowReadOnlyHover,
        TravelActionStatus status,
        TravelStopCode stopCode,
        TravelTeleportSource teleportAcceptedBy,
        DateTimeOffset createdAtUtc,
        DateTimeOffset? startedAtUtc,
        DateTimeOffset? completedAtUtc,
        DateTimeOffset? initialAttemptStartedAtUtc,
        DateTimeOffset? inDemandObservedAtUtc,
        DateTimeOffset? continueAttemptStartedAtUtc,
        DateTimeOffset? teleportAcceptedAtUtc)
    {
        var action = new TravelAction(
            id,
            ownerId,
            accountId,
            offerListingId,
            searchProfileId,
            decisionId,
            expectedOffer,
            queryJson,
            allowReadOnlyHover,
            createdAtUtc)
        {
            Status = status,
            StopCode = stopCode,
            TeleportAcceptedBy = teleportAcceptedBy,
            StartedAtUtc = startedAtUtc,
            CompletedAtUtc = completedAtUtc,
            InitialAttemptStartedAtUtc = initialAttemptStartedAtUtc,
            InDemandObservedAtUtc = inDemandObservedAtUtc,
            ContinueAttemptStartedAtUtc = continueAttemptStartedAtUtc,
            TeleportAcceptedAtUtc = teleportAcceptedAtUtc,
        };
        return action;
    }

    public void BeginPreparation(DateTimeOffset atUtc)
    {
        RequireStatus(TravelActionStatus.Pending);
        StartedAtUtc = atUtc;
        Status = TravelActionStatus.Preparing;
    }

    public void MarkInitialAttempt(DateTimeOffset atUtc)
    {
        RequireStatus(TravelActionStatus.Preparing);
        if (InitialAttemptStartedAtUtc is not null)
        {
            throw new InvalidOperationException("The initial travel request was already attempted.");
        }

        StartedAtUtc ??= atUtc;
        InitialAttemptStartedAtUtc = atUtc;
        Status = TravelActionStatus.InitialRequestInFlight;
    }

    public void AcceptInitialTeleport(DateTimeOffset atUtc)
    {
        RequireStatus(TravelActionStatus.InitialRequestInFlight);
        AcceptTeleport(TravelTeleportSource.InitialRequest, atUtc);
    }

    public void MarkInDemand(DateTimeOffset atUtc)
    {
        RequireStatus(TravelActionStatus.InitialRequestInFlight);
        InDemandObservedAtUtc ??= atUtc;
        Status = TravelActionStatus.InDemand;
    }

    public void MarkContinueAttempt(DateTimeOffset atUtc)
    {
        RequireStatus(TravelActionStatus.InDemand);
        if (InDemandObservedAtUtc is null)
        {
            throw new InvalidOperationException("In-demand marker is required before a continue request.");
        }

        if (ContinueAttemptStartedAtUtc is not null)
        {
            throw new InvalidOperationException("A continue request was already attempted.");
        }

        ContinueAttemptStartedAtUtc = atUtc;
        Status = TravelActionStatus.ContinueRequestInFlight;
    }

    public void AcceptContinueTeleport(DateTimeOffset atUtc)
    {
        RequireStatus(TravelActionStatus.ContinueRequestInFlight);
        AcceptTeleport(TravelTeleportSource.ContinueRequest, atUtc);
    }

    public void BeginVerification(DateTimeOffset atUtc)
    {
        RequireStatus(TravelActionStatus.TeleportAccepted);
        Status = TravelActionStatus.Verifying;
    }

    public void MarkVerified(DateTimeOffset atUtc)
    {
        RequireStatus(TravelActionStatus.Verifying);
        StopCode = TravelStopCode.None;
        Status = TravelActionStatus.Verified;
        CompletedAtUtc = atUtc;
    }

    public void Stop(TravelStopCode code, DateTimeOffset atUtc)
    {
        if (code == TravelStopCode.None)
        {
            throw new ArgumentException("A stop code is required.", nameof(code));
        }

        if (IsTerminal)
        {
            throw new InvalidOperationException($"Action is already terminal ({Status}).");
        }

        StopCode = code;
        Status = TravelActionStatus.Stopped;
        CompletedAtUtc = atUtc;
    }

    public void MarkUnknown(TravelStopCode code, DateTimeOffset atUtc)
    {
        if (code == TravelStopCode.None)
        {
            throw new ArgumentException("An unknown-result code is required.", nameof(code));
        }

        if (Status is not (TravelActionStatus.InitialRequestInFlight or TravelActionStatus.ContinueRequestInFlight))
        {
            throw new InvalidOperationException("Unknown is only allowed for an in-flight travel request.");
        }

        StopCode = code;
        Status = TravelActionStatus.Unknown;
        CompletedAtUtc = atUtc;
    }

    private void AcceptTeleport(TravelTeleportSource source, DateTimeOffset atUtc)
    {
        if (TeleportAcceptedAtUtc is not null)
        {
            throw new InvalidOperationException("The teleport was already accepted.");
        }

        TeleportAcceptedAtUtc = atUtc;
        TeleportAcceptedBy = source;
        Status = TravelActionStatus.TeleportAccepted;
    }

    private void RequireStatus(TravelActionStatus expected)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException($"Cannot perform operation in status {Status}; expected {expected}.");
        }
    }
}

public static class TravelText
{
    public static string Normalize(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Trim()
            .ToLowerInvariant();
    }

    public static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : Normalize(value);

    public static string? CleanOptional(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();

    public static bool AreEqual(string? left, string? right) =>
        string.Equals(NormalizeOptional(left), NormalizeOptional(right), StringComparison.Ordinal);
}

public static class TravelOfferComparer
{
    public static TravelStopCode? CompareFresh(TravelExpectation expected, OfferSnapshot fresh)
    {
        if (fresh.SourceId != expected.SourceId ||
            fresh.LeagueId != expected.LeagueId ||
            fresh.ListingId != expected.ListingId)
        {
            return TravelStopCode.OfferChanged;
        }

        if (!TravelText.AreEqual(expected.ItemName, fresh.ItemName) ||
            !TravelText.AreEqual(expected.BaseType, fresh.BaseType))
        {
            return TravelStopCode.ItemMismatch;
        }

        if (fresh.Price is null)
        {
            return TravelStopCode.PriceUnreadable;
        }

        if (fresh.Price.Value.Currency != expected.Price.Currency)
        {
            return TravelStopCode.CurrencyMismatch;
        }

        if (fresh.Price.Value.Amount != expected.Price.Amount)
        {
            return TravelStopCode.PriceMismatch;
        }

        if (fresh.GoldFee is null)
        {
            return TravelStopCode.FeeUnreadable;
        }

        if (fresh.GoldFee.Value.Value != expected.GoldFee.Value)
        {
            return TravelStopCode.FeeMismatch;
        }

        if (!TravelText.AreEqual(expected.Seller, fresh.Seller))
        {
            return TravelStopCode.OfferChanged;
        }

        return null;
    }

    public static TravelGameVerificationResult VerifyGame(
        TravelExpectation expected,
        GameOfferObservation observation)
    {
        if (!observation.MerchantDetected)
        {
            return Unavailable(TravelStopCode.MerchantNotDetected);
        }

        if (!observation.PurpleHighlightDetected)
        {
            return Unavailable(TravelStopCode.HighlightMissing);
        }

        if (!string.IsNullOrWhiteSpace(expected.ItemName))
        {
            if (string.IsNullOrWhiteSpace(observation.ItemName))
            {
                return Unavailable(TravelStopCode.ItemUnreadable);
            }

            if (!TravelText.AreEqual(expected.ItemName, observation.ItemName))
            {
                return Unavailable(TravelStopCode.ItemMismatch, mismatch: true);
            }
        }

        if (!string.IsNullOrWhiteSpace(expected.BaseType))
        {
            if (string.IsNullOrWhiteSpace(observation.BaseType))
            {
                return Unavailable(TravelStopCode.ItemUnreadable);
            }

            if (!TravelText.AreEqual(expected.BaseType, observation.BaseType))
            {
                return Unavailable(TravelStopCode.ItemMismatch, mismatch: true);
            }
        }

        if (observation.PriceAmount is null)
        {
            return Unavailable(TravelStopCode.PriceUnreadable);
        }

        if (observation.PriceAmount.Value != expected.Price.Amount)
        {
            return Unavailable(TravelStopCode.PriceMismatch, mismatch: true);
        }

        if (string.IsNullOrWhiteSpace(observation.CurrencyId))
        {
            return Unavailable(TravelStopCode.CurrencyUnreadable);
        }

        if (!string.Equals(
                observation.CurrencyId.Trim(),
                expected.Price.Currency.Value,
                StringComparison.OrdinalIgnoreCase))
        {
            return Unavailable(TravelStopCode.CurrencyMismatch, mismatch: true);
        }

        if (observation.GoldFee is null)
        {
            return Unavailable(TravelStopCode.FeeUnreadable);
        }

        if (observation.GoldFee.Value != expected.GoldFee.Value)
        {
            return Unavailable(TravelStopCode.FeeMismatch, mismatch: true);
        }

        return new TravelGameVerificationResult(TravelGameVerificationOutcome.Verified, TravelStopCode.None);
    }

    private static TravelGameVerificationResult Unavailable(TravelStopCode code, bool mismatch = false) =>
        new(
            mismatch ? TravelGameVerificationOutcome.Mismatch : TravelGameVerificationOutcome.Unavailable,
            code);
}
