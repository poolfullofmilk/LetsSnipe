using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsSnipe.Web.Components.Layout;

public partial class MainLayout
{
    [Inject]
    public required NavigationManager Navigation { get; set; }

    [Inject]
    public required PinGate Gate { get; set; }

    private void SignOut()
    {
        Navigation.NavigateTo("/Logout", forceLoad: true);
    }

    private Color ColorAt(string path)
    {
        // The Current Page's Button Is Blue, Checked Each Page
        return string.Equals(
            Navigation.ToBaseRelativePath(Navigation.Uri).Split('?', '#')[0],
            path,
            StringComparison.OrdinalIgnoreCase
        )
            ? Color.Info
            : Color.Default;
    }
}
