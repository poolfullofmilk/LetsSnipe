using LetsShared.Look.Components;
using LetsSnipe.Data.Enums;
using LetsSnipe.Data.Helpers;
using LetsSnipe.Data.ViewModels.Mudae;
using LetsSnipe.Web.Components.Shared.Common;
using LetsSnipe.Web.Theming;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using static LetsSnipe.Web.Components.Shared.Common.StatCard;

namespace LetsSnipe.Web.Components.Shared.Status;

public sealed partial class KakeraStrip : LiveComponent
{
    [Inject]
    public required IDialogService DialogService { get; set; }

    protected override TimeSpan? TickEvery => TimeSpan.FromMinutes(1);

    private bool Busy => Agent.AwaitsFirstCheck && Agent.Kakera.ReadAt is null;

    private string NextDivorce =>
        Agent.DivorcesAt is not { } at ? ""
        : at > DateTimeOffset.UtcNow ? $", Divorces in {Until(at, seconds: false)}"
        : ", Divorces at the Next Session";

    private List<(Badge Badge, int Level)> Badges =>
        [
            .. Enum.GetValues<Badge>()
                .Select(badge => (Badge: badge, Level: Agent.Kakera.LevelOf(badge)))
                .Where(item => item.Level > 0)
                .OrderByDescending(item => item.Level),
        ];

    private List<Stat> Stats
    {
        get
        {
            var kakera = Agent.Kakera;
            var earned = kakera.EarnedOnDay(DateOnly.FromDateTime(DateTime.Now));
            var best = earned.OrderByDescending(source => source.Value).FirstOrDefault();
            List<Stat> stats =
            [
                new Stat(
                    "Kakera",
                    kakera.Balance is { } balance ? Formatter.FormatNumber(balance) : null,
                    $"+{Formatter.FormatNumber(earned.Values.Sum())} Today{NextDivorce}",
                    Color.Default,
                    new StatAction(
                        StatusTheme.IconOf(ActivityKind.Divorce),
                        "Divorce Now",
                        !Agent.CanDivorceNow,
                        DivorceNowAsync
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
            if (Badges.Count == 0)
            {
                stats.Add(new Stat("Badges", null, "", Color.Default));
            }

            return stats;
        }
    }

    private async Task DivorceNowAsync()
    {
        if (
            await ConfirmDialog.AskAsync(
                DialogService,
                "Divorce Now",
                $"Every card under {Formatter.FormatKakera(Agent.Settings.DivorceKakera)} goes for good, cards with a key or a note stay",
                removes: true
            )
        )
        {
            Agent.DivorceNow();
        }
    }

    private Stat NextUpgrade(KakeraBook kakera)
    {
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
                : kakera.NoBuyingUntil > DateTimeOffset.UtcNow ? "Tried Today, Again Tomorrow"
                : "Bought at the Next Session",
            Color.Success,
            Meter: next.Price is { } price and > 0 && kakera.Balance is { } balance
                ? new StatMeter((int)Math.Min(100, balance * 100L / price), WithValue: true)
                : null
        );
    }
}
