using System.Globalization;
using Microsoft.AspNetCore.Components;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Application.Services;
using PoEBot.ControlPlane.Services;
using PoEBot.Domain;

namespace PoEBot.ControlPlane.Components.Pages;

public partial class Home : ComponentBase, IDisposable
{
    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    private CancellationTokenSource? _refreshCts;
    private IReadOnlyList<SearchProfileListItem> _profiles = [];
    private IReadOnlyList<FeedOffer> _feed = [];
    private bool _disposed;
    private bool _saving;
    private string? _loadError;
    private string? _formError;
    private string? _actionMessage;
    private string _sourceUrl = string.Empty;
    private string _name = string.Empty;
    private string _currency = "exalted";
    private decimal _maxPrice = 1;
    private long _maxGoldFee = 1000;
    private int _pollIntervalSeconds = 15;
    private SearchProfileId? _editingProfileId;
    private SearchProfileId? _pendingDeleteId;

    [Inject]
    public SearchProfileService Profiles { get; set; } = default!;

    [Inject]
    public FeedQueryService Feed { get; set; } = default!;

    [Inject]
    public PollingWorker Worker { get; set; } = default!;

    protected override async Task OnInitializedAsync()
    {
        await ReloadAsync();
        _refreshCts = new CancellationTokenSource();
        _ = RefreshLoopAsync(_refreshCts.Token);
    }

