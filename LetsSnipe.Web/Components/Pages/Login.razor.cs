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
        // Nothing To Ask On This PC Without A PIN
        if (Gate.IsOpen)
        {
            Navigation.NavigateTo(PinGate.LocalOrHome(ReturnUrl));
        }
    }

    private async Task PinChangedAsync(string? pin)
    {
        // Sent On Enter Or Leaving, Typing Stays On The Phone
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
            // A Focused Field Keeps Its Text Unless Cleared Itself
            if (_field is not null)
            {
                await _field.ClearAsync();
            }

            _problem = problem;
            return;
        }

        // A Full Load, Only A Request Can Set The Cookie
        _busy = true;
        var returnUrl = Uri.EscapeDataString(PinGate.LocalOrHome(ReturnUrl));
        Navigation.NavigateTo(
            $"Login/Finish?ticket={ticket}&returnUrl={returnUrl}",
            forceLoad: true
        );
    }
}
