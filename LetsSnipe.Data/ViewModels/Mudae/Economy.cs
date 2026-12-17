namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record Economy
{
    // Kakera Buttons A Day, From $mk And Hourly Rolls
    public double MkButtons { get; init; }
    public double RollButtons { get; init; }

    // $dk A Day, Each Refills Power With Gold IV
    public double DailyKakera { get; init; }

    // Player Premium Pays More On Every Button
    public double Bonus { get; init; }

    public double HoursAwake { get; init; } = 24;

    // A Claim With 0, 1, 2 More Rolls An Hour
    public double ClaimsPerDay { get; init; }
    public IReadOnlyList<double> ClaimWorth { get; init; } = [0];

    // How Much Of It Comes Back As Kakera By Divorcing
    public double DivorcedShare { get; init; }
}
