using System.Diagnostics;
using LetsSnipe.Data.Enums;

namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record KakeraBook
{
    private static readonly string[] s_numerals = ["0", "I", "II", "III", "IV"];

    private const int MostRollsSeen = 2000;

    static KakeraBook()
    {
        Debug.Assert(SelfTestPasses());
    }

    public int? Balance { get; init; }

    // As $k Showed Them, A Locked One Is Missing
    public Dictionary<Badge, BadgeLevel>? Badges { get; init; }

    // The Floors $kt Marks As Built
    public List<int>? Floors { get; init; }
    public int? TowerLevel { get; init; }
    public int? FloorPrice { get; init; }
    public DateTimeOffset? ReadAt { get; init; }

    // A Purchase Mudae Refused Waits A Day
    public DateTimeOffset? NoBuyingUntil { get; init; }

    // Today's Kakera By Where It Came From
    public DateOnly? EarnedOn { get; init; }
    public Dictionary<KakeraSource, int>? Earned { get; init; }

    // Every Purchase Still Worth It, The Best One First
    public List<Upgrade>? Route { get; init; }
    public Upgrade? Next => Route?.FirstOrDefault();

    // Hourly Rolls And How Many Were Claimed Cards With Kakera
    public int RollsSeen { get; init; }
    public int ClaimedSeen { get; init; }

    // Low Cards Go Once A Day From Here
    public DateTimeOffset? DivorcedAt { get; init; }

    // Sapphire, Ruby IV And Tower Floor 11 Give Rolls
    public int MoreRolls =>
        LevelOf(Badge.Sapphire)
        + (LevelOf(Badge.Ruby) == s_numerals.Length - 1 ? 2 : 0)
        + (Floors?.Contains(11) == true ? 1 : 0);

    public static string Numeral(int level)
    {
        return s_numerals[Math.Clamp(level, 0, s_numerals.Length - 1)];
    }

    public static int LevelOf(string numeral)
    {
        return Math.Max(Array.IndexOf(s_numerals, numeral), 0);
    }

    public int LevelOf(Badge badge)
    {
        return Badges?.GetValueOrDefault(badge)?.Level ?? 0;
    }

    public bool Has(Upgrade upgrade)
    {
        return upgrade.TowerFloor is { } floor
            ? Floors?.Contains(floor) == true
            : upgrade.Badge is { } badge && LevelOf(badge) >= upgrade.Level;
    }

    public KakeraBook Saw(int rolls, int claimed)
    {
        // Halved Once Long Enough, So Newer Rolls Weigh More
        var half = RollsSeen > MostRollsSeen ? 2 : 1;
        return this with
        {
            RollsSeen = (RollsSeen / half) + rolls,
            ClaimedSeen = (ClaimedSeen / half) + claimed,
        };
    }

    public Dictionary<KakeraSource, int> EarnedOnDay(DateOnly day)
    {
        return EarnedOn == day && Earned is { } earned ? earned : [];
    }

    public KakeraBook Gained(KakeraSource source, int amount, DateOnly day)
    {
        // Another Day Starts From Zero, The Balance Goes On
        var before = EarnedOnDay(day);
        var earned = new Dictionary<KakeraSource, int>(before)
        {
            [source] = before.GetValueOrDefault(source) + amount,
        };
        return this with { Balance = Balance + amount, EarnedOn = day, Earned = earned };
    }

    private static bool SelfTestPasses()
    {
        // Today's Kakera By Source, And What Is Already Bought
        var book = new KakeraBook
        {
            Balance = 6898,
            TowerLevel = 1,
            Floors = [10],
            Badges = new() { [Badge.Sapphire] = new(1, 10000) },
        };
        var day = new DateOnly(2026, 12, 12);
        var gained = book.Gained(KakeraSource.MkRolls, 100, day)
            .Gained(KakeraSource.MkRolls, 50, day);
        return new KakeraBook().Next is null
            && book.MoreRolls == 1
            && (book with { Floors = [10, 11] }).MoreRolls == 2
            && book.Has(new("Sapphire I", "$sapphire", 5000, Badge: Badge.Sapphire, Level: 1))
            && !book.Has(new("Sapphire II", "$sapphire", 10000, Badge: Badge.Sapphire, Level: 2))
            && book.Has(new("Tower Floor 10", "$build 10", 5000, 10))
            && !book.Has(new("Tower Floor 8", "$build 8", 10000, 8))
            && (book with { RollsSeen = 2001 }).Saw(10, 1) is { RollsSeen: 1010, ClaimedSeen: 1 }
            && gained.Balance == 7048
            && gained.EarnedOnDay(day).GetValueOrDefault(KakeraSource.MkRolls) == 150
            && gained.EarnedOnDay(day.AddDays(1)).Count == 0
            && gained.Gained(KakeraSource.Rolls, 5, day.AddDays(1)).Earned!.Count == 1;
    }
}
