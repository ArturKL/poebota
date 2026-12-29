using Microsoft.AspNetCore.Components;
using PoEBot.Application.Services;
using PoEBot.Domain;

namespace PoEBot.ControlPlane.Components.Pages;

public partial class ProfileLogs : ComponentBase
{
    private SearchProfile? _profile;
    private bool _loading = true;
    private string? _loadError;

    [Parameter]
    public Guid ProfileId { get; set; }

    [Inject]
    public SearchProfileService Profiles { get; set; } = default!;

    private string DocumentTitle =>
        _profile is null
            ? "poebota — лог профиля"
            : $"poebota — лог {_profile.Name}";

    protected override async Task OnParametersSetAsync()
    {
        _loading = true;
        _loadError = null;
        try
        {
            var profiles = await Profiles.ListAsync(
                LocalIdentity.LocalUserId,
                CancellationToken.None);
            _profile = profiles
                .Select(item => item.Profile)
                .FirstOrDefault(profile => profile.Id.Value == ProfileId);
        }
        catch (Exception)
        {
            _profile = null;
            _loadError = "Не удалось загрузить профиль. Проверьте локальную БД и логи приложения.";
        }
        finally
        {
            _loading = false;
        }
    }
}
