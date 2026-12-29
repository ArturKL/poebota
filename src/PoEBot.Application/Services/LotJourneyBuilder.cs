using PoEBot.Application.Models;
using PoEBot.Domain;

namespace PoEBot.Application.Services;

public static class LotJourneyBuilder
{
    public static LotJourney Build(LotJourneyFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var steps = new List<LotJourneyStep>();
        DateTimeOffset? previousAtUtc = null;

        void AddTimed(
            LotJourneyStepKind kind,
            string title,
            LotJourneyStepStatus status,
            DateTimeOffset? atUtc,
            string? reason = null)
        {
            long? durationMs = null;
            if (status != LotJourneyStepStatus.InProgress &&
                atUtc is not null &&
                previousAtUtc is not null &&
                atUtc.Value >= previousAtUtc.Value)
            {
                durationMs = (long)Math.Round(
                    (atUtc.Value - previousAtUtc.Value).TotalMilliseconds,
                    MidpointRounding.AwayFromZero);
            }

            steps.Add(new LotJourneyStep(kind, title, status, atUtc, durationMs, reason));
            if (atUtc is not null)
            {
                previousAtUtc = atUtc;
            }
        }

        void AddPending(
            LotJourneyStepKind kind,
            string title,
            LotJourneyStepStatus status,
            string? reason = null) =>
            steps.Add(new LotJourneyStep(kind, title, status, null, null, reason));

        if (facts.Offer.IndexedAt is { } publishedAtUtc)
        {
            AddTimed(
                LotJourneyStepKind.Published,
                "Лот опубликован",
                LotJourneyStepStatus.Completed,
                publishedAtUtc);
        }
        else
        {
            AddTimed(
                LotJourneyStepKind.Published,
                "Лот опубликован",
                LotJourneyStepStatus.Unavailable,
                null,
                "Время публикации не указано в ответе API.");
        }

        AddTimed(
            LotJourneyStepKind.Received,
            "Бот получил лот",
            LotJourneyStepStatus.Completed,
            facts.FirstObservedAtUtc);

        if (facts.DryRunOutcome == DryRunOutcome.WouldPass)
        {
            AddTimed(
                LotJourneyStepKind.DryRun,
                "Dry-run пройден",
                LotJourneyStepStatus.Completed,
                facts.DryRunEvaluatedAtUtc);
        }
        else
        {
            AddTimed(
                LotJourneyStepKind.DryRun,
                "Dry-run отклонён",
                LotJourneyStepStatus.Stopped,
                facts.DryRunEvaluatedAtUtc,
                DryRunReasonsText(facts.DryRunReasons));
        }

        if (facts.DryRunOutcome == DryRunOutcome.WouldPass)
        {
            if (facts.LatestTravel is { } travel)
            {
                AddTravelSteps(travel);
            }
            else
            {
                AddPending(
                    LotJourneyStepKind.TravelRequested,
                    "Переход не запускался",
                    LotJourneyStepStatus.Waiting,
                    "Ожидает ручного запуска из лога лота.");
            }
        }

        var outcome = facts.DryRunOutcome == DryRunOutcome.Rejected
            ? LotJourneyOutcome.DryRunRejected
            : facts.LatestTravel is null
                ? LotJourneyOutcome.AwaitingTravel
                : facts.LatestTravel.Status switch
                {
                    TravelActionStatus.Verified => LotJourneyOutcome.TravelVerified,
                    TravelActionStatus.Stopped => LotJourneyOutcome.TravelStopped,
                    TravelActionStatus.Unknown => LotJourneyOutcome.TravelUnknown,
                    _ => LotJourneyOutcome.TravelInProgress,
                };

        DateTimeOffset? lastEventAtUtc = null;
        foreach (var step in steps)
        {
            if (step.AtUtc is { } atUtc &&
                (lastEventAtUtc is null || atUtc > lastEventAtUtc.Value))
            {
                lastEventAtUtc = atUtc;
            }
        }

        var startAtUtc = facts.Offer.IndexedAt ?? facts.FirstObservedAtUtc;
        long? totalDurationMs = lastEventAtUtc is { } last && last >= startAtUtc
            ? (long)Math.Round(
                (last - startAtUtc).TotalMilliseconds,
                MidpointRounding.AwayFromZero)
            : null;

        return new LotJourney(
            facts.OfferListingId,
            facts.SearchProfileId,
            facts.DecisionId,
            facts.ProfileName,
            facts.Offer,
            facts.FirstObservedAtUtc,
            facts.DryRunOutcome,
            facts.DryRunReasons,
            facts.DryRunEvaluatedAtUtc,
            outcome,
            lastEventAtUtc,
            totalDurationMs,
            facts.LatestTravel?.Id,
            facts.LatestTravel?.Status,
            facts.LatestTravel?.StopCode,
            facts.TravelActionCount,
            steps,
            facts.Characteristics);

        void AddTravelSteps(LotTravelSnapshot travel)
        {
            AddTimed(
                LotJourneyStepKind.TravelRequested,
                "Переход запрошен",
                LotJourneyStepStatus.Completed,
                travel.CreatedAtUtc);

            if (travel.StartedAtUtc is { } startedAtUtc)
            {
                AddTimed(
                    LotJourneyStepKind.TravelPreparation,
                    "Подготовка браузера",
                    travel.Status == TravelActionStatus.Preparing
                        ? LotJourneyStepStatus.InProgress
                        : LotJourneyStepStatus.Completed,
                    startedAtUtc);
            }

            if (travel.InitialAttemptStartedAtUtc is { } initialAttemptAtUtc)
            {
                AddTimed(
                    LotJourneyStepKind.TravelInitialRequest,
                    "Запрос перехода отправлен",
                    travel.Status == TravelActionStatus.InitialRequestInFlight
                        ? LotJourneyStepStatus.InProgress
                        : LotJourneyStepStatus.Completed,
                    initialAttemptAtUtc);
            }

            if (travel.InDemandObservedAtUtc is { } inDemandAtUtc)
            {
                AddTimed(
                    LotJourneyStepKind.TravelInDemand,
                    "Сайт ответил in demand",
                    LotJourneyStepStatus.Completed,
                    inDemandAtUtc,
                    "Разрешён один автоматический continue.");
            }

            if (travel.ContinueAttemptStartedAtUtc is { } continueAttemptAtUtc)
            {
                AddTimed(
                    LotJourneyStepKind.TravelContinueRequest,
                    "Запрос continue отправлен",
                    travel.Status == TravelActionStatus.ContinueRequestInFlight
                        ? LotJourneyStepStatus.InProgress
                        : LotJourneyStepStatus.Completed,
                    continueAttemptAtUtc);
            }

            if (travel.TeleportAcceptedAtUtc is { } acceptedAtUtc)
            {
                AddTimed(
                    LotJourneyStepKind.TravelTeleportAccepted,
                    "Телепорт принят",
                    LotJourneyStepStatus.Completed,
                    acceptedAtUtc);
            }

            switch (travel.Status)
            {
                case TravelActionStatus.Pending:
                    AddPending(
                        LotJourneyStepKind.TravelRequested,
                        "Ожидает выполнения",
                        LotJourneyStepStatus.InProgress);
                    break;
                case TravelActionStatus.Preparing when travel.StartedAtUtc is null:
                    AddPending(
                        LotJourneyStepKind.TravelPreparation,
                        "Подготовка браузера",
                        LotJourneyStepStatus.InProgress);
                    break;
                case TravelActionStatus.InitialRequestInFlight when travel.InitialAttemptStartedAtUtc is null:
                    AddPending(
                        LotJourneyStepKind.TravelInitialRequest,
                        "Ожидание ответа на запрос перехода",
                        LotJourneyStepStatus.InProgress);
                    break;
                case TravelActionStatus.InDemand:
                    AddPending(
                        LotJourneyStepKind.TravelInDemand,
                        "Ожидание одного автоматического continue",
                        LotJourneyStepStatus.InProgress);
                    break;
                case TravelActionStatus.ContinueRequestInFlight when travel.ContinueAttemptStartedAtUtc is null:
                    AddPending(
                        LotJourneyStepKind.TravelContinueRequest,
                        "Ожидание ответа на continue",
                        LotJourneyStepStatus.InProgress);
                    break;
                case TravelActionStatus.TeleportAccepted:
                case TravelActionStatus.Verifying:
                    AddPending(
                        LotJourneyStepKind.TravelVerified,
                        "Проверка витрины",
                        LotJourneyStepStatus.InProgress);
                    break;
                case TravelActionStatus.Verified:
                    AddTimed(
                        LotJourneyStepKind.TravelVerified,
                        "Витрина проверена",
                        LotJourneyStepStatus.Completed,
                        travel.CompletedAtUtc);
                    AddPending(
                        LotJourneyStepKind.Purchase,
                        "Покупка и подтверждение покупки",
                        LotJourneyStepStatus.Unavailable,
                        "Покупка ещё не реализована в текущем срезе.");
                    break;
                case TravelActionStatus.Stopped:
                    AddTimed(
                        LotJourneyStepKind.TravelStopped,
                        "Переход остановлен",
                        LotJourneyStepStatus.Stopped,
                        travel.CompletedAtUtc,
                        TravelStopReasonText(travel.StopCode));
                    break;
                case TravelActionStatus.Unknown:
                    AddTimed(
                        LotJourneyStepKind.TravelUnknown,
                        "Результат перехода неизвестен",
                        LotJourneyStepStatus.Unknown,
                        travel.CompletedAtUtc,
                        TravelStopReasonText(travel.StopCode));
                    break;
            }
        }
    }

