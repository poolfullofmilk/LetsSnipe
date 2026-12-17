using System.Diagnostics;
using LetsSnipe.Data.Enums;
using LetsSnipe.Data.ViewModels.Mudae;

namespace LetsSnipe.Data.Helpers;

public static class UpgradePlanner
{
    // The Route Leaving The Most Kakera After This Many Days
    private const double Horizon = 90;

    // Shares Measured In A Solo Server, Values From Mudae's Wiki
    private static readonly (KakeraColor Color, double Share, double Value)[] s_buttons =
    [
        (KakeraColor.Blue, 0.48, 125.5),
        (KakeraColor.Teal, 0.36, 195.5),
        (KakeraColor.Green, 0.08, 275.5),
        (KakeraColor.Yellow, 0.04, 450.5),
        (KakeraColor.Light, 0.04, 594),
    ];
    private const double YellowValue = 450.5;
    private const double ExtraLight = 170;
    private const double MkBonus = 0.3;
    private const double DailyKakeraValue = 195;

    // One Button In Twelve Has A Green Background
    private const double FreeShare = 1.0 / 12;

    // Ponytail: Waits Waste Some Power, Fitted To A Full Simulation
    private const double PowerUsed = 0.9;
    private const double PowerPerHour = 20;
    private const double MostPower = 100;

    // Diamond Only Gives Spheres, So It Stays Out
    private static readonly Badge[] s_badges =
    [
        Badge.Bronze,
        Badge.Silver,
        Badge.Gold,
        Badge.Sapphire,
        Badge.Ruby,
        Badge.Emerald,
    ];

    // Mudae's Own Prices, Until $k Shows The Server's
    private static readonly int[] s_usualPrices = [1000, 2000, 3000, 5000, 7000, 9000];

    // Cheaper Clicks, Better Light Kakera And One More Roll
    private static readonly int[] s_floors = [8, 10, 11];

    private const int Levels = 5;
    private const int MostLevel = Levels - 1;
    private const int FloorSets = 8;
    private const int TowerFloors = 12;
    private const double RubyDiscount = 0.75;

    static UpgradePlanner()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static List<Upgrade> Plan(KakeraBook book, Economy economy)
    {
        // The Best Way To Reach Each State
        var start = new State(
            [.. s_badges.Select(book.LevelOf)],
            s_floors
                .Select((floor, bit) => book.Floors?.Contains(floor) == true ? 1 << bit : 0)
                .Sum()
        );
        var count = (int)Math.Pow(Levels, s_badges.Length) * FloorSets;
        var wealth = new (double Days, double Balance, int From, Upgrade? Bought)?[count];
        wealth[start.Index] = (0, book.Balance ?? 0, -1, null);
        var incomes = new Dictionary<(int, int, int, int, int), double>();
        double IncomeOf(State state)
        {
            var key = (
                state.Levels[2],
                state.Levels[3],
                state.Levels[4],
                state.Levels[5],
                state.Floors
            );
            return incomes.TryGetValue(key, out var known)
                ? known
                : incomes[key] = Income(state, start, economy);
        }

        // Buying Only Raises The Index, So One Pass Sees All
        var best = start.Index;
        var most = double.MinValue;
        for (var index = start.Index; index < count; index++)
        {
            if (wealth[index] is not { } here || here.Days >= Horizon)
            {
                continue;
            }

            var state = State.At(index);
            var income = IncomeOf(state);
            var left = here.Balance + ((Horizon - here.Days) * income);
            if (left > most)
            {
                (most, best) = (left, index);
            }

            foreach (var (next, upgrade, price) in Choices(book, start, state))
            {
                var days = here.Days + (Math.Max(0, price - here.Balance) / income);
                var balance = Math.Max(0, here.Balance - price);
                var rate = IncomeOf(next);
                if (
                    wealth[next.Index] is not { } known
                    || days - (balance / rate) < known.Days - (known.Balance / rate)
                )
                {
                    wealth[next.Index] = (days, balance, index, upgrade);
                }
            }
        }

        // Walked Back From The Best End To The First Purchase
        List<Upgrade> route = [];
        while (wealth[best] is { Bought: { } bought, From: var from })
        {
            route.Add(bought);
            best = from;
        }

        route.Reverse();
        return route;
    }

