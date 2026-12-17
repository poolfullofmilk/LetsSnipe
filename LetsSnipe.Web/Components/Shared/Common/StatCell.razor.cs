using System.Globalization;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using static LetsSnipe.Web.Components.Shared.Common.StatCard;

namespace LetsSnipe.Web.Components.Shared.Common;

public partial class StatCell
{
    [Parameter]
    public required Stat Stat { get; set; }

    // Spins While Mudae Is Being Asked
    [Parameter]
    public bool Busy { get; set; }

    private bool Spins => Busy || Stat.Loading;

    // Beside A Meter The Value Stays Plain, The Meter Tells
    private Color ValueColor => Stat.Meter is null ? Stat.Color : Color.Default;

    private static string MeterClass(StatMeter meter)
    {
        // Under A Value It Is Only As Tall As Itself
        return meter.WithValue ? "stat-meter my-1" : "stat-line stat-meter";
    }

    private static int MaxOf(StatMeter meter)
    {
        // Over 100% The Bar Grows, The Mark Moves With It
        return Math.Max(meter.Percent, 100);
    }

    private static string MarkStyle(StatMeter meter, int mark)
    {
        // Invariant, A Decimal Comma Would Break The Style
        return string.Create(
            CultureInfo.InvariantCulture,
            $"left: {mark * 100.0 / MaxOf(meter):0.#}%"
        );
    }
}
