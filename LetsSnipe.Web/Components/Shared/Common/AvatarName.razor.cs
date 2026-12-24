using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsSnipe.Web.Components.Shared.Common;

public sealed partial class AvatarName
{
    [Parameter]
    public required string Name { get; set; }

    [Parameter]
    public string? ImageUrl { get; set; }

    [Parameter]
    public Typo Typo { get; set; } = Typo.body2;
}
