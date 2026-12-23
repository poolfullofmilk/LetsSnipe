using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsSnipe.Web.Components.Pages;

public partial class Login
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
        if (pin?.Trim().Length == 6)
        {
            await SignInAsync();
        }
    }

    private async Task SignInAsync()
    {
        var (ticket, problem) = Gate.TryPin(_pin, _remember);
        if (ticket is null)
        {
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
