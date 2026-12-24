using Microsoft.AspNetCore.Components;

namespace LetsSnipe.Web.Components.Shared.Common;

public sealed partial class DiscordAvatar
{
    [Parameter]
    public required string Name { get; set; }

    [Parameter]
    public string? ImageUrl { get; set; }

    private string Initials =>
        string.Concat(
            Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Take(2)
                .Select(word => char.ToUpperInvariant(word[0]))
        );
}
