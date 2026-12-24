using LetsSnipe.Data.Helpers;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsSnipe.Web.Components.Shared.Common;

public sealed partial class StatCard
{
    [Parameter]
    public required string Name { get; set; }

    [Parameter]
    public string? ImageUrl { get; set; }

    [Parameter]
    public string? Tag { get; set; }

    [Parameter]
    public required IReadOnlyList<Stat> Stats { get; set; }

    [Parameter]
    public bool Busy { get; set; }

    public sealed record Stat(
        string Title,
        string? Value,
        string Detail,
        Color Color,
        StatAction? Action = null,
        string? Link = null,
        StatMeter? Meter = null,
        bool Loading = false
    );

    public sealed record StatAction(string Icon, string Text, bool Disabled, Func<Task> Run);

    public sealed record StatMeter(int Percent, int? Mark = null, bool WithValue = false);

    public static string Until(DateTimeOffset time, bool seconds = true)
    {
        return Formatter.FormatDuration(time - DateTimeOffset.UtcNow, seconds);
    }
}