    public static double IncomeOf(KakeraBook book, Economy economy)
    {
        var state = new State(
            [.. s_badges.Select(book.LevelOf)],
            s_floors
                .Select((floor, bit) => book.Floors?.Contains(floor) == true ? 1 << bit : 0)
                .Sum()
        );
        return Income(state, state, economy);
    }

    private static IEnumerable<(State Next, Upgrade Upgrade, int Price)> Choices(
        KakeraBook book,
        State start,
        State state
    )
    {
        for (var badge = 0; badge < s_badges.Length; badge++)
        {
            var level = state.Levels[badge] + 1;
            if (level > MostLevel || (level == 1 && !state.Unlocks(s_badges[badge])))
            {
                continue;
            }

            var price = (int)
                Math.Round(BasePrice(book, badge) * level * state.DiscountFor(s_badges[badge]));
            var name = s_badges[badge];
            yield return (
                state.With(badge),
                new Upgrade(
                    $"{name} {KakeraBook.Numeral(level)}",
                    $"${name.ToString().ToLowerInvariant()}",
                    price,
                    Badge: name,
                    Level: level
                ),
                price
            );
        }

        // Ponytail: The First Tower Only, Its Floors All Known
        if (
            book.FloorPrice is not { } floorPrice
            || book.TowerLevel is not { } built
            || built >= TowerFloors
            || built != (book.Floors?.Count ?? 0)
        )
        {
            yield break;
        }

        // Each Floor Costs One Base Price More Than The Last
        var planned = built + int.PopCount(state.Floors) - int.PopCount(start.Floors);
        var next = (int)Math.Round((double)floorPrice / (built + 1) * (planned + 1));
        for (var bit = 0; bit < s_floors.Length && planned < TowerFloors; bit++)
        {
            if ((state.Floors & (1 << bit)) == 0)
            {
                var floor = s_floors[bit];
                yield return (
                    state with
                    {
                        Floors = state.Floors | (1 << bit),
                    },
                    new Upgrade($"Tower Floor {floor}", $"$build {floor}", next, floor),
                    next
                );
            }
        }
    }

    private static double BasePrice(KakeraBook book, int badge)
    {
        // $k Shows The Next Price, Ruby IV's Discount Already Off
        var name = s_badges[badge];
        return book.Badges?.GetValueOrDefault(name) is { NextPrice: { } price } known
            ? price / (known.Level + 1) / State.DiscountOf(book.LevelOf(Badge.Ruby), name)
            : s_usualPrices[badge];
    }

    private static double Income(State state, State start, Economy economy)
    {
        // Free Buttons, Then The Best Power Can Pay
        var (gold, sapphire, ruby, emerald) = (
            state.Levels[2],
            state.Levels[3],
            state.Levels[4],
            state.Levels[5]
        );
        var cost = MostPower - (10 * gold) - (ruby >= 3 ? 20 : 0) - (state.Has(8) ? 4 : 0);
        var refills = gold == MostLevel ? economy.DailyKakera : 0;
        var power =
            PowerUsed
            * (
                (economy.HoursAwake * PowerPerHour)
                + Math.Min((24 - economy.HoursAwake) * PowerPerHour, MostPower / 2)
                + (refills * (MostPower - (cost / 2)))
            );
        var offered = economy.MkButtons + economy.RollButtons;
        var bonus = 1 + economy.Bonus + (offered > 0 ? MkBonus * economy.MkButtons / offered : 0);
        var earned = economy.DailyKakera * DailyKakeraValue * (1 + economy.Bonus);
        foreach (
            var (share, value) in s_buttons
                .Select(button =>
                    (
                        button.Share,
                        Value: button.Color switch
                        {
                            KakeraColor.Blue when sapphire == MostLevel => YellowValue,
                            KakeraColor.Light when state.Has(10) => button.Value + ExtraLight,
                            _ => button.Value,
                        }
                    )
                )
                .OrderByDescending(button => button.Value)
        )
        {
            var buttons = offered * share;
            var clicks = Math.Min(buttons * (1 - FreeShare), power / cost);
            power -= clicks * cost;
            earned += ((buttons * FreeShare) + clicks) * value * bonus;
        }

        // More Rolls Find Better Cards, Emerald IV Pays Them
        var rolls =
            sapphire
            - start.Levels[3]
            + (ruby == MostLevel && start.Levels[4] < MostLevel ? 2 : 0)
            + (state.Has(11) && !start.Has(11) ? 1 : 0);
        var worth = economy.ClaimWorth[Math.Min(rolls, economy.ClaimWorth.Count - 1)];
        return Math.Max(
            1,
            earned
                + (
                    economy.ClaimsPerDay
                    * worth
                    * (economy.DivorcedShare + (emerald == MostLevel ? 1 : 0))
                )
        );
    }

