namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record SavedTimers(
    ulong ChannelId,
    DateTimeOffset CheckedAt,
    bool? CanClaim,
    DateTimeOffset? ClaimResetAt,
    int? RollsLeft,
    int MkRolls,
    DateTimeOffset? RollsResetAt,
    int? Power,
    DateTimeOffset PowerAt,
    int? PowerCost,
    int? OwnPowerCost,
    DateTimeOffset? DailyAt,
    int? RollsResetStock,
    DateTimeOffset? DailyKakeraAt,
    int? DailyKakeraStock,
    bool DailyKakeraFull,
    DateTimeOffset? ClaimAgainAt = null
)
{
    public static SavedTimers? Of(AgentStatus status)
    {
        return status.Channel is { CheckedAt: { } checkedAt } channel
            ? new SavedTimers(
                channel.Server.ChannelId,
                checkedAt,
                channel.CanClaim,
                channel.ClaimResetAt,
                channel.RollsLeft,
                channel.MkRolls,
                channel.RollsResetAt,
                channel.Power,
                channel.PowerAt,
                channel.PowerCost,
                channel.OwnPowerCost,
                status.DailyAt,
                status.RollsResetStock,
                status.DailyKakeraAt,
                status.DailyKakeraStock,
                status.DailyKakeraFull,
                channel.ClaimAgainAt
            )
            : null;
    }

    public ChannelStatus Into(ChannelStatus status)
    {
        return status with
        {
            CheckedAt = CheckedAt,
            CanClaim = CanClaim,
            ClaimResetAt = ClaimResetAt,
            ClaimAgainAt = ClaimAgainAt,
            RollsLeft = RollsLeft,
            MkRolls = MkRolls,
            RollsResetAt = RollsResetAt,
            Power = Power,
            PowerAt = PowerAt,
            PowerCost = PowerCost,
            OwnPowerCost = OwnPowerCost,
        };
    }

    public AgentStatus Into(AgentStatus status)
    {
        return status with
        {
            DailyAt = DailyAt,
            RollsResetStock = RollsResetStock,
            DailyKakeraAt = DailyKakeraAt,
            DailyKakeraStock = DailyKakeraStock,
            DailyKakeraFull = DailyKakeraFull,
        };
    }
}
