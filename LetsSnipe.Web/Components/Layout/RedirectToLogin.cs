using Microsoft.AspNetCore.Components;

namespace LetsSnipe.Web.Components.Layout;

public sealed class RedirectToLogin : ComponentBase
{
    [Inject]
    public required NavigationManager Navigation { get; set; }

    protected override void OnInitialized()
    {
        var returnUrl = "/" + Navigation.ToBaseRelativePath(Navigation.Uri);
        Navigation.NavigateTo($"Login?ReturnUrl={Uri.EscapeDataString(returnUrl)}");
    }
}
