using System.Diagnostics;

namespace LetsSnipe.Data.Helpers;

public static class Odds
{
    public const int FewestValues = 100;

    public const int MostValues = 500;

    static Odds()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static double? BestOf(IReadOnlyList<int>? values, int rolls)
    {
        if (rolls <= 0)
        {
            return 0;
        }

        if (values is not { Count: >= FewestValues })
        {
            return null;
        }

        var worth = 0.0;
        for (var roll = 0; roll < rolls; roll++)
        {
            var waiting = worth;
            worth = values.Average(value => Math.Max(value, waiting));
        }

        return worth;
    }

    private static bool SelfTestPasses()
    {
        int[] coins = [.. Enumerable.Range(0, FewestValues).Select(index => index % 2 * 100)];
        return BestOf(coins, 0) == 0
            && BestOf(coins, 1) == 50
            && BestOf(coins, 2) == 75
            && BestOf(coins, 3) == 87.5
            && BestOf([1, 2], 1) is null
            && BestOf(null, 0) == 0;
    }
}
