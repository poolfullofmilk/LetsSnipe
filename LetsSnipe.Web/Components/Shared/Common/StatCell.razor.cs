using System.Globalization;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using static LetsSnipe.Web.Components.Shared.Common.StatCard;

namespace LetsSnipe.Web.Components.Shared.Common;

public sealed partial class StatCell
{
    [Parameter]
    public required Stat Stat { get; set; }

    [Parameter]
    public bool Busy { get; set; }

    private bool Spins => Busy || Stat.Loading;

    private bool ShowsValue => Stat.Value is null || Stat.Meter is null or { WithValue: true };

    private bool ShowsDetail => !Spins && Stat.Value is not null;

    private Color ValueColor => Stat.Meter is null ? Stat.Color : Color.Default;

    private static string MeterClass(StatMeter meter)
    {
        return meter.WithValue ? "stat-meter my-1" : "stat-line stat-meter";
    }

    private static int MaxOf(StatMeter meter)
    {
        return Math.Max(meter.Percent, 100);
    }

    private static string MarkStyle(StatMeter meter, int mark)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"left: {mark * 100.0 / MaxOf(meter):0.#}%"
        );
    }
}
