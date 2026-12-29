using System.Globalization;
using PoEBot.Application.Models;
using PoEBot.Domain;

namespace PoEBot.ControlPlane.Components;

public readonly record struct DurationDisplay(string Value, string Fraction, string Unit);

public static class DisplayText
{
    public static string FormatTime(DateTimeOffset? value) =>
        value is null
            ? "—"
            : value.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);

    public static string FormatTimeWithMilliseconds(DateTimeOffset? value) =>
        value is null
            ? "—"
            : value.Value.ToLocalTime().ToString(
                "dd.MM.yyyy HH:mm:ss.fff",
                CultureInfo.InvariantCulture);

    public static DurationDisplay FormatDurationParts(long durationMs)
    {
        if (durationMs < 0)
        {
            durationMs = 0;
        }

        if (durationMs < 1000)
        {
            return new DurationDisplay(FormatMilliseconds(durationMs), string.Empty, "мс");
        }

        if (durationMs < 60_000)
        {
            var wholeSeconds = durationMs / 1000;
            var fractionMilliseconds = durationMs % 1000;
            return new DurationDisplay(
                wholeSeconds.ToString(CultureInfo.InvariantCulture),
                "." + fractionMilliseconds.ToString("000", CultureInfo.InvariantCulture),
                "с");
        }

        var minutes = durationMs / 60_000;
        if (durationMs < 3_600_000)
        {
            var seconds = (durationMs % 60_000) / 1000;
            return new DurationDisplay(
                $"{minutes} мин {seconds}",
                string.Empty,
                "с");
        }

        var hours = durationMs / 3_600_000;
        return new DurationDisplay(hours.ToString(CultureInfo.InvariantCulture), string.Empty, "ч");
    }

    public static string FormatDuration(long? durationMs)
    {
        if (durationMs is null)
        {
            return "—";
        }

        var parts = FormatDurationParts(durationMs.Value);
        return $"{parts.Value}{parts.Fraction} {parts.Unit}";
    }

    private static string FormatMilliseconds(long durationMs) =>
        durationMs
            .ToString("N0", CultureInfo.InvariantCulture)
            .Replace(',', '\u00A0');

    public static string FormatDecimal(decimal value) =>
        value.ToString("0.########", CultureInfo.InvariantCulture);

    public static string ItemTitle(OfferSnapshot offer) =>
        !string.IsNullOrWhiteSpace(offer.ItemName)
            ? offer.ItemName
            : !string.IsNullOrWhiteSpace(offer.BaseType)
                ? offer.BaseType
                : "Предмет без названия";

    public static string? ItemSubtitle(OfferSnapshot offer) =>
        !string.IsNullOrWhiteSpace(offer.ItemName) && !string.IsNullOrWhiteSpace(offer.BaseType)
            ? offer.BaseType
            : null;

    public static string FormatPrice(OfferSnapshot offer) =>
        offer.Price is null ? "цена не указана" : offer.Price.Value.ToString();

    public static string FormatFee(OfferSnapshot offer) =>
        offer.GoldFee is null
            ? "не указана"
            : offer.GoldFee.Value.Value.ToString("N0", CultureInfo.InvariantCulture);

    public static string SourceLabel(string sourceId) =>
        sourceId switch
        {
            "pathofexile2" => "pathofexile2.com",
            "pathofexile-legacy" => "www.pathofexile.com/trade2",
            _ => sourceId,
        };

    public static string BrowserStateText(BrowserSessionState state) =>
        state switch
        {
            BrowserSessionState.SignedIn => "вход выполнен",
            BrowserSessionState.LoginRequired => "требуется ручной вход",
            BrowserSessionState.ChallengeRequired => "требуется проверка сайта",
            BrowserSessionState.NotRunning => "профиль не запущен",
            BrowserSessionState.ProfileLocked => "профиль уже занят",
            _ => "недоступен",
        };

    public static string ProfileStatusText(SearchProfileListItem item)
    {
        if (!item.Profile.Enabled)
        {
            return "Профиль выключен; baseline и история сохранены";
        }

        if (item.State.LastError is not null)
        {
            return $"Ошибка: {item.State.LastError}";
        }

        if (item.State.LastWarning is not null)
        {
            return $"Предупреждение: {item.State.LastWarning}";
        }

        if (!item.State.BaselineEstablished)
        {
            return item.State.LastAttemptAtUtc is null
                ? "Ожидает первого опроса — baseline будет собран без кандидатов"
                : "Baseline ещё не собран";
        }

        return item.State.LastSuccessAtUtc is null
            ? "Baseline собран"
            : $"Активен · последняя синхронизация {FormatTime(item.State.LastSuccessAtUtc)} · новых лотов: {item.State.LastNewListings}";
    }

    public static string ProfileStatusClass(SearchProfileListItem item)
    {
        if (!item.Profile.Enabled)
        {
            return "status-disabled";
        }

        if (item.State.LastError is not null)
        {
            return "status-error";
        }

        if (item.State.LastWarning is not null)
        {
            return "status-warning";
        }

        return item.State.BaselineEstablished ? "status-ok" : "status-waiting";
    }

    public static string ProfileStatusDotClass(SearchProfileListItem item) =>
        ProfileStatusClass(item) switch
        {
            "status-error" => "dot-error",
            "status-warning" => "dot-warning",
            "status-ok" => "dot-on",
            _ => "dot-off",
        };

    public static string JourneyOutcomeText(LotJourneyOutcome outcome) =>
        outcome switch
        {
            LotJourneyOutcome.DryRunRejected => "Отклонён dry-run",
            LotJourneyOutcome.AwaitingTravel => "Ожидает перехода",
            LotJourneyOutcome.TravelInProgress => "Переход выполняется",
            LotJourneyOutcome.TravelVerified => "Витрина проверена",
            LotJourneyOutcome.TravelStopped => "Переход остановлен",
            LotJourneyOutcome.TravelUnknown => "Результат неизвестен",
            _ => outcome.ToString(),
        };

    public static string JourneyOutcomeBadgeClass(LotJourneyOutcome outcome) =>
        outcome switch
        {
            LotJourneyOutcome.DryRunRejected or LotJourneyOutcome.TravelStopped => "badge-error",
            LotJourneyOutcome.TravelInProgress or LotJourneyOutcome.TravelUnknown => "badge-warning",
            LotJourneyOutcome.TravelVerified => "badge-success",
            _ => "badge-muted",
        };

    public static string? StepStatusText(LotJourneyStepStatus status) =>
        status switch
        {
            LotJourneyStepStatus.InProgress => "выполняется",
            LotJourneyStepStatus.Waiting => "ожидает",
            LotJourneyStepStatus.Stopped => "остановлено",
            LotJourneyStepStatus.Unknown => "неизвестно",
            LotJourneyStepStatus.Unavailable => "недоступно",
            _ => null,
        };

    public static string StepCssClass(LotJourneyStepStatus status) =>
        status switch
        {
            LotJourneyStepStatus.InProgress => "step-progress",
            LotJourneyStepStatus.Waiting => "step-waiting",
            LotJourneyStepStatus.Stopped => "step-stopped",
            LotJourneyStepStatus.Unknown => "step-unknown",
            LotJourneyStepStatus.Unavailable => "step-unavailable",
            _ => "step-completed",
        };

    public static string TravelCreateErrorText(TravelActionCreateError? error) =>
        error switch
        {
            TravelActionCreateError.OfferNotFound => "Лот не найден в локальной ленте.",
            TravelActionCreateError.ProfileNotFound => "Профиль поиска не найден.",
            TravelActionCreateError.ProfileAccountMismatch => "Профиль относится к другому игровому аккаунту.",
            TravelActionCreateError.DecisionNotFound => "Решение dry-run для этого лота не найдено.",
            TravelActionCreateError.DecisionIsNotWouldPass => "Лот не прошёл dry-run; проверка перехода запрещена.",
            TravelActionCreateError.MissingExecutionData => "В лоте нет обязательных цены, комиссии или названия предмета.",
            TravelActionCreateError.UnsupportedSource => "Для перехода поддерживается только новый домен pathofexile2.com.",
            TravelActionCreateError.ActiveActionExists => "По аккаунту уже есть активное действие.",
            _ => "Некорректный выбор лота для проверки перехода.",
        };
}
