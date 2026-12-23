namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record Economy
{
    public double MkButtons { get; init; }
    public double RollButtons { get; init; }

    public double DailyKakera { get; init; }

    public double Bonus { get; init; }

    public double HoursAwake { get; init; } = 24;

    public double ClaimsPerDay { get; init; }
    public IReadOnlyList<double> ClaimWorth { get; init; } = [0];

    public double DivorcedShare { get; init; }
}
