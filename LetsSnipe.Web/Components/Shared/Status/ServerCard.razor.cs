using LetsSnipe.Data.Enums;
using LetsSnipe.Data.ViewModels.Mudae;
using LetsSnipe.Web.Components.Shared.Common;
using LetsSnipe.Web.Theming;
using MudBlazor;
using static LetsSnipe.Web.Components.Shared.Common.StatCard;

namespace LetsSnipe.Web.Components.Shared.Status;

public partial class ServerCard : LiveComponent
{
    // Claim And Rolls Count Down In Seconds
    protected override TimeSpan? TickEvery => TimeSpan.FromSeconds(1);

    // Passed Resets Turn At Once, Not When The Loop Wakes
    private ChannelStatus? Channel =>
        Agent.Status.Channel?.AdvancedTo(DateTimeOffset.UtcNow, Agent.Status.PremiumTier ?? 0);

    // What It Is Doing Right Now, Beside The Name
    private string TagOf(ChannelStatus channel)
    {
        var settings = Agent.Settings;
        return settings.Restricted ? "Only Claims"
            : Agent.Asleep ? "Asleep"
            : channel.IsRolling ? "Rolling"
            : settings.Solo ? "Solo"
            : "Lay Low";
    }

    private List<Stat> Stats(ChannelStatus channel)
    {
        // Claim, Rolls And Power, Each With When It Changes
        var now = DateTimeOffset.UtcNow;
        var claim = channel.CanClaim switch
        {
            true => new Stat(
                "Claim",
                "Ready",
                ResetText("Resets", channel.ClaimResetAt),
                Color.Success
            ),
            false => new Stat(
                "Claim",
                "Spent",
                ResetText("Back", channel.ClaimResetAt),
                Color.Default
            ),
            // Not Yet Known Whether Claimed, The Reset Still Shows
            _ => new Stat(
                "Claim",
                channel.ClaimResetAt is null ? null : "Unknown",
                ResetText("Resets", channel.ClaimResetAt),
                Color.Default
            ),
        };

        var settings = Agent.Settings;
        var left = channel.RollsLeft is { } count ? $"{count} Left" : "Full";
        var rollNow = new StatAction(
            StatusTheme.IconOf(ActivityKind.Roll),
            "Roll Now",
            !Agent.CanRollNow,
            Agent.RollNow
        );
        var mk = channel.MkRolls > 0 ? $"+{channel.MkRolls} $mk, " : "";

        // Rolls Wait For The Roll Mode's Time, Or Rest
        var running = settings.Enabled && Agent.Status.State == AgentState.Connected;
        var plan =
            running && channel.CanClaim == true && channel.HasRolls
                ? channel.PlanRolls(settings.RollMode, settings.Mode)
                : null;
        var rolls =
            channel.RollsResetAt is null && channel.RollsLeft is null
                ? new Stat("Rolls", null, "", Color.Default, rollNow)
                : new Stat(
                    "Rolls",
                    left,
                    channel.RollsResetAt is not { } reset ? mk.TrimEnd(',', ' ')
                        : plan is { Rests: true } ? $"{mk}Resting, Reset in {Until(reset)}"
                        : plan?.At > now ? $"{mk}Rolling in {Until(plan.Value.At)}"
                        : $"{mk}Reset in {Until(reset)}",
                    Color.Default,
                    rollNow
                );

        // A Power Bar Marked At The Click Cost From $tu
        var backAt = channel.KakeraBackAt > now ? channel.KakeraBackAt : null;
        var powerNow = channel.PowerNow(now);
        var power = new Stat(
            "Kakera Power",
            powerNow is { } percent ? $"{percent}%" : null,
            backAt is { } back
                ? $"{powerNow}%, Back in {Until(back, seconds: false)}"
                : $"{powerNow}%",
            backAt is not null ? Color.Warning
                : channel.PowerCost is null ? Color.Info
                : Color.Success,
            Meter: powerNow is { } fill ? new StatMeter(fill, channel.PowerCost) : null
        );
        return [claim, rolls, power];
    }

    private static string ResetText(string verb, DateTimeOffset? at)
    {
        return at is { } time ? $"{verb} in {Until(time)}" : "";
    }
}
