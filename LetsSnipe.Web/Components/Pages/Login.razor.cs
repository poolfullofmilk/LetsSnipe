using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsSnipe.Web.Components.Pages;

public sealed partial class Login
{
    [Inject]
    public required PinGate Gate { get; set; }

    [Inject]
    public required NavigationManager Navigation { get; set; }

    [SupplyParameterFromQuery(Name = "ReturnUrl")]
    public string? ReturnUrl { get; set; }

    private MudTextField<string>? _field;
    private string? _pin;
    private bool _remember = true;
    private bool _busy;
    private string? _problem;

    protected override void OnInitialized()
    {
        if (Gate.IsOpen)
        {
            Navigation.NavigateTo(PinGate.LocalOrHome(ReturnUrl));
        }
    }

    private async Task PinChangedAsync(string? pin)
    {
        _pin = pin;
        await SignInAsync();
    }

    private async Task SignInAsync()
    {
        if (_pin?.Count(char.IsDigit) is not 6)
        {
            return;
        }

        var (ticket, problem) = Gate.TryPin(_pin, _remember);
        if (ticket is null)
        {
            _pin = null;
            if (_field is not null)
            {
                await _field.ClearAsync();
            }

            _problem = problem;
            return;
        }

        _busy = true;
        var returnUrl = Uri.EscapeDataString(PinGate.LocalOrHome(ReturnUrl));
        Navigation.NavigateTo(
            $"Login/Finish?ticket={ticket}&returnUrl={returnUrl}",
            forceLoad: true
        );
    }
}