    private static bool SelfTestPasses()
    {
        // A Premium Solo Server, Then Others
        var premium = new Economy
        {
            MkButtons = 27,
            DailyKakera = 2.4,
            Bonus = 0.05,
            HoursAwake = 18,
            ClaimsPerDay = 6,
            ClaimWorth = [300, 305, 310, 314, 318, 321, 324, 327],
        };
        var mine = new KakeraBook
        {
            Balance = 2852,
            TowerLevel = 1,
            FloorPrice = 10000,
            Floors = [10],
            Badges = new()
            {
                [Badge.Bronze] = new(1, 2000),
                [Badge.Silver] = new(2, 6000),
                [Badge.Gold] = new(4, null),
                [Badge.Sapphire] = new(1, 10000),
            },
        };
        var fresh = new KakeraBook { Badges = [] };
        var free = new Economy
        {
            RollButtons = 10,
            DailyKakera = 1.2,
            ClaimsPerDay = 6,
            ClaimWorth = [200, 210, 220, 230, 240, 250, 260, 270],
        };
        var route = Plan(mine, premium);
        var finished = mine with
        {
            TowerLevel = TowerFloors,
            Badges = s_badges.ToDictionary(badge => badge, _ => new BadgeLevel(MostLevel, null)),
        };
        return route is [{ Name: "Sapphire II", Price: 10000, Command: "$sapphire" }, ..]
            && route.Exists(upgrade => upgrade is { Badge: Badge.Ruby, Level: 3, Price: 21000 })
            && Plan(fresh, free) is [{ Level: 1 }, ..]
            && Plan(mine with { FloorPrice = 1000 }, premium) is [{ TowerFloor: not null }, ..]
            && Plan(finished, premium).Count == 0
            && IncomeOf(finished, premium) > 2 * IncomeOf(mine, premium);
    }

    private sealed record State(int[] Levels, int Floors)
    {
        public int Index =>
            Levels
                .Reverse()
                .Aggregate(Floors, (index, level) => (index * UpgradePlanner.Levels) + level);

        public static State At(int index)
        {
            var levels = new int[s_badges.Length];
            for (var badge = 0; badge < levels.Length; badge++)
            {
                (index, levels[badge]) = Math.DivRem(index, UpgradePlanner.Levels);
            }

            return new State(levels, index);
        }

        public State With(int badge)
        {
            var levels = (int[])Levels.Clone();
            levels[badge]++;
            return new State(levels, Floors);
        }

        public bool Has(int floor)
        {
            return (Floors & (1 << Array.IndexOf(s_floors, floor))) != 0;
        }

        public bool Unlocks(Badge badge)
        {
            // Two Badges At IV Open Everything
            var needed = badge switch
            {
                Badge.Sapphire => 1,
                Badge.Ruby => 2,
                Badge.Emerald => 3,
                _ => 0,
            };
            return Levels.Take(3).All(level => level >= needed)
                || Levels.Count(level => level == MostLevel) >= 2;
        }

        public double DiscountFor(Badge badge)
        {
            return DiscountOf(Levels[4], badge);
        }

        public static double DiscountOf(int ruby, Badge badge)
        {
            return ruby == MostLevel && badge != Badge.Ruby ? RubyDiscount : 1;
        }
    }
}
