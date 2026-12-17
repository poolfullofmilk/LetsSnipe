using System.Diagnostics;
using LetsSnipe.Data.Enums;
using LetsSnipe.Data.Helpers;
using LetsSnipe.Data.ViewModels.Discord;

namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record ChannelStatus
{
    // Power Comes Back 1% Every 3 Minutes, Per Mudae's Waits
    private static readonly TimeSpan s_powerRegen = TimeSpan.FromMinutes(3);

    // Each Hour Rolls Once, Three Minutes Clear Of Either Reset
    public static readonly TimeSpan RollsEvery = TimeSpan.FromHours(1);
    private static readonly TimeSpan s_rollMargin = TimeSpan.FromMinutes(3);

    // First And Last Drift Between 3 And 8 Minutes
    private static readonly TimeSpan s_rollSpread = TimeSpan.FromMinutes(5);

    // Laying Low Plays A Quarter Of The Hours, Watches Half
    private const double RestChance = 0.75;
    private const double AwayChance = 0.5;

    // Asleep From About Midnight To Eight, Never The Same Twice
    private const double EarliestBedtime = 23;
    private const double EarliestWaking = 31;
    private const double SleepDrift = 2;

    // Alone A Shorter Night, From About One To Seven
    private const double EarliestSoloBedtime = 24.5;
    private const double EarliestSoloWaking = 30.5;
    private const double SoloSleepDrift = 1;

    // Ponytail: 100% Unless Mudae Showed More, Tower Perks Raise It
    public const int MaxPower = 100;

    static ChannelStatus()
    {
        Debug.Assert(SelfTestPasses());
    }

    public required ServerChannel Server { get; init; }

    // What $tu Said, Times Absolute, Moved On By AdvancedTo
    public DateTimeOffset? CheckedAt { get; init; }
    public bool? CanClaim { get; init; }
    public DateTimeOffset? ClaimResetAt { get; init; }
    public int? RollsLeft { get; init; }
    public int MkRolls { get; init; }
    public DateTimeOffset? RollsResetAt { get; init; }
    public bool IsRolling { get; init; }

    // Check Now Was Pressed, Until Its $tu Answers
    public bool IsChecking { get; init; }

    // Kept For Good, So Every Plan Stays Put
    public int RollSeed { get; init; }

    // Learned From Mudae's Limit Reply, Premium Included
    public int? RollsPerHour { get; init; }

    // Kakera Power Is Kept Per Server, As Read At PowerAt
    public int? Power { get; init; }
    public DateTimeOffset PowerAt { get; init; }
    public int? PowerCost { get; init; }

    // Own Characters With A Chaos Key Cost Half
    public int? OwnPowerCost { get; init; }

    public ServerRules? Rules { get; init; }

    public bool HasRolls => RollsLeft != 0 || MkRolls > 0;

    public RollPlan? PlanRolls(RollMode mode, PlayMode play)
    {
        // This Hour's Roll Time As The Roll Mode Asks
        if (RollsResetAt is not { } end)
        {
            return null;
        }

        // Drawn Per Hour, So A Minute's Shift Keeps The Plan
        var hour = HourOf(end);
        var random = Chance.Seeded(RollSeed, hour);
        var draw = play == PlayMode.LayLow ? random.NextDouble() : 1;
        var spot = random.NextDouble();

        var start = end - RollsEvery;
        var at = mode switch
        {
            RollMode.First => start + s_rollMargin + (s_rollSpread * spot),
            RollMode.Last => end - s_rollMargin - (s_rollSpread * spot),
            _ => start + s_rollMargin + ((RollsEvery - (2 * s_rollMargin)) * spot),
        };
        var sleeps = SleepsAt(at, play);
        return new RollPlan(at, sleeps || draw < RestChance, sleeps || draw < AwayChance, hour);
    }

    public bool SleepsAt(DateTimeOffset at, PlayMode play)
    {
        // The Night Belongs To The Evening It Began
        var (bedtime, waking, drift) =
            play == PlayMode.Solo
                ? (EarliestSoloBedtime, EarliestSoloWaking, SoloSleepDrift)
                : (EarliestBedtime, EarliestWaking, SleepDrift);
        var evening = at.ToLocalTime().DateTime.AddHours(-12).Date;
        var random = Chance.Seeded(RollSeed, -evening.Ticks);
        var hours = (at.ToLocalTime().DateTime - evening).TotalHours;
        return hours >= bedtime + (drift * random.NextDouble())
            && hours < waking + (drift * random.NextDouble());
    }

    public static double HoursAwake(PlayMode play)
    {
        return 24
            - (
                play == PlayMode.Solo
                    ? EarliestSoloWaking - EarliestSoloBedtime
                    : EarliestWaking - EarliestBedtime
            );
    }

    public static double SessionsPerDay(PlayMode play)
    {
        // One An Hour While Awake, Laying Low In A Quarter
        return HoursAwake(play) * (play == PlayMode.Solo ? 1 : 1 - RestChance);
    }

    public int? HoursToCome(RollMode mode, PlayMode play)
    {
        // Hours It Still Rolls Before The Claim Resets
        return ClaimResetAt is { } claimReset && RollsResetAt is { } rollsReset
            ? Enumerable
                .Range(1, Math.Max(0, (int)Math.Round((claimReset - rollsReset) / RollsEvery)))
                .Count(hour =>
                    (this with { RollsResetAt = rollsReset + (RollsEvery * hour) }).PlanRolls(
                        mode,
                        play
                    )
                        is { Rests: false }
                )
            : null;
    }

    public ChannelStatus AdvancedTo(DateTimeOffset now, int premiumTier)
    {
        // Mudae's Resets Come Round On A Fixed Clock
        var status = this;
        if (ClaimResetAt is { } claimReset && claimReset <= now)
        {
            status = status with
            {
                CanClaim = true,
                ClaimResetAt = NextAfter(claimReset, ClaimEvery, now),
            };
        }

        // Ponytail: Tier N Stacks N $mk, Seen For Tier 1
        return RollsResetAt is { } rollsReset && rollsReset <= now
            ? status with
            {
                RollsLeft = RollsPerHour,
                MkRolls = Math.Max(MkRolls, premiumTier),
                RollsResetAt = NextAfter(rollsReset, RollsEvery, now),
            }
            : status;
    }

    // Mudae's Default Of 180 Minutes Until $settings Is Read
    public TimeSpan ClaimEvery => TimeSpan.FromMinutes(Rules?.ClaimMinutes ?? 180);

    public static DateTimeOffset NextAfter(DateTimeOffset at, TimeSpan every, DateTimeOffset now)
    {
        // The First Reset On This Clock After Now
        return at + (every * (Math.Floor((now - at) / every) + 1));
    }

    public static long HourOf(DateTimeOffset at)
    {
        // The Nearest Whole Hour, Steady Through A Minute's Shift
        return (long)Math.Round((at - DateTimeOffset.UnixEpoch) / RollsEvery);
    }

    public int? PowerNow(DateTimeOffset now)
    {
        return Power is { } power
            ? Math.Min(Math.Max(power, MaxPower), power + (int)((now - PowerAt) / s_powerRegen))
            : null;
    }

    public ChannelStatus PaidClick(DateTimeOffset now, bool halfCost = false)
    {
        // A Click Takes Its Cost, Unknown Power Stays Unknown
        return ClickCost(halfCost) is { } cost ? WithPower(-cost, now) : this;
    }

    public ChannelStatus FreeClick(DateTimeOffset now, bool halfCost)
    {
        // Mudae Took Nothing, So The Cost Comes Back
        return ClickCost(halfCost) is { } cost ? WithPower(cost, now) : this;
    }

    public ChannelStatus ReadPower(int power, DateTimeOffset now)
    {
        // Mudae Rounds Down, Our Own Count Knows The Rest
        return PowerNow(now) == power ? this : this with { Power = power, PowerAt = now };
    }

    private ChannelStatus WithPower(int change, DateTimeOffset now)
    {
        // Only Full Power Restarts The Next Percent
        return PowerNow(now) is not { } power ? this
            : power >= MaxPower ? this with { Power = power + change, PowerAt = now }
            : this with { Power = Power + change };
    }

    public bool IsWorthClicking(
        KakeraColor color,
        bool halfCost,
        bool refillWaits,
        DateTimeOffset now
    )
    {
        // Unknown Power Tries And Mudae Answers
        if (AffordableAt(halfCost) > now)
        {
            return false;
        }

        // Power Waits For Green And Up Unless It Would Spill
        return color > KakeraColor.Teal
            || halfCost
            || (refillWaits && color == KakeraColor.Teal)
            || PowerNow(now) is not { } power
            || power + (int)(RollsEvery / s_powerRegen) > MaxPower;
    }

    private int? ClickCost(bool halfCost)
    {
        return halfCost ? OwnPowerCost ?? PowerCost : PowerCost;
    }

    public ChannelStatus Refilled(DateTimeOffset now)
    {
        // $dk Fills The Power, Never Below What It Already Was
        return this with { Power = Math.Max(MaxPower, PowerNow(now) ?? 0), PowerAt = now };
    }

    public ChannelStatus WaitingForPower(int minutes, DateTimeOffset now)
    {
        // Mudae's Wait For A Click Tells The Power Left
        return this with { Power = (PowerCost ?? MaxPower) - ((minutes + 2) / 3), PowerAt = now };
    }

    // When Power Covers A Click Again, Null While It Does
    public DateTimeOffset? KakeraBackAt => AffordableAt(halfCost: false);

    public DateTimeOffset? AffordableAt(bool halfCost)
    {
        return Power is { } power && ClickCost(halfCost) is { } cost && power < cost
            ? PowerAt + (s_powerRegen * (cost - power))
            : null;
    }

    private static bool SelfTestPasses()
    {
        // A Light Once Missed By 20 Seconds
        var full = DateTimeOffset.UnixEpoch;
        var status = new ChannelStatus
        {
            Server = new ServerChannel(0, "", null, 0, ""),
            Power = MaxPower,
            PowerAt = full,
            PowerCost = 60,
            OwnPowerCost = 30,
        }.PaidClick(full);
        var read = status.ReadPower(48, full.AddMinutes(25.6));
        var spent = read.PaidClick(full.AddMinutes(61));
        bool Clicks(KakeraColor color, double minutes, bool halfCost = false, bool waits = false) =>
            read.IsWorthClicking(color, halfCost, waits, full.AddMinutes(minutes));

        // Solo At 23:45, Its Claim Resets Asleep At 5:35
        var evening = new DateTimeOffset(new DateTime(2026, 12, 13, 0, 35, 0, DateTimeKind.Local));
        var night = status with { RollsResetAt = evening, ClaimResetAt = evening.AddHours(5) };
        return night.HoursToCome(RollMode.Last, PlayMode.Solo) <= 1
            && (
                night with
                {
                    RollsResetAt = evening.AddHours(12),
                    ClaimResetAt = evening.AddHours(14),
                }
            ).HoursToCome(RollMode.Last, PlayMode.Solo) == 2
            && night.SleepsAt(evening.AddHours(3), PlayMode.Solo)
            && !night.SleepsAt(evening.AddHours(8), PlayMode.Solo)
            && read.KakeraBackAt == full.AddHours(1)
            && read.ReadPower(50, full.AddMinutes(25.6)).Power == 50
            && spent.PowerNow(full.AddMinutes(63)) == 1
            && spent.FreeClick(full.AddMinutes(62), halfCost: false) == read
            && !Clicks(KakeraColor.Light, 59.9)
            && Clicks(KakeraColor.Light, 60)
            && Clicks(KakeraColor.Blue, 30, halfCost: true)
            && !Clicks(KakeraColor.Teal, 60)
            && Clicks(KakeraColor.Teal, 60, waits: true)
            && !Clicks(KakeraColor.Blue, 60, waits: true)
            && Clicks(KakeraColor.Blue, 123);
    }
}