    private async Task RefreshLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await ReloadAsync();
                await InvokeAsync(StateHasChanged);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Component disposed or circuit closed.
        }
    }

    private async Task ReloadAsync()
    {
        await _reloadGate.WaitAsync();
        try
        {
            _profiles = await Profiles.ListAsync(LocalIdentity.LocalUserId, CancellationToken.None);
            _feed = await Feed.GetFeedAsync(LocalIdentity.LocalUserId, 100, CancellationToken.None);
            _loadError = null;
        }
        catch (Exception)
        {
            _loadError = "Не удалось загрузить состояние панели. Проверьте логи приложения и доступность локальной БД.";
        }
        finally
        {
            _reloadGate.Release();
        }
    }

    private async Task SaveProfileAsync()
    {
        if (_saving)
        {
            return;
        }

        _saving = true;
        _formError = null;
        _actionMessage = null;
        try
        {
            ProfileCommandResult result;
            if (_editingProfileId is { } editingId)
            {
                result = await Profiles.UpdateAsync(
                    LocalIdentity.LocalUserId,
                    new UpdateSearchProfileCommand(
                        editingId,
                        _name,
                        _currency,
                        _maxPrice,
                        _maxGoldFee,
                        _pollIntervalSeconds),
                    CancellationToken.None);
            }
            else
            {
                result = await Profiles.ImportAsync(
                    LocalIdentity.LocalUserId,
                    LocalIdentity.LocalGameAccountId,
                    new ImportSearchProfileCommand(
                        _sourceUrl,
                        _name,
                        _currency,
                        _maxPrice,
                        _maxGoldFee,
                        _pollIntervalSeconds),
                    CancellationToken.None);
            }

            if (!result.IsSuccess)
            {
                _formError = DescribeProfileError(result);
                return;
            }

            _actionMessage = _editingProfileId is null
                ? "Профиль добавлен. Первый опрос соберёт baseline, не создавая кандидатов."
                : "Профиль обновлён.";
            ResetForm();
            await ReloadAsync();
        }
        finally
        {
            _saving = false;
        }
    }

    private async Task ToggleEnabledAsync(SearchProfileListItem item)
    {
        _actionMessage = null;
        var result = await Profiles.SetEnabledAsync(
            LocalIdentity.LocalUserId,
            item.Profile.Id,
            !item.Profile.Enabled,
            CancellationToken.None);
        if (!result.IsSuccess)
        {
            _formError = DescribeProfileError(result);
            return;
        }

        _actionMessage = result.Profile!.Enabled
            ? $"Профиль «{result.Profile.Name}» включён."
            : $"Профиль «{result.Profile.Name}» выключен; baseline и история сохранены.";
        await ReloadAsync();
    }

    private void RequestSync(SearchProfile profile)
    {
        _formError = null;
        _pendingDeleteId = null;
        if (!profile.Enabled)
        {
            _actionMessage = "Профиль выключен. Включите его для синхронизации.";
            return;
        }

        _actionMessage = Worker.RequestManualSync(profile.Id)
            ? $"Профиль «{profile.Name}» поставлен в очередь на синхронизацию."
            : "Не удалось поставить синхронизацию в очередь.";
    }

    private void StartEdit(SearchProfile profile)
    {
        _editingProfileId = profile.Id;
        _pendingDeleteId = null;
        _formError = null;
        _actionMessage = null;
        _sourceUrl = profile.SourceUrl;
        _name = profile.Name;
        _currency = profile.Policy.AllowedCurrency.Value;
        _maxPrice = profile.Policy.MaxPrice.Amount;
        _maxGoldFee = profile.Policy.MaxGoldFee.Value;
        _pollIntervalSeconds = checked((int)profile.PollInterval.TotalSeconds);
    }

    private void RequestDelete(SearchProfile profile)
    {
        _pendingDeleteId = profile.Id;
        _actionMessage = $"Нажмите «Подтвердить удаление» ещё раз, чтобы удалить профиль «{profile.Name}» и его историю.";
    }

    private async Task DeleteAsync(SearchProfile profile)
    {
        _pendingDeleteId = null;
        var deleted = await Profiles.DeleteAsync(LocalIdentity.LocalUserId, profile.Id, CancellationToken.None);
        _actionMessage = deleted
            ? $"Профиль «{profile.Name}» удалён."
            : "Профиль уже не найден.";
        if (_editingProfileId == profile.Id)
        {
            ResetForm();
        }

        await ReloadAsync();
    }

    private async Task SetAutoPollingAsync(bool enabled)
    {
        Worker.SetAutoPolling(enabled);
        _actionMessage = enabled
            ? "Автоопрос включён."
            : "Автоопрос остановлен. Ручная синхронизация остаётся доступна.";
        await ReloadAsync();
    }

    private void ResetForm()
    {
        _sourceUrl = string.Empty;
        _name = string.Empty;
        _currency = "exalted";
        _maxPrice = 1;
        _maxGoldFee = 1000;
        _pollIntervalSeconds = 15;
        _editingProfileId = null;
        _formError = null;
    }

    private string ProfileLabel(SearchProfileId id)
    {
        var profile = _profiles.FirstOrDefault(item => item.Profile.Id == id);
        return profile is null ? id.Value.ToString()[..8] : $"«{profile.Profile.Name}»";
    }

    private static string DescribeProfileError(ProfileCommandResult result) =>
        result.Error switch
        {
            ProfileCommandError.InvalidName => "Укажите название профиля.",
            ProfileCommandError.InvalidCurrency => "Укажите валюту лота (точный строковый ID).",
            ProfileCommandError.InvalidMaxPrice => "Максимальная цена должна быть больше нуля.",
            ProfileCommandError.InvalidMaxGoldFee => "Максимальная комиссия не может быть отрицательной.",
            ProfileCommandError.InvalidPollInterval => "Интервал опроса должен быть от 5 до 3600 секунд.",
            ProfileCommandError.DuplicateProfile => "Профиль с таким же источником, лигой и запросом уже существует.",
            ProfileCommandError.NotFound => "Профиль не найден.",
            ProfileCommandError.InvalidLink => LinkErrorText(result.LinkError),
            _ => "Не удалось сохранить профиль.",
        };

    private static string LinkErrorText(TradeLinkImportError? error) =>
        error switch
        {
            TradeLinkImportError.EmptyUrl => "Вставьте торговую ссылку.",
            TradeLinkImportError.InvalidUrl => "Нужна абсолютная HTTPS-ссылка без логина/пароля и нестандартного порта.",
            TradeLinkImportError.UnsupportedSite => "Поддерживаются только ссылки официального торгового сайта PoE2 (старый и новый домены).",
            TradeLinkImportError.InvalidPath => "Не удалось разобрать путь ссылки. Ожидается …/search/poe2/{лига}/{searchState}.",
            TradeLinkImportError.InvalidLeague => "Не удалось определить лигу из ссылки.",
            TradeLinkImportError.MalformedSearchState => "Не удалось декодировать searchState из ссылки.",
            TradeLinkImportError.QueryTooLarge => "Ссылка или фильтры слишком велики.",
            TradeLinkImportError.InvalidQuery => "В ссылке нет корректного нормализованного запроса поиска.",
            TradeLinkImportError.InstantBuyoutOnlyRequired => "Поиск должен быть только Instant Buyout (статус securable).",
            TradeLinkImportError.ConflictingQueries => "Параметры q и searchState противоречат друг другу.",
            _ => "Некорректная торговая ссылка.",
        };

    private static string ReasonText(DryRunRejectionReason reason) =>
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

    private static string SourceLabel(string sourceId) =>
        sourceId switch
        {
            "pathofexile2" => "pathofexile2.com",
            "pathofexile-legacy" => "www.pathofexile.com/trade2",
            _ => sourceId,
        };

    private static string StatusText(SearchProfileListItem item)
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

    private static string StatusClass(SearchProfileListItem item)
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

    private static string StatusDotClass(SearchProfileListItem item) =>
        StatusClass(item) switch
        {
            "status-error" => "dot-error",
            "status-warning" => "dot-warning",
            "status-ok" => "dot-on",
            _ => "dot-off",
        };

    private static string ItemTitle(OfferSnapshot offer) =>
        !string.IsNullOrWhiteSpace(offer.ItemName)
            ? offer.ItemName
            : !string.IsNullOrWhiteSpace(offer.BaseType)
                ? offer.BaseType
                : "Предмет без названия";

    private static string? ItemSubtitle(OfferSnapshot offer) =>
        !string.IsNullOrWhiteSpace(offer.ItemName) && !string.IsNullOrWhiteSpace(offer.BaseType)
            ? offer.BaseType
            : null;

    private static string FormatPrice(OfferSnapshot offer) =>
        offer.Price is null ? "цена не указана" : offer.Price.Value.ToString();

    private static string FormatFee(OfferSnapshot offer) =>
        offer.GoldFee is null
            ? "не указана"
            : offer.GoldFee.Value.Value.ToString("N0", CultureInfo.InvariantCulture);

    private static string FormatDecimal(decimal value) =>
        value.ToString("0.########", CultureInfo.InvariantCulture);

    private static string FormatTime(DateTimeOffset? value) =>
        value is null
            ? "—"
            : value.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        _reloadGate.Dispose();
        GC.SuppressFinalize(this);
    }
}
