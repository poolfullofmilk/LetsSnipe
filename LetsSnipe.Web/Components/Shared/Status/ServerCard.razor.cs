using LetsSnipe.Data.Enums;
using LetsSnipe.Data.ViewModels.Mudae;
using LetsSnipe.Web.Components.Shared.Common;
using LetsSnipe.Web.Theming;
using MudBlazor;
using static LetsSnipe.Web.Components.Shared.Common.StatCard;

namespace LetsSnipe.Web.Components.Shared.Status;

public sealed partial class ServerCard : LiveComponent
{
    protected override TimeSpan? TickEvery => TimeSpan.FromSeconds(1);

    private ChannelStatus? Channel =>
        Agent.Status.Channel?.AdvancedTo(DateTimeOffset.UtcNow, Agent.Status.PremiumTier ?? 0);

    private string TagOf(ChannelStatus channel)
    {
        var settings = Agent.Settings;
        return settings is { Enabled: true, Restricted: true } ? "Only Claims"
            : settings.Enabled && Agent.Asleep ? "Asleep"
            : channel.IsRolling ? "Rolling"
            : settings.Solo ? "Solo"
            : "Lay Low";
    }

    private List<Stat> Stats(ChannelStatus channel)
    {
        var now = DateTimeOffset.UtcNow;
        var settings = Agent.Settings;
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
                settings.KakeraAndDailies
                && channel.CanClaimAgain(Agent.Kakera.LevelOf(Badge.Emerald), now)
                && (channel.RollsLeft != 0 || channel.RollsResetAt < channel.ClaimResetAt)
                    ? "$rt at the Next Session"
                    : ResetText("Back", channel.ClaimResetAt),
                Color.Default
            ),
            _ => new Stat(
                "Claim",
                channel.ClaimResetAt is null ? null : "Unknown",
                ResetText("Resets", channel.ClaimResetAt),
                Color.Default
            ),
        };

        var left = channel.RollsLeft is { } count ? $"{count} Left" : "Full";
        var rollNow = new StatAction(
            StatusTheme.IconOf(ActivityKind.Roll),
            "Roll Now",
            !Agent.CanRollNow,
            RollNowAsync
        );
        var mk = channel.MkRolls > 0 ? $"+{channel.MkRolls} $mk, " : "";

        var running =
            settings is { Enabled: true, Restricted: false }
            && Agent.Status.State == AgentState.Connected;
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
                        : plan is { Rests: true } ? $"{mk}Resting, Resets in {Until(reset)}"
                        : plan?.At > now ? $"{mk}Rolling in {Until(plan.Value.At)}"
                        : $"{mk}Resets in {Until(reset)}",
                    Color.Default,
                    rollNow
                );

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

    private Task RollNowAsync()
    {
        Agent.RollNow();
        return Task.CompletedTask;
    }

    private static string ResetText(string verb, DateTimeOffset? at)
    {
        return at is { } time ? $"{verb} in {Until(time)}" : "";
    }
}
