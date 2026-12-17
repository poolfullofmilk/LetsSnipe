namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record MudaeTimers
{
    public string? Owner { get; init; }

    // Minutes From Arrival, Null When Not Shown
    public bool? CanClaim { get; init; }
    public int? ClaimResetMinutes { get; init; }
    public int? RollsLeft { get; init; }
    public int? MkRolls { get; init; }
    public int? RollsResetMinutes { get; init; }
    public int? RollsPerHour { get; init; }

    // Account Wide Rewards
    public bool? DailyReady { get; init; }
    public int? DailyMinutes { get; init; }
    public int? RollsResetStock { get; init; }
    public int? DailyKakeraMinutes { get; init; }
    public int? DailyKakeraStock { get; init; }
    public bool DailyKakeraFull { get; init; }

    // Kakera Reaction Power
    public int? KakeraReactMinutes { get; init; }
    public int? Power { get; init; }
    public int? PowerCost { get; init; }
    public int? OwnPowerCost { get; init; }

    // The Kakera Balance, As The Owner's Layout Shows It
    public int? Kakera { get; init; }
}
