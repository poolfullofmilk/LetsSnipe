using LetsSnipe.Data.Enums;

namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record AgentStatus
{
    public AgentState State { get; init; } = AgentState.Paused;

    public string? UserName { get; init; }

    public string? AvatarUrl { get; init; }

    public int? PremiumTier { get; init; }

    public DateTimeOffset? DailyAt { get; init; }
    public int? RollsResetStock { get; init; }
    public DateTimeOffset? DailyKakeraAt { get; init; }
    public int? DailyKakeraStock { get; init; }
    public bool DailyKakeraFull { get; init; }

    public ChannelStatus? Channel { get; init; }

    public TimeSpan DailyKakeraCooldown => TimeSpan.FromHours(PremiumTier > 0 ? 10 : 20);

    public AgentStatus AdvancedTo(DateTimeOffset now)
    {
        var capacity = PremiumTier > 0 ? 2 : 1;
        return
            DailyKakeraAt is { } readyAt
            && readyAt <= now
            && DailyKakeraStock is { } stock
            && stock < capacity
            ? (
                this with
                {
                    DailyKakeraStock = stock + 1,
                    DailyKakeraFull = stock + 1 >= capacity,
                    DailyKakeraAt = stock + 1 >= capacity ? readyAt : readyAt + DailyKakeraCooldown,
                }
            ).AdvancedTo(now)
            : this;
    }
}
