using LetsSnipe.Data.Enums;
using LetsSnipe.Data.Helpers;
using LetsSnipe.Data.ViewModels.Mudae;
using LetsSnipe.Web.Components.Shared.Common;
using LetsSnipe.Web.Theming;
using MudBlazor;
using static LetsSnipe.Web.Components.Shared.Common.StatCard;

namespace LetsSnipe.Web.Components.Shared.Status;

public partial class KakeraStrip : LiveComponent
{
    // Today Turns At Midnight, A Minute Is Plenty
    protected override TimeSpan? TickEvery => TimeSpan.FromMinutes(1);

    private IEnumerable<(Badge Badge, int Level)> Badges =>
        Enum.GetValues<Badge>()
            .Select(badge => (Badge: badge, Level: Agent.Kakera.LevelOf(badge)))
            .Where(item => item.Level > 0)
            .OrderByDescending(item => item.Level);

    private List<Stat> Stats
    {
        get
        {
            var kakera = Agent.Kakera;
            var earned = kakera.EarnedOnDay(DateOnly.FromDateTime(DateTime.Now));
            // MaxBy Throws On A Day Without Kakera
            var best = earned.OrderByDescending(source => source.Value).FirstOrDefault();
            return
            [
                new Stat(
                    "Kakera",
                    kakera.Balance is { } balance ? Formatter.FormatNumber(balance) : null,
                    $"+{Formatter.FormatNumber(earned.Values.Sum())} Today",
                    Color.Default,
                    new StatAction(
                        StatusTheme.IconOf(ActivityKind.Divorce),
                        "Divorce Now",
                        !Agent.CanDivorceNow,
                        Agent.DivorceNow
                    )
                ),
                new Stat(
                    "Best Source",
                    earned.Count == 0 ? null : StatusTheme.TextOf(best.Key),
                    $"{Formatter.FormatKakera(best.Value)} Today",
                    Color.Default
                ),
                NextUpgrade(kakera),
            ];
        }
    }

    private Stat NextUpgrade(KakeraBook kakera)
    {
        // Bought By Itself Once On, Else Only Shown
        if (kakera.Next is not { } next)
        {
            return new Stat(
                "Next Upgrade",
                kakera.Route is null ? null : "None",
                kakera.Route is null ? "" : "Nothing More Pays Back",
                Color.Default
            );
        }

        var left = next.Price - kakera.Balance;
        return new Stat(
            "Next Upgrade",
            next.Name,
            left is null ? "Price Unknown"
                : left > 0 ? $"{Formatter.FormatKakera(left.Value)} to Go"
                : !Agent.Settings.BuyUpgrades ? "Ready, Buy Upgrades Is Off"
                : kakera.NoBuyingUntil > DateTimeOffset.UtcNow ? "Refused, Again Tomorrow"
                : "Bought Within the Hour",
            Color.Success,
            Meter: next.Price is { } price and > 0 && kakera.Balance is { } balance
                ? new StatMeter((int)Math.Min(100, balance * 100L / price), WithValue: true)
                : null
        );
    }
}
