using LetsSnipe.Data.Enums;

namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record AgentStatus
{
    public AgentState State { get; init; } = AgentState.Paused;

    public string? UserName { get; init; }

    public string? AvatarUrl { get; init; }

    // Read From $overview, Zero Without Player Premium
    public int? PremiumTier { get; init; }

    // Account Wide, Whichever Server They Are Used In
    public DateTimeOffset? DailyAt { get; init; }
    public int? RollsResetStock { get; init; }
    public DateTimeOffset? DailyKakeraAt { get; init; }
    public int? DailyKakeraStock { get; init; }
    public bool DailyKakeraFull { get; init; }

    // The One Picked Server
    public ChannelStatus? Channel { get; init; }

    // $dk Stocks One Every 10 Hours With Player Premium
    public TimeSpan DailyKakeraCooldown => TimeSpan.FromHours(PremiumTier > 0 ? 10 : 20);

    public AgentStatus AdvancedTo(DateTimeOffset now)
    {
        // Ponytail: Docs Say Premium Holds 2, One Every 10h
        var capacity = PremiumTier > 0 ? 2 : 1;
        return
            DailyKakeraAt is { } readyAt
            && readyAt <= now
            && DailyKakeraStock is { } stock
            && stock < capacity
            ? this with
            {
                DailyKakeraStock = stock + 1,
                DailyKakeraFull = stock + 1 >= capacity,
                DailyKakeraAt = stock + 1 >= capacity ? readyAt : readyAt + DailyKakeraCooldown,
            }
            : this;
    }
}
