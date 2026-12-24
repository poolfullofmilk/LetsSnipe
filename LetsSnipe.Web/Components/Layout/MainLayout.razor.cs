using Microsoft.AspNetCore.Components;

namespace LetsSnipe.Web.Components.Layout;

public sealed partial class MainLayout
{
    [Inject]
    public required NavigationManager Navigation { get; set; }

    [Inject]
    public required PinGate Gate { get; set; }

    private void SignOut()
    {
        Navigation.NavigateTo("/Logout", forceLoad: true);
    }
}
