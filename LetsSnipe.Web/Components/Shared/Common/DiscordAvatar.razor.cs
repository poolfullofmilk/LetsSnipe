using Microsoft.AspNetCore.Components;

namespace LetsSnipe.Web.Components.Shared.Common;

public partial class DiscordAvatar
{
    [Parameter]
    public required string Name { get; set; }

    [Parameter]
    public string? ImageUrl { get; set; }

    // Discord Shows The First Letters Without An Icon
    private string Initials =>
        string.Concat(
            Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Take(2)
                .Select(word => char.ToUpperInvariant(word[0]))
        );
}