    private static string DryRunReasonsText(IReadOnlyList<DryRunRejectionReason> reasons)
    {
        if (reasons.Count == 0)
        {
            return "Причина отклонения не указана.";
        }

        return "Причины: " + string.Join("; ", reasons.Select(DryRunReasonText));
    }

    private static string DryRunReasonText(DryRunRejectionReason reason) =>
        reason switch
        {
            DryRunRejectionReason.NotInstantBuyoutOnly => "поиск не Instant Buyout Only",
            DryRunRejectionReason.ListingIndexedAtMissing => "неизвестно время индексации лота",
            DryRunRejectionReason.ListingPredatesBaseline => "лот проиндексирован до baseline",
            DryRunRejectionReason.PriceMissing => "не указана цена",
            DryRunRejectionReason.CurrencyNotAllowed => "валюта не разрешена",
            DryRunRejectionReason.PriceAboveMaximum => "цена выше лимита",
            DryRunRejectionReason.GoldFeeMissing => "не указана комиссия золотом",
            DryRunRejectionReason.GoldFeeAboveMaximum => "комиссия выше лимита",
            _ => reason.ToString(),
        };

    private static string TravelStopReasonText(TravelStopCode code) =>
        code switch
        {
            TravelStopCode.None => "Причина не указана.",
            TravelStopCode.InvalidSelection => "некорректный выбор лота",
            TravelStopCode.ActiveActionExists => "уже есть активное действие",
            TravelStopCode.SessionUnavailable => "сессия сайта недоступна",
            TravelStopCode.LoginRequired => "требуется вход в профиль Chrome",
            TravelStopCode.ChallengeRequired => "требуется ручная проверка сайта",
            TravelStopCode.AccountMismatch => "аккаунт сайта не совпал с игрой",
            TravelStopCode.BrowserUnavailable => "браузерный профиль недоступен",
            TravelStopCode.ProfileLocked => "профиль Chrome уже занят",
            TravelStopCode.OfferMissing => "лот не найден в свежей выдаче",
            TravelStopCode.OfferChanged => "лот изменился или исчез",
            TravelStopCode.CurrencyMismatch => "валюта не совпала",
            TravelStopCode.PriceMismatch => "цена не совпала",
            TravelStopCode.FeeMismatch => "комиссия не совпала",
            TravelStopCode.TokenMissing => "сайт не выдал hideout_token",
            TravelStopCode.TokenExpired => "hideout_token истёк",
            TravelStopCode.TokenInvalid => "hideout_token некорректен",
            TravelStopCode.RateLimited => "лимит запросов сайта",
            TravelStopCode.ServerRejected => "сайт отклонил запрос",
            TravelStopCode.InDemandAgain => "in demand повторился после continue",
            TravelStopCode.ContinueRejected => "continue отклонён",
            TravelStopCode.GameUnavailable => "игра недоступна",
            TravelStopCode.GameWindowNotForeground => "окно игры не в фокусе",
            TravelStopCode.FocusLost => "фокус потерян",
            TravelStopCode.DesktopUnavailable => "нет интерактивного рабочего стола",
            TravelStopCode.CalibrationMissing => "нет калибровки",
            TravelStopCode.UnsupportedDisplay => "неподдерживаемое разрешение или язык",
            TravelStopCode.ScreenUnknown => "неизвестный экран игры",
            TravelStopCode.MerchantNotDetected => "окно MERCHANT не найдено",
            TravelStopCode.HighlightMissing => "фиолетовая подсветка не найдена",
            TravelStopCode.ItemUnreadable => "предмет не прочитан",
            TravelStopCode.ItemMismatch => "предмет не совпал",
            TravelStopCode.PriceUnreadable => "цена не прочитана",
            TravelStopCode.CurrencyUnreadable => "валюта не прочитана",
            TravelStopCode.FeeUnreadable => "комиссия не прочитана",
            TravelStopCode.VerificationUnavailable => "для сверки нужно разрешённое наведение",
            TravelStopCode.OperationTimedOut => "таймаут ожидания",
            TravelStopCode.ProtocolError => "неожиданный ответ или ошибка протокола",
            TravelStopCode.Interrupted => "действие прервано",
            TravelStopCode.OperatorStopped => "остановлено пользователем",
            _ => code.ToString(),
        };
}
