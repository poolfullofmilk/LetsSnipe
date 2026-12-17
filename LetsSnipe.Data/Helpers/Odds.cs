using System.Diagnostics;

namespace LetsSnipe.Data.Helpers;

public static class Odds
{
    // Fewer Cards Seen Say Too Little
    public const int FewestValues = 100;

    // The Newest Cards Are Kept, Older Ones Forgotten
    public const int MostValues = 500;

    static Odds()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static double? BestOf(IReadOnlyList<int>? values, int rolls)
    {
        // What The Claim Is Still Worth With These Rolls Left
        if (rolls <= 0)
        {
            return 0;
        }

        if (values is not { Count: >= FewestValues })
        {
            return null;
        }

        // Each Roll Either Beats Waiting For The Rest Or Not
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
        // Half Worth 0, Half 100: 50, Then 75, Then 87.5
        int[] coins = [.. Enumerable.Range(0, FewestValues).Select(index => index % 2 * 100)];
        return BestOf(coins, 0) == 0
            && BestOf(coins, 1) == 50
            && BestOf(coins, 2) == 75
            && BestOf(coins, 3) == 87.5
            && BestOf([1, 2], 1) is null
            && BestOf(null, 0) == 0;
    }
}
