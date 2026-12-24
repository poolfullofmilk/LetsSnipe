using System.Globalization;
using LetsSnipe.Data.Helpers;
using LetsSnipe.Data.Models;
using LetsSnipe.Web.Components.Shared.Common;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using static LetsSnipe.Web.Components.Shared.Common.StatCard;

namespace LetsSnipe.Web.Components.Shared.Status;

public sealed partial class AccountCard : LiveComponent
{
    [Parameter]
    public IReadOnlyList<Claim>? Claims { get; set; }

    [Parameter]
    public bool Failed { get; set; }

    protected override TimeSpan? TickEvery => TimeSpan.FromSeconds(15);

    private List<Stat> Stats
    {
        get
        {
            var now = DateTimeOffset.UtcNow;
            var account = Agent.Status.AdvancedTo(now);
            var settings = Agent.Settings;
            var resets = new Stat(
                "Rolls Resets",
                StockText(account.RollsResetStock),
                !settings.KakeraAndDailies ? "Not Used"
                    : account.DailyAt is not { } dailyAt ? ""
                    : dailyAt <= now ? "$daily Ready"
                    : $"$daily in {Until(dailyAt, seconds: false)}",
                Color.Default
            );
            var dailyKakera = new Stat(
                "Daily Kakera",
                StockText(account.DailyKakeraStock),
                !settings.KakeraAndDailies ? "Not Used"
                    : account.DailyKakeraFull ? "$dk Full"
                    : account.DailyKakeraAt is not { } next ? ""
                    : next <= now ? "$dk Ready"
                    : $"$dk in {Until(next, seconds: false)}",
                Color.Default
            );
            return [resets, dailyKakera, ClaimsToday()];
        }
    }

    private Stat ClaimsToday()
    {
        var today = (Claims ?? [])
            .Where(claim => claim.ClaimedAt.ToLocalTime().Date == DateTime.Today)
            .ToList();
        var best = today.MaxBy(claim => claim.KakeraValue);
        return new Stat(
            "Claims Today",
            Claims is null ? null : $"{today.Count}",
            best is null
                ? ""
                : $"Best [{best.CharacterName}] ({Formatter.FormatKakera(best.KakeraValue)})",
            Color.Default,
            Link: best?.Link,
            Loading: Claims is null && !Failed
        );
    }

    private static string? StockText(int? stock)
    {
        return stock?.ToString(CultureInfo.InvariantCulture);
    }
}
