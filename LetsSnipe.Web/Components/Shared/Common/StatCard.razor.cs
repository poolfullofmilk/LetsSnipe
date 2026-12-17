using LetsSnipe.Data.Helpers;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsSnipe.Web.Components.Shared.Common;

public partial class StatCard
{
    [Parameter]
    public required string Name { get; set; }

    [Parameter]
    public string? ImageUrl { get; set; }

    // A Chip Beside The Name, Like Rolling
    [Parameter]
    public string? Tag { get; set; }

    // Three Side By Side, Each With When It Changes
    [Parameter]
    public required IReadOnlyList<Stat> Stats { get; set; }

    // Every Value Spins Together While Mudae Is Being Asked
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

    public sealed record StatAction(string Icon, string Text, bool Disabled, Action Run);

    public sealed record StatMeter(int Percent, int? Mark = null, bool WithValue = false);

    public static string Until(DateTimeOffset time, bool seconds = true)
    {
        // Seconds Only Where The Time Is Exact
        return Formatter.FormatDuration(time - DateTimeOffset.UtcNow, seconds);
    }
}
